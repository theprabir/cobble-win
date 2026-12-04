namespace Cobble.Services;

/// <summary>Small append-only log in %LOCALAPPDATA%\Cobble\cobble.log. Never throws.</summary>
public static class Diagnostics
{
    private static readonly object Gate = new();

    public static void Log(string message)
    {
        try
        {
            AppPaths.EnsureDirectories();
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}";
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(AppPaths.CacheDir, "cobble.log"), line);
            }
        }
        catch (IOException)
        {
            // Logging is best effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Logging is best effort.
        }
    }
}
