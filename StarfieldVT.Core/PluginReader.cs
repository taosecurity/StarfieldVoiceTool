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

/// <summary>Opens plugins for reading, with the right decoding for text stored in the plugin itself.</summary>
public static class PluginReader
{
    /// <summary>
    /// Plugins without string files hold their text as UTF-8 (many translations) or Windows-1252, and nothing in
    /// the plugin says which. Text that is valid UTF-8 is read as UTF-8, and anything else as Windows-1252.
    /// Mutagen's own MutagenEncoding._utf8_1252 can't be used: its UTF-8 half replaces bad bytes instead of
    /// failing, so it never falls back and turns Windows-1252 letters into U+FFFD.
    /// </summary>
    public static readonly IMutagenEncoding EmbeddedText = new MutagenEncodingFallbackWrapper(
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
        var listings = pluginNames.Select(name => new LoadOrderListing(ModKey.FromFileName(name), enabled: true));
        return new LoadOrderImporter<IStarfieldModGetter>(
                fileSystem,
                dataFolder,
                new LoadOrderListingsInjection(listings),
                new ModImporter<IStarfieldModGetter>(fileSystem, release),
                new MasterFlagsLookupProvider(release, fileSystem, dataFolder))
            .Import(new BinaryReadParameters
            {
                StringsParam = new StringsReadParameters { NonLocalizedEncodingOverride = EmbeddedText }
            });
    }
}
