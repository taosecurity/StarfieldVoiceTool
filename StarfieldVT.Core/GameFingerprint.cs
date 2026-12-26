using System.Security.Cryptography;
using System.Text;

using StarfieldVT.Core.Sounds;

namespace StarfieldVT.Core;

/// <summary>
/// A hash of the things the voice line cache depends on: which data folder is used, the plugins and
/// archives in it and the loose string files in its Strings folder (name, size, modified time), and the
/// load order in Plugins.txt. For Mod Organizer 2 profiles, the loose soundbank files in
/// Sound\Soundbanks count too. A game update, a new mod, a new translation or a load order change all
/// produce a different fingerprint. With all mod voices included,
/// the loose voice files and the option itself count too.
/// </summary>
public static class GameFingerprint
{
    private static readonly string[] Extensions = [".esm", ".esp", ".esl", ".ba2"];

    public static string PluginsTxtPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Starfield", "Plugins.txt");

    public static string Compute(string dataFolderPath, bool includeAllModVoices = false, ModOrganizerProfile? mo2Profile = null) =>
        Compute(dataFolderPath, PluginsTxtPath, includeAllModVoices, mo2Profile);

    public static string Compute(string dataFolderPath, string pluginsTxtPath, bool includeAllModVoices = false, ModOrganizerProfile? mo2Profile = null)
    {
        var mo2 = mo2Profile ?? ModOrganizerProfile.TryResolve(dataFolderPath);
        if (mo2 != null)
        {
            var sbMo2 = new StringBuilder();
            sbMo2.AppendLine("mo2").AppendLine(Path.GetFullPath(mo2.ProfileDir).ToLowerInvariant());
            if (File.Exists(mo2.ModListTxtPath)) sbMo2.AppendLine(File.ReadAllText(mo2.ModListTxtPath));
            if (File.Exists(mo2.PluginsTxtPath)) sbMo2.AppendLine(File.ReadAllText(mo2.PluginsTxtPath));

            var stringsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var soundbanksByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var voiceFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var folder in mo2.OrderedDataFolders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var info in Directory.EnumerateFiles(folder)
                    .Where(f => Extensions.Any(ext => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                    .Select(f => new FileInfo(f)).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
                {
                    sbMo2.Append(info.Name.ToLowerInvariant()).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).AppendLine();
                }

                var sf = VoiceArchiveManager.FindChildFolder(folder, "Strings");
                if (sf != null)
                {
                    foreach (var file in Directory.EnumerateFiles(sf)
                        .Where(f => f.EndsWith("strings", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        stringsByName.TryAdd(Path.GetFileName(file), file);
                    }
                }

                var sbf = VoiceArchiveManager.FindChildFolder(VoiceArchiveManager.FindChildFolder(folder, "Sound"), "Soundbanks");
                if (sbf != null)
                {
                    foreach (var file in Directory.EnumerateFiles(sbf)
                        .Where(f => SoundIndex.IsSoundbankFile("sound/soundbanks/" + Path.GetFileName(f)))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        soundbanksByName.TryAdd(Path.GetFileName(file), file);
                    }
                }

                if (includeAllModVoices)
                {
                    var vf = VoiceArchiveManager.FindChildFolder(VoiceArchiveManager.FindChildFolder(folder, "Sound"), "Voice");
                    if (vf != null)
                    {
                        foreach (var file in Directory.EnumerateFiles(vf, "*", SearchOption.AllDirectories)
                            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        {
                            voiceFiles.TryAdd(Path.GetRelativePath(vf, file), file);
                        }
                    }
                }
            }

            foreach (var (name, path) in stringsByName.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(path);
                sbMo2.Append("strings\\").Append(name.ToLowerInvariant()).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).AppendLine();
            }

            foreach (var (name, path) in soundbanksByName.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(path);
                sbMo2.Append("soundbanks\\").Append(name.ToLowerInvariant()).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).AppendLine();
            }

            if (includeAllModVoices)
            {
                sbMo2.AppendLine("include all mod voices");
                foreach (var (rel, path) in voiceFiles.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(path);
                    sbMo2.Append("voice\\").Append(rel.ToLowerInvariant()).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).AppendLine();
                }
            }
            else
            {
                sbMo2.AppendLine("en-voices");
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sbMo2.ToString())));
        }

        var sb = new StringBuilder();
        sb.AppendLine(Path.GetFullPath(dataFolderPath).ToLowerInvariant());

        if (Directory.Exists(dataFolderPath))
        {
            var stringsFolder = Path.Combine(dataFolderPath, "Strings");
            var files = Directory.EnumerateFiles(dataFolderPath)
                .Where(file => Extensions.Any(ext => file.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                .Concat(Directory.Exists(stringsFolder)
                    ? Directory.EnumerateFiles(stringsFolder)
                        .Where(file => file.EndsWith("strings", StringComparison.OrdinalIgnoreCase))
                    : [])
                .Select(file => new FileInfo(file))
                .OrderBy(info => info.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var info in files)
            {
                sb.Append(info.Name).Append('|')
                    .Append(info.Length).Append('|')
                    .Append(info.LastWriteTimeUtc.Ticks).AppendLine();
            }
        }

        if (includeAllModVoices)
        {
            sb.AppendLine("include all mod voices");
            foreach (var file in VoiceArchiveManager.GetLooseVoiceFiles(dataFolderPath))
            {
                var info = new FileInfo(Path.Combine(dataFolderPath, file.Path));
                sb.Append(file.Path.ToLowerInvariant()).Append('|')
                    .Append(info.Length).Append('|')
                    .Append(info.LastWriteTimeUtc.Ticks).AppendLine();
            }
        }

        if (File.Exists(pluginsTxtPath))
        {
            sb.AppendLine(File.ReadAllText(pluginsTxtPath));
        }
        else
        {
            // without a Plugins.txt every plugin in Data is read (LoadOrderFallback)
            sb.AppendLine("no Plugins.txt: all Data plugins");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
