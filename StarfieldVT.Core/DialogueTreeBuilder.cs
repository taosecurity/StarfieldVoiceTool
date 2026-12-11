using System.Diagnostics;
using System.Runtime.InteropServices;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Starfield;
using Mutagen.Bethesda.Strings;

using Serilog;

using StarfieldVT.Core.Models;

namespace StarfieldVT.Core
{
    using VoiceType = Models.VoiceType;

    public class DialogueTreeBuilder
    {
        // reporting every quest floods the UI thread with thousands of updates
        private const int ProgressInterval = 25;

        private readonly VoiceLineTreeCacheManager _voiceLineTreeCacheManager = new VoiceLineTreeCacheManager();
        private readonly LuceneManager _luceneManager = LuceneManager.Instance();
        private int _lineCount = 0;
        private int _unvoicedCount = 0;

        public List<Master> BuildTree(string dataFolderPath, string gameFingerprint, bool includeAllModVoices,
            IProgress<EsmLoadingProgress> progress, CancellationToken cancellationToken)
        {
            string? mo2PluginsTxtPath = null;
            if ((ModOrganizerProfile.TryResolve(SettingsManager.Instance.StarfieldDataPath) ?? ModOrganizerProfile.TryResolve(dataFolderPath)) is { } mo2)
            {
                progress.Report(new EsmLoadingProgress { Message = "Linking Mod Organizer 2 virtual Data folder..." });
                var mergedDir = Path.Combine(StarfieldVT.Core.Filesystem.AppDataFolder.GetAppDataFolder(), "mo2_merged_data");
                dataFolderPath = mo2.MaterializeMergedDataFolder(mergedDir);
                var fakeLocalAppData = Path.Combine(StarfieldVT.Core.Filesystem.AppDataFolder.GetAppDataFolder(), "mo2_localappdata");
                var fakeStarfieldDir = Path.Combine(fakeLocalAppData, "Starfield");
                Directory.CreateDirectory(fakeStarfieldDir);
                if (File.Exists(mo2.PluginsTxtPath))
                    File.Copy(mo2.PluginsTxtPath, Path.Combine(fakeStarfieldDir, "Plugins.txt"), overwrite: true);
                mo2PluginsTxtPath = mo2.PluginsTxtPath;
            }

            var stopwatch = Stopwatch.StartNew();

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                EnsureLinuxPluginsFile(dataFolderPath);

            using var env = BuildEnvironment(dataFolderPath, mo2PluginsTxtPath);

            progress.Report(new EsmLoadingProgress { Message = "Reading voice archives..." });
            var wemMap = new VoiceArchiveManager(dataFolderPath, includeAllModVoices).BuildWemMap();

            var plugins = env.LoadOrder.ListedOrder.Where(esm => esm is { Enabled: true, ExistsOnDisk: true }).ToList();
            var tree = new List<Master>();
            for (var i = 0; i < plugins.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var master = BuildMaster(plugins[i], i + 1, plugins.Count, wemMap, progress, cancellationToken);
                if (master != null)
                {
                    tree.Add(master);
                }
            }

            // commit the index before writing the cache, so a cache never exists without its index
            _luceneManager.CommitWrites();
            cancellationToken.ThrowIfCancellationRequested();
            Log.Information("Saving generated tree to cache");
            _voiceLineTreeCacheManager.SaveCurrentTree(tree, gameFingerprint);

            Log.Information("Found {LineCount} lines in {Seconds} seconds", _lineCount, stopwatch.Elapsed.TotalSeconds);
            return tree;
        }

