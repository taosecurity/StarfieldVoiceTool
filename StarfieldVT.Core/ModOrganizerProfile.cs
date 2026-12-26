using System.Runtime.InteropServices;
using System.Text;

using Serilog;

using StarfieldVT.Core.Sounds;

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

        // A normal Data folder is never an MO2 path, even if it happens to contain a
        // ModOrganizer.ini or modlist.txt file.
        if (File.Exists(Path.Combine(path, "Starfield.esm"))) return null;

        var hasModList = File.Exists(Path.Combine(path, "modlist.txt"));
        var hasIni = File.Exists(Path.Combine(path, "ModOrganizer.ini"));
        if (!hasModList && !hasIni) return null;

        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException(
                "Mod Organizer 2 profile support is only available on Windows. " +
                "On Linux or macOS, set the game path to Starfield's Data folder instead.");

        string? instanceRoot = null;
        string? profileDir = null;

        if (hasModList)
        {
            profileDir = path;
            var parent = Directory.GetParent(path);
            if (parent != null && parent.Name.Equals("profiles", StringComparison.OrdinalIgnoreCase))
            {
                instanceRoot = parent.Parent?.FullName;
                if (instanceRoot == null || !File.Exists(Path.Combine(instanceRoot, "ModOrganizer.ini")))
                    throw new InvalidOperationException(
                        $"The Mod Organizer 2 profile folder \"{path}\" is inside a \"profiles\" folder, but its instance folder " +
                        $"\"{instanceRoot ?? parent.Parent?.FullName ?? parent.FullName}\" has no ModOrganizer.ini. " +
                        "Point to a complete Mod Organizer 2 instance folder or to a profile folder inside one.");
            }
        }

        if (instanceRoot == null && hasIni)
            instanceRoot = path;

        if (instanceRoot == null) return null;

        var ini = ParseIni(Path.Combine(instanceRoot, "ModOrganizer.ini"));
        var baseDir = ResolveBaseDir(ini, instanceRoot);
        var profilesBase = ResolveMo2Dir(ini, baseDir, "profiles_directory", "profiles");
        var modsBase = ResolveMo2Dir(ini, baseDir, "mod_directory", "mods");
        var overwriteDir = ResolveMo2Dir(ini, baseDir, "overwrite_directory", "overwrite");

        if (profileDir == null)
        {
            if (!ini.TryGetValue("selected_profile", out var sp) || string.IsNullOrWhiteSpace(sp))
                throw new InvalidOperationException(
                    $"ModOrganizer.ini in \"{instanceRoot}\" has no selected_profile. " +
                    "Select a profile in Mod Organizer 2, or point to a profile folder that contains modlist.txt.");

            var profileName = UnescapeMo2Path(sp);
            var candidate = Path.IsPathRooted(profileName)
                ? profileName
                : Path.Combine(profilesBase, profileName);
            if (!Directory.Exists(candidate))
                throw new InvalidOperationException(
                    $"The selected profile \"{profileName}\" in \"{Path.Combine(instanceRoot, "ModOrganizer.ini")}\" was not found at \"{candidate}\".");
            profileDir = candidate;
        }

        if (!Directory.Exists(profileDir)) return null;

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
        {
            v = DecodeByteArray(v["@ByteArray(".Length..^1]);
        }
        else
        {
            v = v.Replace("\\\\", "\\");
        }
        v = v.Trim('"');
        if (OperatingSystem.IsWindows())
            v = v.Replace("/", "\\");
        return v;
    }

    /// <summary>
    /// Decode the contents of an MO2 @ByteArray(...) value. Qt escapes backslashes and quotes with a
    /// backslash and non-ASCII bytes as \xHH; those bytes are UTF-8 (for example Fran\xc3\xa7ais is
    /// Français).
    /// </summary>
    private static string DecodeByteArray(string inner)
    {
        var bytes = new List<byte>(inner.Length);
        for (var i = 0; i < inner.Length; i++)
        {
            var c = inner[i];
            if (c == '\\' && i + 1 < inner.Length)
            {
                var next = inner[i + 1];
                if ((next is 'x' or 'X') && i + 3 < inner.Length &&
                    TryParseHex(inner[i + 2], out var hi) && TryParseHex(inner[i + 3], out var lo))
                {
                    bytes.Add((byte)((hi << 4) | lo));
                    i += 3;
                    continue;
                }
                if (next is '\\' or '"')
                {
                    bytes.Add((byte)next);
                    i++;
                    continue;
                }
            }

            if (c < 0x80)
            {
                bytes.Add((byte)c);
            }
            else if (char.IsHighSurrogate(c) && i + 1 < inner.Length && char.IsLowSurrogate(inner[i + 1]))
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(inner.Substring(i, 2)));
                i++;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static bool TryParseHex(char c, out int value)
    {
        if (c is >= '0' and <= '9') { value = c - '0'; return true; }
        if (c is >= 'a' and <= 'f') { value = c - 'a' + 10; return true; }
        if (c is >= 'A' and <= 'F') { value = c - 'A' + 10; return true; }
        value = 0;
        return false;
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
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException(
                "Mod Organizer 2 profile support is only available on Windows. " +
                "On Linux or macOS, set the game path to Starfield's Data folder instead.");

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

        var targetSoundbanks = Path.Combine(targetDir, "Sound", "Soundbanks");
        if (Directory.Exists(targetSoundbanks))
            Directory.Delete(targetSoundbanks, true);

        foreach (var folder in OrderedDataFolders)
        {
            var sbf = VoiceArchiveManager.FindChildFolder(VoiceArchiveManager.FindChildFolder(folder, "Sound"), "Soundbanks");
            if (sbf == null) continue;
            foreach (var src in Directory.EnumerateFiles(sbf).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(src);
                if (!SoundIndex.IsSoundbankFile("sound/soundbanks/" + name)) continue;
                var dst = Path.Combine(targetSoundbanks, name);
                var dstInfo = new FileInfo(dst);
                if (dstInfo.Exists || dstInfo.LinkTarget != null) continue;
                Directory.CreateDirectory(targetSoundbanks);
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

        throw new InvalidOperationException(
            $"Could not link \"{src}\" to \"{dst}\". Mod Organizer 2 mode needs symlinks or hardlinks and never copies game/mod archives. " +
            "Enable Windows Developer Mode or run Starfield Voice Tool as administrator so symlinks can be created." +
            $" Symlink error: {symlinkError.Message}" +
            (hardLinkError != null ? $" Hardlink error: {hardLinkError.Message}" : string.Empty),
            hardLinkError ?? symlinkError);
    }

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
