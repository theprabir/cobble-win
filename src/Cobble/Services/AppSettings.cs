using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cobble.Services;

/// <summary>User settings stored as JSON in %APPDATA%\Cobble\settings.json.</summary>
public sealed class SettingsData
{
    /// <summary>AI client: claude, codex, devin, pi, or local.</summary>
    public string Client { get; set; } = "claude";

    /// <summary>Base URL for a local model server (Ollama, LM Studio, llama.cpp).</summary>
    public string LocalServerUrl { get; set; } = "http://localhost:11434";

    public bool DictationEnabled { get; set; } = true;

    public bool KeepOnTop { get; set; } = true;

}

public static class AppSettings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static SettingsData Current { get; private set; } = new();

    public static event Action? Changed;

    public static void Load()
    {
        AppPaths.EnsureDirectories();
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var loaded = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(AppPaths.SettingsFile));
                Current = loaded ?? new SettingsData();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A damaged settings file must never stop the app: keep defaults and remember the problem.
            Current = new SettingsData();
            Diagnostics.Log($"settings.json could not be read, using defaults: {ex.Message}");
        }
    }

    public static void Save()
    {
        AppPaths.EnsureDirectories();
        var temp = AppPaths.SettingsFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Current, Options));
        File.Move(temp, AppPaths.SettingsFile, overwrite: true);
        Changed?.Invoke();
    }
}
