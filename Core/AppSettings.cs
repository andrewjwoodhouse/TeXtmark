using ModE.Theme;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModE.Core;

public enum EditorViewMode
{
    Editor,
    Split,
    Preview
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

public sealed class AppSettings
{
    private const int MaxRecentFiles = 10;

    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public EditorViewMode ViewMode { get; set; } = EditorViewMode.Split;
    public bool WordWrap { get; set; } = true;
    public bool SyncScroll { get; set; } = true;
    public bool ShowMinimap { get; set; } = true;
    public float EditorFontSize { get; set; } = 10.5f;
    public double SplitRatio { get; set; } = 0.5;
    public List<string> RecentFiles { get; set; } = [];

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TeXtmark",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            string path = SettingsPath;
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
                if (loaded is not null)
                {
                    loaded.EditorFontSize = Math.Clamp(loaded.EditorFontSize, 8f, 28f);
                    loaded.SplitRatio = Math.Clamp(loaded.SplitRatio, 0.2, 0.8);
                    loaded.RecentFiles = loaded.RecentFiles
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(MaxRecentFiles)
                        .ToList();
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore malformed or inaccessible settings and use defaults.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            string path = SettingsPath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(this, AppSettingsJsonContext.Default.AppSettings));
        }
        catch
        {
            // Settings persistence is best-effort.
        }
    }

    public void AddRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        RecentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, filePath);
        if (RecentFiles.Count > MaxRecentFiles)
        {
            RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
        }

        Save();
    }
}

