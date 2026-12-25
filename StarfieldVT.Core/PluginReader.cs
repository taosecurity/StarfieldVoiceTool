using System.IO.Abstractions;
using System.Text;

using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments.DI;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Plugins.Order.DI;
using Mutagen.Bethesda.Plugins.Records.DI;
using Mutagen.Bethesda.Starfield;
using Mutagen.Bethesda.Strings;
using Mutagen.Bethesda.Strings.DI;

namespace StarfieldVT.Core;

/// <summary>Opens plugins for reading, with the right decoding for their text.</summary>
public static class PluginReader
{
    /// <summary>
    /// Mods hold their English text (in the plugin, or in _en string files) as UTF-8 (many translations) or
    /// Windows-1252, and nothing says which. Valid UTF-8 is read as UTF-8, and anything else as Windows-1252.
    /// Mutagen's own MutagenEncoding._utf8_1252 can't be used: its UTF-8 half replaces bad bytes instead of
    /// failing, so it never falls back and turns Windows-1252 letters into U+FFFD.
    /// </summary>
    public static readonly IMutagenEncoding EnglishText = new MutagenEncodingFallbackWrapper(
        new MutagenEncodingWrapper(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)),
        MutagenEncoding._1252);

    /// <summary>
    /// Open these plugins of a Data folder, in this order. Mutagen's environment builder has no setting for the
    /// text encoding, so this makes the same load order import that the builder makes, with the encoding added.
    /// </summary>
    public static ILoadOrder<IModListing<IStarfieldModGetter>> Open(string dataFolderPath, IEnumerable<string> pluginNames)
    {
        var fileSystem = new FileSystem();
        var release = new GameReleaseInjection(GameRelease.Starfield);
        var dataFolder = new DataDirectoryInjection(dataFolderPath);
        var files = FileNames(dataFolderPath);
        var stringFiles = FileNames(Path.Combine(dataFolderPath, "Strings"));
        var listings = pluginNames.Select(name =>
            new LoadOrderListing(ModKey.FromFileName(MatchCase(name, files, stringFiles)), enabled: true));
        return new LoadOrderImporter<IStarfieldModGetter>(
                fileSystem,
                dataFolder,
                new LoadOrderListingsInjection(listings),
                new ModImporter<IStarfieldModGetter>(fileSystem, release),
                new MasterFlagsLookupProvider(release, fileSystem, dataFolder))
            .Import(new BinaryReadParameters
            {
                StringsParam = new StringsReadParameters { EncodingProvider = new TextEncodings() }
            });
    }

    /// <summary>
    /// The game ignores upper and lower case in file names, but Mutagen finds a plugin's loose string files only
    /// when they are spelled like the plugin name it is given, and on Linux also the plugin itself. So a plugin
    /// gets its string files' spelling (the game's own are starfield_en.ilstrings for Starfield.esm), or else
    /// its own file's. Linux can't open the plugin under another spelling, so there its own file's always wins.
    /// </summary>
    private static string MatchCase(string name, string[] files, string[] stringFiles)
    {
        var onDisk = Find(files, name) ?? name;
        var modName = Path.GetFileNameWithoutExtension(name);
        var strings = OperatingSystem.IsWindows() ? Find(stringFiles, modName + "_en.ilstrings") : null;
        return strings == null ? onDisk : strings[..modName.Length] + Path.GetExtension(onDisk);
    }

    private static string? Find(string[] names, string name) =>
        names.Contains(name) ? name : names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string[] FileNames(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).ToArray() : [];

    /// <summary>Used for text in the plugin (which Mutagen counts as English) and for string files.</summary>
    private sealed class TextEncodings : IMutagenEncodingProvider
    {
        public IMutagenEncoding GetEncoding(GameRelease release, Language language) =>
            language == Language.English ? EnglishText : MutagenEncoding.GetEncoding(release, language);
    }
}
