using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cobble.Services;

/// <summary>A failure the box can show as the answer, already phrased for the user.</summary>
public sealed class BrainException : Exception
{
    public BrainException(string message) : base(message) { }
}

/// <summary>One earlier exchange, sent with each ask so the brain keeps the thread.</summary>
public sealed record BrainTurn(string Role, string Text);

/// <summary>Owns the Python brain process and speaks its JSON-lines protocol.</summary>
public sealed class BrainClient : IDisposable
{
    private const int MaxHistory = 20;
    private static readonly TimeSpan AskTimeout = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _gate = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Dictionary<string, PendingAsk> _pending = new();
    private readonly List<string> _stderr = new();

    private Process? _process;
    private IntPtr _job;
    private StreamWriter? _stdin;
    private bool _disposed;
    private string _lastFailure = string.Empty;

    public BrainClient()
    {
        AppSettings.Changed += OnSettingsChanged;
        Notification += message => Diagnostics.Log(message);
    }

    /// <summary>Raised with a one-line brain message for the local log, never shown in the box.</summary>
    public event Action<string>? Notification;

    /// <summary>True while a brain process is running.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _process is { HasExited: false };
            }
        }
    }

    /// <summary>
    /// Asks the configured AI client. Deltas arrive through <paramref name="progress"/>; the returned
    /// string is the complete answer.
    /// </summary>
    public async Task<string> AskAsync(string text, IReadOnlyList<BrainTurn> history, IProgress<string>? progress = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var settings = AppSettings.Current;
            var id = Guid.NewGuid().ToString("N");
            var pending = new PendingAsk(progress);
            lock (_gate)
            {
                _pending[id] = pending;
            }

            try
            {
                Diagnostics.Log($"Asking AI client '{settings.Client}' with request {id}.");
                var request = new BrainRequest
                {
                    Id = id,
                    Type = "ask",
                    Text = text,
                    Client = settings.Client,
                    ServerUrl = settings.LocalServerUrl,
                    Model = settings.LocalModel,
                    History = history.TakeLast(MaxHistory).Select(turn => new BrainTurnMessage
                    {
                        Role = turn.Role,
                        Text = turn.Text,
                    }).ToList(),
                };
                var line = JsonSerializer.Serialize(request, JsonOptions);
                var writer = EnsureStarted();
                await writer.WriteLineAsync(line).ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
                Diagnostics.Log($"Ask {id} written to the AI brain.");

                var answer = await pending.Completion.Task.WaitAsync(AskTimeout).ConfigureAwait(false);
                return string.IsNullOrWhiteSpace(answer) ? pending.Text.ToString().Trim() : answer.Trim();
            }
            catch (TimeoutException)
            {
                Kill("The AI brain took too long to answer. It has been restarted.");
                throw new BrainException("The AI brain took too long to answer. Try again.");
            }
            finally
            {
                lock (_gate)
                {
                    _pending.Remove(id);
                }
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Streams a chunk to the open ask. Delivered on the thread the progress object posts to.</summary>
    private StreamWriter EnsureStarted()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(BrainClient));
            }
            if (_process is { HasExited: false } && _stdin is not null)
            {
                return _stdin;
            }

            StopLocked();

            var launch = BrainLocator.Find()
                ?? throw new BrainException(
                    "The AI brain is not installed with Cobble. Run the installer again, or build " +
                    "from source with scripts\\build.ps1.");

            var startInfo = new ProcessStartInfo
            {
                FileName = launch.Python,
                WorkingDirectory = launch.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            };
            startInfo.ArgumentList.Add(launch.Script);
            startInfo.Environment["PYTHONUTF8"] = "1";
            startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
            startInfo.Environment["PYTHONUNBUFFERED"] = "1";

            var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true,
            };
            process.OutputDataReceived += OnOutput;
            process.ErrorDataReceived += OnError;
            process.Exited += OnExited;

            try
            {
                process.Start();
                _job = KillOnCloseJob.Attach(process);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                process.Dispose();
                _lastFailure = error.Message;
                throw new BrainException(
                    "Cobble could not start its AI brain. Run the installer again, or build from " +
                    "source with scripts\\build.ps1.");
            }

            _process = process;
            _stdin = process.StandardInput;
            _stderr.Clear();
            _lastFailure = string.Empty;
            Diagnostics.Log($"AI brain process {process.Id} started ({launch.Python}).");
            Notification?.Invoke($"AI brain started ({launch.Python}).");
            return _stdin;
        }
    }

    private void OnSettingsChanged()
    {
        // A changed client, server, or model only applies to the next ask. The brain itself
        // does not hold per-client state, so no restart is needed.
        Notification?.Invoke("Settings changed.");
    }

    private void OnOutput(object? sender, DataReceivedEventArgs args)
    {
        if (args.Data is null)
        {
            return;
        }
        try
        {
            HandleLine(args.Data);
        }
        catch (Exception error)
        {
            Diagnostics.Log($"Brain reply could not be handled: {error.Message}");
        }
    }

    private void HandleLine(string line)
    {
        BrainReply? reply;
        try
        {
            reply = JsonSerializer.Deserialize<BrainReply>(line, JsonOptions);
        }
        catch (JsonException)
        {
            Diagnostics.Log($"Brain wrote a line Cobble could not read: {line[..Math.Min(line.Length, 300)]}");
            return;
        }

        if (reply is null)
        {
            return;
        }

        if (reply.Type == "ready")
        {
            Notification?.Invoke($"AI brain ready (protocol {reply.Protocol}, Python {reply.Python}).");
            return;
        }
        if (reply.Type == "pong")
        {
            return;
        }
        if (string.IsNullOrEmpty(reply.Id))
        {
            if (reply.Type == "error" && !string.IsNullOrWhiteSpace(reply.Message))
            {
                _lastFailure = reply.Message;
                Diagnostics.Log($"Brain reported: {reply.Message}");
            }
            return;
        }

        PendingAsk? pending;
        lock (_gate)
        {
            _pending.TryGetValue(reply.Id, out pending);
        }
        if (pending is null)
        {
            return;
        }

        switch (reply.Type)
        {
            case "delta":
                if (!string.IsNullOrEmpty(reply.Text))
                {
                    pending.Text.Append(reply.Text);
                    pending.Progress?.Report(reply.Text);
                }
                break;
            case "done":
                pending.Completion.TrySetResult(
                    string.IsNullOrWhiteSpace(reply.Text) ? pending.Text.ToString() : reply.Text);
                break;
            case "error":
                pending.Completion.TrySetException(new BrainException(
                    string.IsNullOrWhiteSpace(reply.Message) ? "The AI brain could not answer." : reply.Message));
                break;
        }
    }

    private void OnError(object? sender, DataReceivedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.Data))
        {
            return;
        }
        lock (_gate)
        {
            if (_stderr.Count >= 80)
            {
                _stderr.RemoveAt(0);
            }
            _stderr.Add(args.Data);
        }
        Diagnostics.Log($"Brain: {args.Data}");
    }

    private void OnExited(object? sender, EventArgs args)
    {
        string detail;
        lock (_gate)
        {
            detail = _stderr.Count == 0 ? _lastFailure : string.Join(" ", _stderr).Trim();
        }
        detail = string.Join(" ", detail.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var message = "The AI brain stopped unexpectedly.";
        if (detail.Length > 0)
        {
            message += " " + (detail.Length > 300 ? detail[..300] : detail);
        }
        FailPending(message);
        Notification?.Invoke("AI brain stopped.");
    }

    private void FailPending(string message)
    {
        PendingAsk[] pending;
        lock (_gate)
        {
            pending = _pending.Values.ToArray();
            _pending.Clear();
        }
        foreach (var ask in pending)
        {
            ask.Completion.TrySetException(new BrainException(message));
        }
    }

    private void Kill(string message)
    {
        FailPending(message);
        lock (_gate)
        {
            StopLocked();
        }
    }

    /// <summary>Stops the process. The lock must already be held.</summary>
    private void StopLocked()
    {
        if (_process is null)
        {
            return;
        }
        try
        {
            if (!_process.HasExited && _stdin is not null)
            {
                _stdin.WriteLine("{\"type\":\"shutdown\"}");
                _stdin.Flush();
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // The process is already going away.
        }

        try
        {
            if (!_process.WaitForExit(1500))
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Nothing else to stop.
        }

        _stdin = null;
        _process.Dispose();
        _process = null;
        if (_job != IntPtr.Zero)
        {
            KillOnCloseJob.Close(_job);
            _job = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        AppSettings.Changed -= OnSettingsChanged;
        FailPending("Cobble is closing.");
        lock (_gate)
        {
            StopLocked();
        }
        _turn.Dispose();
    }

    private sealed class PendingAsk(IProgress<string>? progress)
    {
        public StringBuilder Text { get; } = new();
        public IProgress<string>? Progress { get; } = progress;
        public TaskCompletionSource<string> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class BrainRequest
    {
        public required string Id { get; init; }
        public required string Type { get; init; }
        public required string Text { get; init; }
        public required string Client { get; init; }
        public required string ServerUrl { get; init; }
        public required string Model { get; init; }
        public required List<BrainTurnMessage> History { get; init; }
    }

    private sealed class BrainTurnMessage
    {
        [JsonPropertyName("role")]
        public required string Role { get; init; }

        [JsonPropertyName("text")]
        public required string Text { get; init; }
    }

    private sealed class BrainReply
    {
        public string? Id { get; init; }
        public string? Type { get; init; }
        public string? Text { get; init; }
        public string? Message { get; init; }
        public int? Protocol { get; init; }
        public string? Python { get; init; }
    }
}

/// <summary>Finds the bundled brain, or the source tree while developing.</summary>
internal sealed record BrainLaunch(string Python, string Script, string WorkingDirectory);

/// <summary>Keeps the Python brain from outliving a crashed Cobble.</summary>
internal static class KillOnCloseJob
{
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    public static IntPtr Attach(Process process)
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }
        try
        {
            var limits = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose,
                },
            };
            var size = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
            var pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(limits, pointer, fDeleteOld: false);
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformationClass, pointer, (uint)size)
                    || !AssignProcessToJobObject(job, process.Handle))
                {
                    Close(job);
                    return IntPtr.Zero;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
            return job;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Close(job);
            return IntPtr.Zero;
        }
    }

    public static void Close(IntPtr job)
    {
        if (job != IntPtr.Zero)
        {
            CloseHandle(job);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}

internal static class BrainLocator
{
    public static BrainLaunch? Find()
    {
        var root = AppContext.BaseDirectory;
        var envPython = Environment.GetEnvironmentVariable("COBBLE_BRAIN_PYTHON");
        var envScript = Environment.GetEnvironmentVariable("COBBLE_BRAIN_SCRIPT");
        if (!string.IsNullOrWhiteSpace(envPython) && !string.IsNullOrWhiteSpace(envScript)
            && File.Exists(envPython) && File.Exists(envScript))
        {
            return new BrainLaunch(envPython, envScript, Path.GetDirectoryName(envScript)!);
        }

        var bundledScript = Path.Combine(root, "brain", "main.py");
        var bundledPython = Path.Combine(root, "runtime", "python.exe");
        if (File.Exists(bundledScript) && File.Exists(bundledPython))
        {
            return new BrainLaunch(bundledPython, bundledScript, Path.GetDirectoryName(bundledScript)!);
        }

        // Development builds live under src\Cobble\bin\...; walk up to the repository root.
        var directory = new DirectoryInfo(root);
        for (var depth = 0; depth < 10 && directory is not null; depth++, directory = directory.Parent)
        {
            var script = Path.Combine(directory.FullName, "brain", "main.py");
            if (File.Exists(script))
            {
                var python = FindOnPath("python.exe") ?? FindOnPath("python");
                if (python is not null)
                {
                    return new BrainLaunch(python, script, Path.GetDirectoryName(script)!);
                }
            }
        }

        if (File.Exists(bundledScript))
        {
            var python = FindOnPath("python.exe") ?? FindOnPath("python");
            if (python is not null)
            {
                return new BrainLaunch(python, bundledScript, Path.GetDirectoryName(bundledScript)!);
            }
        }
        return null;
    }

    private static string? FindOnPath(string name)
    {
        if (Path.IsPathRooted(name) && File.Exists(name))
        {
            return name;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry must not stop the search.
            }
        }
        return null;
    }
}
