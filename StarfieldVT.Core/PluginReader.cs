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
        var listings = pluginNames.Select(name =>
            new LoadOrderListing(ModKey.FromFileName(NameOnDisk(dataFolderPath, name)), enabled: true));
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
    /// Linux file names are case-sensitive, and Plugins.txt or a master list can spell a name differently from
    /// the file. Mutagen looks for the exact name and can't open any plugin when one isn't found.
    /// </summary>
    private static string NameOnDisk(string dataFolderPath, string name) =>
        File.Exists(Path.Combine(dataFolderPath, name))
            ? name
            : Directory.EnumerateFiles(dataFolderPath).Select(file => Path.GetFileName(file))
                .FirstOrDefault(file => file.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;

    /// <summary>Used for text in the plugin (which Mutagen counts as English) and for string files.</summary>
    private sealed class TextEncodings : IMutagenEncodingProvider
    {
        public IMutagenEncoding GetEncoding(GameRelease release, Language language) =>
            language == Language.English ? EnglishText : MutagenEncoding.GetEncoding(release, language);
    }
}
