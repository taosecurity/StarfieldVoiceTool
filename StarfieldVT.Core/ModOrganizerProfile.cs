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

        var profilesBase = ResolveMo2Dir(ini, instanceRoot, "profiles_directory", "profiles");
        var modsBase = ResolveMo2Dir(ini, instanceRoot, "mod_directory", "mods");
        var overwriteDir = ResolveMo2Dir(ini, instanceRoot, "overwrite_directory", "overwrite");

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

    private static string ResolveMo2Dir(Dictionary<string, string> ini, string root, string key, string sub)
    {
        if (ini.TryGetValue(key, out var val))
        {
            var u = UnescapeMo2Path(val).Replace("%BASE_DIR%", root, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(u)) return Path.IsPathRooted(u) ? u : Path.Combine(root, u);
        }
        return Path.Combine(root, sub);
    }

    private static string UnescapeMo2Path(string v)
    {
        v = v.Trim();
        if (v.StartsWith("@ByteArray(", StringComparison.OrdinalIgnoreCase) && v.EndsWith(')'))
            v = v["@ByteArray(".Length..^1];
        return v.Replace("\\\\", "\\").Replace("/", "\\").Trim('"');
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
                try { File.Delete(existing); } catch { }
        }
        foreach (var (name, src) in desired)
        {
            var dst = Path.Combine(targetDir, name);
            if (File.Exists(dst))
            {
                var s = new FileInfo(src); var d = new FileInfo(dst);
                if (s.Length == d.Length && s.LastWriteTimeUtc == d.LastWriteTimeUtc) continue;
                try { File.Delete(dst); } catch { continue; }
            }
            LinkOrCopy(src, dst);
        }
        var targetVoice = Path.Combine(targetDir, "Sound", "Voice");
        if (Directory.Exists(targetVoice)) try { Directory.Delete(targetVoice, true); } catch { }
        foreach (var folder in OrderedDataFolders)
        {
            var vf = VoiceArchiveManager.FindChildFolder(VoiceArchiveManager.FindChildFolder(folder, "Sound"), "Voice");
            if (vf == null) continue;
            foreach (var src in Directory.EnumerateFiles(vf, "*", SearchOption.AllDirectories))
            {
                var dst = Path.Combine(targetVoice, Path.GetRelativePath(vf, src));
                if (File.Exists(dst)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                LinkOrCopy(src, dst);
            }
        }
        Log.Information("Materialized MO2 Data at {Path} ({Count} plugins/archives)", targetDir, desired.Count);
        return targetDir;
    }

    private static void LinkOrCopy(string src, string dst)
    {
        try { File.CreateSymbolicLink(dst, src); return; } catch { }
        try { if (OperatingSystem.IsWindows() && CreateHardLink(dst, src, IntPtr.Zero)) return; } catch { }
        File.Copy(src, dst, overwrite: true);
    }

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
