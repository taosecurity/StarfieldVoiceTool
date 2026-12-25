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

    public sealed record ResolvedGamePath(string DataPath, string? Mo2PluginsTxtPath, ModOrganizerProfile? Mo2Profile = null);

    public static string GetGamePath() => ResolveGamePath().DataPath;

    public static string GetGamePathForLoad() => ResolveGamePathForLoad().DataPath;

    public static ResolvedGamePath ResolveGamePath() => ResolveGamePathCore(rematerialize: false);

    public static ResolvedGamePath ResolveGamePathForLoad() => ResolveGamePathCore(rematerialize: true);

    private static ResolvedGamePath ResolveGamePathCore(bool rematerialize)
    {
        var settings = SettingsManager.Instance;
        if (settings.HasValidGamePath())
            return ResolvePath(settings.StarfieldDataPath!, rematerialize);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var autoPath = GetGamePathFromRegistry();
            settings.StarfieldDataPath = autoPath;
            return ResolvePath(autoPath, rematerialize);
        }

        throw new InvalidOperationException(
            "Starfield data path is not configured. Please set the game path in File > Set Game Path.");
    }

    public static ResolvedGamePath ResolvePath(string sourcePath, bool rematerialize = false)
    {
        lock (_lock)
        {
            if (!rematerialize &&
                string.Equals(_cachedSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase) &&
                _cachedResolvedPath != null)
            {
                return _cachedResolvedPath;
            }

            var mo2 = ModOrganizerProfile.TryResolve(sourcePath);
            var resolved = mo2 != null
                ? new ResolvedGamePath(mo2.MaterializeMergedDataFolder(Path.Combine(AppDataFolder.GetAppDataFolder(), "mo2_merged_data")), mo2.PluginsTxtPath, mo2)
                : new ResolvedGamePath(sourcePath, null, null);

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
