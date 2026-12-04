using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cobble.Services;

/// <summary>User settings stored as JSON in %APPDATA%\Cobble\settings.json.</summary>
public sealed class SettingsData
{
    /// <summary>AI client id: claude, codex, devin, pi, or local.</summary>
    public string Client { get; set; } = "claude";

    /// <summary>Base URL for a local model server (Ollama, LM Studio, llama.cpp).</summary>
    public string LocalServerUrl { get; set; } = AppSettings.DefaultServerUrl;

    /// <summary>Optional model name. Empty means "use the first model the server lists".</summary>
    public string LocalModel { get; set; } = "";

    /// <summary>Global shortcut id from <see cref="Hotkeys.Choices"/>.</summary>
    public string Hotkey { get; set; } = Hotkeys.DefaultHotkey;

    public bool KeepOnTop { get; set; } = true;
}

public static class AppSettings
{
    public const string DefaultServerUrl = "http://localhost:11434";

    private static readonly IReadOnlyDictionary<string, string> ClientNames = new Dictionary<string, string>
    {
        ["claude"] = "Claude Code",
        ["codex"] = "Codex",
        ["devin"] = "Devin",
        ["pi"] = "Pi",
        ["local"] = "Local model server",
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static SettingsData Current { get; private set; } = new();

    /// <summary>Raised after every change, even when the file could not be written.</summary>
    public static event Action? Changed;

    public static IEnumerable<string> ClientIds => ClientNames.Keys;

    public static string ClientName(string id) => ClientNames.TryGetValue(id, out var name) ? name : id;

    public static bool IsValidServerUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);

    public static void Load()
    {
        AppPaths.EnsureDirectories();
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var loaded = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(AppPaths.SettingsFile));
                Current = Normalize(loaded ?? new SettingsData());
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged settings file must never stop the app: keep defaults and remember the problem.
            Current = new SettingsData();
            Diagnostics.Log($"settings.json could not be read, using defaults: {ex.Message}");
        }
    }

    /// <summary>Writes settings.json. Returns false (and logs why) if the file could not be written.</summary>
    public static bool Save()
    {
        var ok = true;
        try
        {
            AppPaths.EnsureDirectories();
            var temp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Options));
            File.Move(temp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log($"settings.json could not be saved: {ex.Message}");
            ok = false;
        }
        Changed?.Invoke();
        return ok;
    }

    private static SettingsData Normalize(SettingsData data)
    {
        if (!ClientNames.ContainsKey(data.Client))
        {
            data.Client = "claude";
        }
        if (!IsValidServerUrl(data.LocalServerUrl))
        {
            data.LocalServerUrl = DefaultServerUrl;
        }
        data.LocalModel = (data.LocalModel ?? string.Empty).Trim();
        if (data.LocalModel.Length > 200)
        {
            data.LocalModel = data.LocalModel[..200];
        }
        if (!Hotkeys.Choices.Any(c => c.Id == data.Hotkey))
        {
            data.Hotkey = Hotkeys.DefaultHotkey;
        }
        return data;
    }
}