        private Master? BuildMaster(IModListingGetter<IStarfieldModGetter> esm, int pluginNumber, int pluginCount,
            Dictionary<WemKey, List<WemFileReference>> wemMap, IProgress<EsmLoadingProgress> progress,
            CancellationToken cancellationToken)
        {
            Log.Information("Loading plugin {FileName}", esm.FileName);
            _unvoicedCount = 0;
            var linesByVoiceType = new Dictionary<string, List<VoiceLine>>();
            var quests = esm.Mod?.Quests.ToList() ?? [];

            for (var questNumber = 1; questNumber <= quests.Count; questNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var quest = quests[questNumber - 1];
                Log.Debug("Parsing quest {EditorId} in {FileName}", quest.EditorID, esm.FileName);

                if (questNumber == 1 || questNumber % ProgressInterval == 0 || questNumber == quests.Count)
                {
                    progress.Report(new EsmLoadingProgress
                    {
                        EsmName = esm.FileName,
                        PluginNumber = pluginNumber,
                        PluginCount = pluginCount,
                        Num = questNumber,
                        Total = quests.Count
                    });
                }

                foreach (var dt in quest.DialogTopics)
                {
                    Log.Debug("Parsing dialogue {Name} in {FileName}", dt.Name, esm.FileName);
                    foreach (var resp in dt.Responses)
                    {
                        // responses without TROTs first, as before
                        foreach (var innerResp in resp.Responses.OrderBy(innerResp => innerResp.TROTs.Count > 0))
                        {
                            ProcessResponse(innerResp, esm, linesByVoiceType, wemMap);
                        }
                    }
                }
            }

            if (_unvoicedCount > 0)
            {
                Log.Information(
                    "{Count} dialogue responses in {FileName} have no voice file (normal for player lines and unvoiced text)",
                    _unvoicedCount, esm.FileName);
            }

            var voiceTypes = linesByVoiceType.Select(voiceType => new VoiceType
            {
                FromMaster = esm.FileName,
                EditorId = voiceType.Key,
                VoiceLines = voiceType.Value
            }).OrderBy(voiceType => voiceType.EditorId).ToList();

            return voiceTypes.Count > 0 ? new Master(esm.FileName, voiceTypes) : null;
        }

        /// <summary>
        /// The game environment for the data folder. The load order is read first, without loading any
        /// plugin, and repaired, because Mutagen's Build() fails if any plugin's master isn't loaded before
        /// it. Plugins that aren't in this Data folder (or whose masters aren't) are dropped. Masters that
        /// are on disk but not in the order, such as Creations the game loads from its content catalog
        /// (SFBGS050.esm and others), are added before the first plugin that needs them. On Windows without
        /// a Plugins.txt, the other plugins in the Data folder are added after the game's built-in ones, as
        /// the Linux Plugins.txt fallback does.
        /// </summary>
        private static IGameEnvironment<IStarfieldMod, IStarfieldModGetter> BuildEnvironment(string dataFolderPath, string? mo2PluginsTxtPath = null)
        {
            var noPluginsTxt = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !File.Exists(GameFingerprint.PluginsTxtPath);
            var officialMasters = new[] { "Starfield.esm", "Constellation.esm", "OldMars.esm", "BlueprintShips-Starfield.esm", "ShatteredSpace.esm", "SFBGS003.esm", "SFBGS004.esm", "SFBGS006.esm", "SFBGS007.esm", "SFBGS008.esm", "sfbgs00d.esm", "SFBGS047.esm", "SFBGS050.esm" };
            var enabled = (mo2PluginsTxtPath != null && File.Exists(mo2PluginsTxtPath))
                ? officialMasters.Concat(
                    File.ReadAllLines(mo2PluginsTxtPath)
                        .Select(l => l.Trim())
                        .Where(l => l.StartsWith('*') && VoicePaths.IsPluginName(l[1..]))
                        .Select(l => l[1..]))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : LoadOrder.GetLoadOrderListings(GameRelease.Starfield, dataFolderPath, throwOnMissingMods: false)
                    .Where(listing => listing.Enabled)
                    .Select(listing => listing.ModKey.FileName.String)
                    .ToList();
            Log.Information("Load order has {Count} enabled plugins", enabled.Count);

            var unreadable = new List<string>();
            var onDisk = LoadOrderFallback.ReadDataFolderPlugins(dataFolderPath, unreadable);
            var kept = LoadOrderFallback.KeepLoadable(enabled, onDisk, out var notOnDisk, out var missingMasters,
                out var addedMasters);
            // unreadable plugins were logged when their header was read; they are on disk, not missing
            notOnDisk.RemoveAll(name => unreadable.Contains(name, StringComparer.OrdinalIgnoreCase));
            if (addedMasters.Count > 0)
            {
                Log.Information("Also loading {Plugins}: masters of enabled plugins that are in the Data folder " +
                                "but not in the load order (the game loads Creations from its content catalog)",
                    addedMasters);
            }
            if (notOnDisk.Count > 0)
            {
                Log.Warning("{Count} plugins in the load order are not in {DataFolder} and are skipped " +
                            "(Plugins.txt is shared by every Starfield install on this PC): {Plugins}",
                    notOnDisk.Count, dataFolderPath, notOnDisk);
            }
            foreach (var (plugin, master) in missingMasters)
            {
                if (unreadable.Contains(master, StringComparer.OrdinalIgnoreCase))
                    Log.Warning("Skipping {Plugin}: its master {Master} can't be read (see above)", plugin, master);
                else
                    Log.Warning("Skipping {Plugin}: master {Master} is not in the Data folder or loads after it", plugin, master);
            }

            var unlisted = noPluginsTxt ? LoadOrderFallback.FindUnlistedPlugins(onDisk, kept) : [];
            if (unlisted.Count > 0)
            {
                Log.Information("No Plugins.txt at {Path}; also reading {Plugins} from the Data folder",
                    GameFingerprint.PluginsTxtPath, unlisted);
            }
            return GameEnvironment.Typical.Builder<IStarfieldMod, IStarfieldModGetter>(GameRelease.Starfield)
                .WithTargetDataFolder(dataFolderPath)
                .WithLoadOrder(kept.Concat(unlisted).Select(name => ModKey.FromFileName(name)).ToArray())
                .Build();
        }

