namespace Cobble.Services;

/// <summary>Where Cobble keeps its files on Windows. Roaming for settings, local for caches.</summary>
public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cobble");

    public static string CacheDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cobble");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(CacheDir);
    }
}
