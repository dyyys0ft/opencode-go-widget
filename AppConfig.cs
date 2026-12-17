using System.Text.Json;

namespace OpenCodeGoWidget;

/// <summary>Persisted user settings (config.json next to the exe / in %APPDATA%).</summary>
internal sealed class AppConfig
{
    public string? ApiKey { get; set; }
    public string? ApiBase { get; set; }
    public int PollSeconds { get; set; } = 60;
    public bool UseLocalOpenCode { get; set; } = true;

    /// <summary>True = the compact widget stays on screen (always on top).</summary>
    public bool Pinned { get; set; }

    /// <summary>Last position while pinned (logical pixels).</summary>
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenCodeGoWidget");

    public static string FilePath => Path.Combine(Dir, "config.json");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath));
                if (cfg != null)
                {
                    if (cfg.PollSeconds < 15) cfg.PollSeconds = 15;
                    return cfg;
                }
            }
        }
        catch { }
        return new AppConfig();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);
}
