using System.Runtime.InteropServices;
using Serilog;

namespace StarfieldVT.Core;

public sealed class ModOrganizerProfile
{
    public string InstanceRoot { get; }
    public string ProfileDir { get; }
    public string BaseGameDataPath { get; }
    public string PluginsTxtPath { get; }
    public string ModListTxtPath { get; }
    public IReadOnlyList<string> OrderedDataFolders { get; }

    private ModOrganizerProfile(
        string instanceRoot, string profileDir, string baseGameDataPath,
        string pluginsTxtPath, string modListTxtPath, IReadOnlyList<string> orderedDataFolders)
    {
        InstanceRoot = instanceRoot;
        ProfileDir = profileDir;
        BaseGameDataPath = baseGameDataPath;
        PluginsTxtPath = pluginsTxtPath;
        ModListTxtPath = modListTxtPath;
        OrderedDataFolders = orderedDataFolders;
    }

    public static bool IsModOrganizerPath(string? path) => TryResolve(path) != null;

    public static ModOrganizerProfile? TryResolve(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        var path = SettingsManager.CleanUpTypedPath(rawPath);
        if (!Directory.Exists(path)) return null;

        string? instanceRoot = null;
        string? profileDir = null;

        if (File.Exists(Path.Combine(path, "modlist.txt")))
        {
            profileDir = path;
            var parent = Directory.GetParent(path);
            if (parent != null && parent.Name.Equals("profiles", StringComparison.OrdinalIgnoreCase))
                instanceRoot = parent.Parent?.FullName;
        }

        if (instanceRoot == null && File.Exists(Path.Combine(path, "ModOrganizer.ini")))
            instanceRoot = path;

        if (instanceRoot == null) return null;

        var ini = ParseIni(Path.Combine(instanceRoot, "ModOrganizer.ini"));
        string? baseData = null;
        if (ini.TryGetValue("gamePath", out var rawGamePath))
        {
            var cleaned = UnescapeMo2Path(rawGamePath);
            if (File.Exists(Path.Combine(cleaned, "Data", "Starfield.esm")))
                baseData = Path.Combine(cleaned, "Data");
            else if (File.Exists(Path.Combine(cleaned, "Starfield.esm")))
                baseData = cleaned;
        }

        baseData ??= SettingsManager.Instance.TryAutoDetectGamePath();
        if (baseData == null || !File.Exists(Path.Combine(baseData, "Starfield.esm")))
            return null;

        var baseDir = ResolveBaseDir(ini, instanceRoot);
        var profilesBase = ResolveMo2Dir(ini, baseDir, "profiles_directory", "profiles");
        var modsBase = ResolveMo2Dir(ini, baseDir, "mod_directory", "mods");
        var overwriteDir = ResolveMo2Dir(ini, baseDir, "overwrite_directory", "overwrite");

        if (profileDir == null)
        {
            if (ini.TryGetValue("selected_profile", out var sp))
            {
                var candidate = Path.IsPathRooted(UnescapeMo2Path(sp))
                    ? UnescapeMo2Path(sp)
                    : Path.Combine(profilesBase, UnescapeMo2Path(sp));
                if (Directory.Exists(candidate)) profileDir = candidate;
            }
            if (profileDir == null && Directory.Exists(profilesBase))
                profileDir = Directory.EnumerateDirectories(profilesBase)
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "modlist.txt")));
        }

        if (profileDir == null || !Directory.Exists(profileDir)) return null;

        var modlistPath = Path.Combine(profileDir, "modlist.txt");
        var pluginsPath = Path.Combine(profileDir, "plugins.txt");
        if (!File.Exists(pluginsPath)) pluginsPath = GameFingerprint.PluginsTxtPath;

        var orderedFolders = new List<string>();
        if (Directory.Exists(overwriteDir)) orderedFolders.Add(overwriteDir);
        if (File.Exists(modlistPath) && Directory.Exists(modsBase))
        {
            foreach (var rawLine in File.ReadLines(modlistPath))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith('+')) continue;
                var modName = line[1..];
                if (modName.EndsWith("_separator", StringComparison.OrdinalIgnoreCase)) continue;
                var modFolder = Path.Combine(modsBase, modName);
                if (Directory.Exists(modFolder)) orderedFolders.Add(modFolder);
            }
        }
        orderedFolders.Add(baseData);
        return new ModOrganizerProfile(instanceRoot, profileDir, baseData, pluginsPath, modlistPath, orderedFolders);
    }

    private static string ResolveBaseDir(Dictionary<string, string> ini, string instanceRoot)
    {
        if (ini.TryGetValue("base_directory", out var val))
        {
            var u = UnescapeMo2Path(val).Replace("%BASE_DIR%", instanceRoot, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(u))
                return Path.IsPathRooted(u) ? u : Path.Combine(instanceRoot, u);
        }

        return instanceRoot;
    }

    private static string ResolveMo2Dir(Dictionary<string, string> ini, string baseDir, string key, string sub)
    {
        if (ini.TryGetValue(key, out var val))
        {
            var u = UnescapeMo2Path(val).Replace("%BASE_DIR%", baseDir, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(u))
                return Path.IsPathRooted(u) ? u : Path.Combine(baseDir, u);
        }

        return Path.Combine(baseDir, sub);
    }

    private static string UnescapeMo2Path(string v)
    {
        v = v.Trim();
        if (v.StartsWith("@ByteArray(", StringComparison.OrdinalIgnoreCase) && v.EndsWith(')'))
            v = v["@ByteArray(".Length..^1];
        v = v.Replace("\\\\", "\\").Trim('"');
        if (OperatingSystem.IsWindows())
            v = v.Replace("/", "\\");
        return v;
    }

    private static Dictionary<string, string> ParseIni(string iniPath)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(iniPath)) return dict;
        foreach (var raw in File.ReadLines(iniPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#' or '[') continue;
            var eq = line.IndexOf('=');
            if (eq > 0) dict.TryAdd(line[..eq].Trim(), line[(eq + 1)..].Trim());
        }
        return dict;
    }

    public string MaterializeMergedDataFolder(string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        var desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in OrderedDataFolders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (VoicePaths.IsPluginName(name) || name.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                    desired.TryAdd(name, file);
            }
        }

        foreach (var existing in Directory.EnumerateFiles(targetDir))
        {
            if (!desired.ContainsKey(Path.GetFileName(existing)))
                File.Delete(existing);
        }

        foreach (var (name, src) in desired)
        {
            var dst = Path.Combine(targetDir, name);
            var dstInfo = new FileInfo(dst);
            if (dstInfo.Exists || dstInfo.LinkTarget != null)
            {
                if (IsSameLink(dst, src))
                    continue;
                File.Delete(dst);
            }

            LinkOrThrow(src, dst);
        }

        var targetVoice = Path.Combine(targetDir, "Sound", "Voice");
        if (Directory.Exists(targetVoice))
            Directory.Delete(targetVoice, true);

        foreach (var folder in OrderedDataFolders)
        {
            var vf = VoiceArchiveManager.FindChildFolder(VoiceArchiveManager.FindChildFolder(folder, "Sound"), "Voice");
            if (vf == null) continue;
            foreach (var src in Directory.EnumerateFiles(vf, "*", SearchOption.AllDirectories))
            {
                var dst = Path.Combine(targetVoice, Path.GetRelativePath(vf, src));
                var dstInfo = new FileInfo(dst);
                if (dstInfo.Exists || dstInfo.LinkTarget != null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                LinkOrThrow(src, dst);
            }
        }

        var targetStrings = Path.Combine(targetDir, "Strings");
        if (Directory.Exists(targetStrings))
            Directory.Delete(targetStrings, true);

        foreach (var folder in OrderedDataFolders)
        {
            var sf = VoiceArchiveManager.FindChildFolder(folder, "Strings");
            if (sf == null) continue;
            foreach (var src in Directory.EnumerateFiles(sf))
            {
                if (!src.EndsWith("strings", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileName(src);
                var dst = Path.Combine(targetStrings, name);
                var dstInfo = new FileInfo(dst);
                if (dstInfo.Exists || dstInfo.LinkTarget != null) continue;
                Directory.CreateDirectory(targetStrings);
                LinkOrThrow(src, dst);
            }
        }

        Log.Information("Materialized MO2 Data at {Path} ({Count} plugins/archives)", targetDir, desired.Count);
        return targetDir;
    }

    private static bool IsSameLink(string linkPath, string expectedTarget)
    {
        try
        {
            var fi = new FileInfo(linkPath);
            if (fi.LinkTarget != null)
            {
                var target = fi.LinkTarget;
                if (!Path.IsPathRooted(target))
                    target = Path.GetFullPath(target, Path.GetDirectoryName(linkPath)!);
                return string.Equals(Path.GetFullPath(target), Path.GetFullPath(expectedTarget), StringComparison.OrdinalIgnoreCase);
            }

            var s = new FileInfo(expectedTarget);
            return fi.Exists && s.Exists && fi.Length == s.Length && fi.LastWriteTimeUtc == s.LastWriteTimeUtc;
        }
        catch
        {
            return false;
        }
    }

    private static void LinkOrThrow(string src, string dst)
    {
        Exception? symlinkError = null;
        try
        {
            File.CreateSymbolicLink(dst, src);
            return;
        }
        catch (Exception ex)
        {
            symlinkError = ex;
        }

        Exception? hardLinkError = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (CreateHardLink(dst, src, IntPtr.Zero))
                    return;
                hardLinkError = new IOException($"CreateHardLink failed (Win32 error {Marshal.GetLastWin32Error()}).");
            }
            catch (Exception ex)
            {
                hardLinkError = ex;
            }
        }

        var sameVolumeHint = OperatingSystem.IsWindows()
            ? " Put the Starfield Voice Tool app data folder and the MO2 mods/game files on the same drive so hardlinks work, or enable Windows Developer Mode (or run as administrator) so symlinks work."
            : " Put the Starfield Voice Tool app data folder and the MO2 mods/game files on the same filesystem so hardlinks work, or make sure symlinks are allowed.";

        throw new InvalidOperationException(
            $"Could not link \"{src}\" to \"{dst}\". Mod Organizer 2 mode needs symlinks or hardlinks and never copies game/mod archives." +
            sameVolumeHint +
            $" Symlink error: {symlinkError.Message}" +
            (hardLinkError != null ? $" Hardlink error: {hardLinkError.Message}" : string.Empty),
            hardLinkError ?? symlinkError);
    }

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
