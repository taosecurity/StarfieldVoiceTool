using System.Runtime.InteropServices;

using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Starfield;

using StarfieldVT.Core.Filesystem;

namespace StarfieldVT.Core;

public class StarfieldManager
{
    private static readonly object _lock = new();
    private static string? _cachedSourcePath;
    private static ResolvedGamePath? _cachedResolvedPath;

    public sealed record ResolvedGamePath(string DataPath, string? Mo2PluginsTxtPath);

    public static string GetGamePath() => ResolveGamePath().DataPath;

    public static ResolvedGamePath ResolveGamePath()
    {
        var settings = SettingsManager.Instance;
        if (settings.HasValidGamePath())
            return ResolvePath(settings.StarfieldDataPath!);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var autoPath = GetGamePathFromRegistry();
            settings.StarfieldDataPath = autoPath;
            return ResolvePath(autoPath);
        }

        throw new InvalidOperationException(
            "Starfield data path is not configured. Please set the game path in File > Set Game Path.");
    }

    public static ResolvedGamePath ResolvePath(string sourcePath)
    {
        lock (_lock)
        {
            if (string.Equals(_cachedSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase) && _cachedResolvedPath != null)
                return _cachedResolvedPath;

            var resolved = ModOrganizerProfile.TryResolve(sourcePath) is { } mo2
                ? new ResolvedGamePath(mo2.MaterializeMergedDataFolder(Path.Combine(AppDataFolder.GetAppDataFolder(), "mo2_merged_data")), mo2.PluginsTxtPath)
                : new ResolvedGamePath(sourcePath, null);

            _cachedSourcePath = sourcePath;
            _cachedResolvedPath = resolved;
            return resolved;
        }
    }

    internal static string GetGamePathFromRegistry()
    {
        using var env = GameEnvironment.Typical.Starfield(StarfieldRelease.Starfield);
        return env.DataFolderPath.Path;
    }
}
