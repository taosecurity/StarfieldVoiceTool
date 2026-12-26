using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Starfield;

using Serilog;

using StarfieldVT.Core.Filesystem;

namespace StarfieldVT.Core;

public class StarfieldManager
{
    private static readonly object _lock = new();
    private static string? _cachedSourcePath;
    private static string? _cachedAppDataFolder;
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

    public static ResolvedGamePath ResolvePath(string sourcePath, bool rematerialize = false, string? appDataFolder = null)
    {
        lock (_lock)
        {
            var appData = appDataFolder ?? AppDataFolder.GetAppDataFolder();
            if (!rematerialize &&
                string.Equals(_cachedSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_cachedAppDataFolder, appData, StringComparison.OrdinalIgnoreCase) &&
                _cachedResolvedPath != null)
            {
                return _cachedResolvedPath;
            }

            var mo2 = ModOrganizerProfile.TryResolve(sourcePath);
            ResolvedGamePath resolved;
            if (mo2 != null)
            {
                var mergedDir = GetMergedDataFolder(appData, mo2);
                resolved = new ResolvedGamePath(mo2.MaterializeMergedDataFolder(mergedDir), mo2.PluginsTxtPath, mo2);
            }
            else
            {
                CleanupMergedDataFolders(appData);
                resolved = new ResolvedGamePath(sourcePath, null, null);
            }

            _cachedSourcePath = sourcePath;
            _cachedAppDataFolder = appData;
            _cachedResolvedPath = resolved;
            return resolved;
        }
    }

    private static string GetMergedDataFolder(string appDataFolder, ModOrganizerProfile mo2)
    {
        var profileKey = Path.GetFullPath(mo2.ProfileDir).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileKey))).ToLowerInvariant();
        return Path.Combine(appDataFolder, $"mo2_merged_data_{hash[..16]}");
    }

    private static void CleanupMergedDataFolders(string appDataFolder)
    {
        try
        {
            if (!Directory.Exists(appDataFolder)) return;
            foreach (var dir in Directory.EnumerateDirectories(appDataFolder, "mo2_merged_data*"))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                    Log.Information("Deleted old MO2 merged Data folder {Path}", dir);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Could not delete old MO2 merged Data folder {Path}", dir);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not clean up old MO2 merged Data folders in {Path}", appDataFolder);
        }
    }

    internal static string GetGamePathFromRegistry()
    {
        using var env = GameEnvironment.Typical.Starfield(StarfieldRelease.Starfield);
        return env.DataFolderPath.Path;
    }
}