        private static void EnsureLinuxPluginsFile(string dataFolderPath)
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Environment.SetEnvironmentVariable("LocalAppData", localAppData);

            var pluginsDir = Path.Combine(localAppData, "Starfield");
            Directory.CreateDirectory(pluginsDir);
            var pluginsPath = Path.Combine(pluginsDir, "Plugins.txt");

            if (!File.Exists(pluginsPath))
            {
                Log.Information("Creating Plugins.txt for Linux at {Path}", pluginsPath);
                var plugins = new[] { "*.esm", "*.esp", "*.esl" }
                    .SelectMany(p => Directory.EnumerateFiles(dataFolderPath, p))
                    .Select(f => "*" + Path.GetFileName(f));
                File.WriteAllLines(pluginsPath, plugins);
            }
        }

                private static readonly System.Text.Encoding Win1252 = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? System.Text.Encoding.Latin1;

        private static string FixMojibake(string text)
        {
            // Detect typical UTF-8 bytes decoded as Windows-1252 / Latin-1 (e.g. wÃ¼rde -> würde, schÃ¶n -> schön)
            if (text.IndexOfAny(['Ã', 'Å', 'Ä', 'Â', 'Ð', 'Ñ', 'Ø', 'Ù']) < 0)
                return text;
            // Skip if text already contains native non-Win1252 characters (e.g. valid Cyrillic, Polish, CJK)
            if (text.Any(c => c > 0xFF && Win1252.GetBytes(new[] { c })[0] == (byte)'?'))
                return text;
            try
            {
                var bytes = Win1252.GetBytes(text);
                var decoded = System.Text.Encoding.UTF8.GetString(bytes);
                if (!decoded.Contains('\uFFFD') && decoded != text)
                    return decoded;
            }
            catch { }
            return text;
        }

        private void ProcessResponse(IDialogResponseGetter innerResp, IModListingGetter<IStarfieldModGetter> esm,
            Dictionary<string, List<VoiceLine>> linesByVoiceType, Dictionary<WemKey, List<WemFileReference>> wemMap)
        {
            var wemFileName = VoicePaths.GetArchiveWemFileName(innerResp.WEMFile);
            if (!wemMap.TryGetValue(new WemKey(esm.FileName, wemFileName), out var wemFileRefs))
            {
                // most responses without audio are player lines (the player is unvoiced), so this is expected
                Log.Debug("No voice file {WemFile} for {FileName}, continuing on.", wemFileName, esm.FileName);
                _unvoicedCount++;
                return;
            }

            if ((!innerResp.Text.TryLookup(Language.English, out var innerRespText) || string.IsNullOrEmpty(innerRespText)))
            {
                innerRespText = innerResp.Text.String;
            }
            if (string.IsNullOrEmpty(innerRespText))
            {
                return;
            }
            innerRespText = FixMojibake(innerRespText);

            foreach (var wemFile in wemFileRefs)
            {
                var voiceLine = new VoiceLine(wemFile.WemPath, innerRespText, esm.FileName, wemFile.VoiceType);
                if (!linesByVoiceType.TryGetValue(wemFile.VoiceType, out var lines))
                {
                    lines = [];
                    linesByVoiceType.Add(wemFile.VoiceType, lines);
                }

                lines.Add(voiceLine);
                _luceneManager.AddDocumentWithoutCommitting(voiceLine);
                _lineCount++;
            }
        }
    }
}
