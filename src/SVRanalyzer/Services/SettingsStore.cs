using System.IO;
using System.Text.Json;

namespace SVRanalyzer.Services;

public sealed class TaskPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public List<string> TaskIds { get; set; } = [];
    public bool WhatIf { get; set; } = true;
    public bool IsBuiltIn { get; set; }
}

public sealed class AppSettings
{
    public bool WhatIf { get; set; } = true;
    public List<string> SelectedTaskIds { get; set; } = [];
    public string? LastPresetId { get; set; }
    public List<TaskPreset> CustomPresets { get; set; } = [];

    /// <summary>If set — only these users (profile folder names).</summary>
    public List<string> IncludeUsers { get; set; } = [];

    /// <summary>Always skip these users.</summary>
    public List<string> ExcludeUsers { get; set; } = [];

    /// <summary>Never touch these paths (1C, SQL, backups…).</summary>
    public List<string> ExcludePaths { get; set; } =
    [
        @"C:\Program Files\Microsoft SQL Server",
        @"C:\Program Files\PostgreSQL",
        @"C:\ProgramData\1C",
        @"C:\ProgramData\Veeam"
    ];

    public bool DarkTheme { get; set; } = true;
    public bool OpenHtmlReport { get; set; } = true;
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string SettingsPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SVRanalyzer",
            "settings.json");

    public static AppSettings Load()
    {
        try
        {
            var path = SettingsPath;
            if (!File.Exists(path)) return new AppSettings();
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            var path = SettingsPath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // best-effort
        }
    }

    public static IReadOnlyList<TaskPreset> GetAllPresets(AppSettings settings)
    {
        var builtIn = new List<TaskPreset>
        {
            new()
            {
                Id = "safe",
                Name = "Безопасный набор",
                IsBuiltIn = true,
                WhatIf = true,
                TaskIds = ["audit", "wu", "wlogs", "iis", "temp", "chrome", "edge", "firefox", "yandex"]
            },
            new()
            {
                Id = "system",
                Name = "Только система",
                IsBuiltIn = true,
                WhatIf = true,
                TaskIds = ["wu", "wlogs", "iis", "temp"]
            },
            new()
            {
                Id = "browsers",
                Name = "Только браузеры",
                IsBuiltIn = true,
                WhatIf = true,
                TaskIds = ["chrome", "edge", "firefox", "yandex"]
            },
            new()
            {
                Id = "weekly",
                Name = "Еженедельно (система + браузеры)",
                IsBuiltIn = true,
                WhatIf = false,
                TaskIds = ["wu", "wlogs", "iis", "temp", "chrome", "edge", "firefox", "yandex"]
            }
        };

        return builtIn.Concat(settings.CustomPresets).ToList();
    }
}
