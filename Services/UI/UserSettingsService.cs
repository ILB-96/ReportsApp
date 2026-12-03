using System.IO;
using System.Text.Json;

namespace Reports.Services.UI;

public sealed class UserSettings
{
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public string? LastPage { get; set; }

    /// <summary>Sticky per-page choices (brand toggle, company radio, …) keyed by "Page.Field".</summary>
    public Dictionary<string, string> Sticky { get; set; } = new();
}

/// <summary>Persists small UI preferences to %LOCALAPPDATA%\FinesDesk\settings.json.</summary>
public sealed class UserSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FinesDesk", "settings.json");

    public UserSettings Current { get; }

    public UserSettingsService()
    {
        Current = Load();
    }

    public string? GetSticky(string key) =>
        Current.Sticky.TryGetValue(key, out var value) ? value : null;

    public void SetSticky(string key, string value)
    {
        Current.Sticky[key] = value;
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Saving user settings failed");
        }
    }

    private UserSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(_path)) ?? new UserSettings();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Loading user settings failed — using defaults");
        }

        return new UserSettings();
    }
}
