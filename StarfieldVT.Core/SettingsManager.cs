using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

using Mutagen.Bethesda;
using Mutagen.Bethesda.Installs;

using Serilog;

using StarfieldVT.Core.Filesystem;

namespace StarfieldVT.Core;

public class AppSettings
{
    public string? StarfieldDataPath { get; set; }

    /// <summary>
    /// Also read mod voices from archives without " - Voices" in the name, and loose files. On by
    /// default since 0.8.0: many mods (Astrid, for one) pack their voices in a " - Main" archive.
    /// </summary>
    public string UiTheme
    {
        get => _settings.UiTheme ?? "ModernDark";
        set { _settings.UiTheme = value; Save(); }
    }

    public string? UiTheme { get; set; }
        public bool IncludeAllModVoices { get; set; } = true;

    /// <summary>Width in pixels of the plugin list on the left, as the user last left it; null = default.</summary>
    public double? PluginListWidth { get; set; }

    /// <summary>Width in pixels of the group list on the Sound Effects tab; null = default.</summary>
    public double? SoundGroupListWidth { get; set; }

    /// <summary>Bulk exports keep the game's folders (on) or write one flat folder (off). Since 0.10.0; shared by both tabs.</summary>
    public bool ExportKeepFolders { get; set; } = true;

    /// <summary>Bulk exports write list.csv. Since 0.10.0; shared by both tabs.</summary>
    public bool ExportWriteCsv { get; set; } = true;

    /// <summary>Settings format version; files from before 0.8.0 have none (0).</summary>
    public int SettingsVersion { get; set; }

    public const int CurrentVersion = 2;

    /// <summary>
    /// Bring settings saved by an older version up to date. Returns true if anything changed, so the
    /// caller can save them. Before 0.8.0 every saved file held IncludeAllModVoices = false (the old
    /// default), so it is switched on once; users who want it off can turn it off again.
    /// </summary>
    public bool Upgrade()
    {
        if (SettingsVersion >= CurrentVersion) return false;
        if (SettingsVersion < 2) IncludeAllModVoices = true;
        SettingsVersion = CurrentVersion;
        return true;
    }
}

public class SettingsManager
{
    private static readonly string SettingsFilePath =
        Path.Combine(AppDataFolder.GetAppDataFolder(), "settings.json");

    private static readonly Lazy<SettingsManager> LazyInstance = new(() => new SettingsManager());
    public static SettingsManager Instance => LazyInstance.Value;

    private AppSettings _settings;

    private SettingsManager()
    {
        _settings = Load();
        if (File.Exists(SettingsFilePath) && _settings.Upgrade())
        {
            Log.Information("Updated settings to version {Version}: \"Include voices from all mod archives and loose files\" is now on (the new default)",
                AppSettings.CurrentVersion);
            Save();
        }
        else
        {
            _settings.SettingsVersion = AppSettings.CurrentVersion;
        }
    }

    public string? StarfieldDataPath
    {
        get => _settings.StarfieldDataPath;
        set
        {
            _settings.StarfieldDataPath = value;
            Save();
        }
    }

    public string UiTheme
    {
        get => _settings.UiTheme ?? "ModernDark";
        set { _settings.UiTheme = value; Save(); }
    }

    public bool IncludeAllModVoices
    {
        get => _settings.IncludeAllModVoices;
        set
        {
            _settings.IncludeAllModVoices = value;
            Save();
        }
    }

    public double? PluginListWidth
    {
        get => _settings.PluginListWidth;
        set
        {
            _settings.PluginListWidth = value;
            Save();
        }
    }

    public double? SoundGroupListWidth
    {
        get => _settings.SoundGroupListWidth;
        set
        {
            _settings.SoundGroupListWidth = value;
            Save();
        }
    }

    public bool ExportKeepFolders
    {
        get => _settings.ExportKeepFolders;
        set
        {
            if (_settings.ExportKeepFolders == value) return;
            _settings.ExportKeepFolders = value;
            Save();
        }
    }

    public bool ExportWriteCsv
    {
        get => _settings.ExportWriteCsv;
        set
        {
            if (_settings.ExportWriteCsv == value) return;
            _settings.ExportWriteCsv = value;
            Save();
        }
    }

    public bool HasValidGamePath()
    {
        return !string.IsNullOrEmpty(StarfieldDataPath) && IsDataFolder(StarfieldDataPath);
    }

    /// <summary>A Starfield Data folder is recognised by the Starfield.esm inside it.</summary>
    public static bool IsDataFolder(string path) => File.Exists(Path.Combine(path, "Starfield.esm")) || ModOrganizerProfile.IsModOrganizerPath(path);

    /// <summary>
    /// Accept either the Data folder or the game's install folder, and return the Data folder,
    /// or null if neither contains Starfield.esm.
    /// </summary>
    public static string? NormalizeDataFolder(string path)
    {
        path = CleanUpTypedPath(path);
        if (path.Length == 0) return null;
        if (IsDataFolder(path)) return path;

        var dataSubfolder = Path.Combine(path, "Data");
        if (IsDataFolder(dataSubfolder)) return dataSubfolder;
        var mo2 = ModOrganizerProfile.TryResolve(path);
        return mo2 != null ? path : null;
    }

    /// <summary>
    /// Tidy a path typed or pasted by the user: trim whitespace and surrounding quotes (as Windows'
    /// "Copy as path" adds), and expand a leading ~ to the home folder.
    /// </summary>
    public static string CleanUpTypedPath(string path)
    {
        path = path.Trim();
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"') path = path[1..^1].Trim();

        if (path == "~" || path.StartsWith("~/"))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = home + path[1..];
        }

        return path;
    }

    /// <summary>
    /// Look for an installed copy of Starfield (Steam, Xbox, and Steam/Proton on Linux), or return null.
    /// </summary>
    public string? TryAutoDetectGamePath()
    {
        try
        {
            if (GameLocations.TryGetDataFolder(GameRelease.Starfield, out var dataFolder))
            {
                return dataFolder.Path;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Looking up the Starfield install failed");
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return null;

        try
        {
            return StarfieldManager.GetGamePathFromRegistry();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Auto-detection of Starfield data path failed");
            return null;
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load settings from {Path}", SettingsFilePath);
        }

        return new AppSettings();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFilePath);
            if (dir != null && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save settings to {Path}", SettingsFilePath);
        }
    }
}
