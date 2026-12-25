using System.Text;

using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Starfield;

namespace StarfieldVT.Core.Tests;

public class PluginReaderTests
{
    private const string German = "Der Pflanzenverk\u00e4ufer hei\u00dft \u201eJ\u00fcrgen\u201c \u2026";

    private static Encoding Windows1252 => CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    [Theory]
    [InlineData(German)]
    [InlineData("Ouch. Touch\u00e9.")]
    [InlineData("Plain text.")]
    [InlineData("")]
    public void EnglishText_ReadsUtf8AndWindows1252(string text)
    {
        Assert.Equal(text, PluginReader.EnglishText.GetString(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(text, PluginReader.EnglishText.GetString(Windows1252.GetBytes(text)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_ReadsUtf8AndWindows1252Plugins(bool stringFiles)
    {
        using var dir = new TempDir();
        WritePlugin(dir.Path, "Utf8.esm", Encoding.UTF8, stringFiles);
        WritePlugin(dir.Path, "Windows1252.esm", Windows1252, stringFiles);

        using var loadOrder = PluginReader.Open(dir.Path, ["Utf8.esm", "Windows1252.esm"]);

        Assert.Equal(["Utf8.esm", "Windows1252.esm"], loadOrder.ListedOrder.Select(listing => listing.ModKey.FileName.String));
        foreach (var listing in loadOrder.ListedOrder)
        {
            var response = listing.Mod!.Quests.Single().DialogTopics.Single().Responses.Single().Responses.Single();
            Assert.Equal(German, response.Text.String);
        }
    }

    /// <summary>Without string files, this can fail only where file names are case-sensitive (Linux).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_FindsPluginsListedInOtherCase(bool stringFiles)
    {
        using var dir = new TempDir();
        WritePlugin(dir.Path, "MyMod.esm", Encoding.UTF8, stringFiles);

        using var loadOrder = PluginReader.Open(dir.Path, ["mymod.esm"]);

        Assert.Equal("MyMod.esm", loadOrder.ListedOrder.Single().ModKey.FileName.String);
        var quest = loadOrder.ListedOrder.Single().Mod!.Quests.Single();
        Assert.Equal(German, quest.DialogTopics.Single().Responses.Single().Responses.Single().Text.String);
    }

    /// <summary>The game's own string files are lower case (starfield_en.ilstrings), its plugins are not.</summary>
    [WindowsFact]
    public void Open_FindsStringFilesInOtherCase()
    {
        using var dir = new TempDir();
        WritePlugin(dir.Path, "MyMod.esm", Encoding.UTF8, stringFiles: true);
        foreach (var file in Directory.GetFiles(Path.Combine(dir.Path, "Strings")))
            File.Move(file, Path.Combine(dir.Path, "Strings", Path.GetFileName(file).ToLowerInvariant()));

        using var loadOrder = PluginReader.Open(dir.Path, ["MyMod.esm"]);

        var quest = loadOrder.ListedOrder.Single().Mod!.Quests.Single();
        Assert.Equal(German, quest.DialogTopics.Single().Responses.Single().Responses.Single().Text.String);
    }

    /// <summary>
    /// A plugin with one dialogue line, whose text is stored in the given encoding, in the plugin itself or in
    /// its English string files.
    /// </summary>
    private static void WritePlugin(string folder, string name, Encoding encoding, bool stringFiles)
    {
        var mod = new StarfieldMod(ModKey.FromFileName(name), StarfieldRelease.Starfield) { UsingLocalization = stringFiles };
        var quest = new Quest(mod);
        mod.Quests.Add(quest);
        var topic = new DialogTopic(mod);
        var responses = new DialogResponses(mod);
        // same length as the encoded text, so the real bytes can be put in its place
        var placeholder = new string('#', encoding.GetByteCount(German));
        responses.Responses.Add(new DialogResponse { Text = placeholder });
        topic.Responses.Add(responses);
        quest.DialogTopics.Add(topic);

        mod.WriteToBinary(Path.Combine(folder, name));
        var path = stringFiles
            ? Directory.EnumerateFiles(Path.Combine(folder, "Strings")).Single(file => Path.GetFileName(file)
                .Equals(Path.GetFileNameWithoutExtension(name) + "_en.ilstrings", StringComparison.OrdinalIgnoreCase))
            : Path.Combine(folder, name);
        var bytes = File.ReadAllBytes(path);
        var at = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(placeholder));
        Assert.True(at > 0, $"the placeholder text is not in {path}");
        encoding.GetBytes(German).CopyTo(bytes, at);
        File.WriteAllBytes(path, bytes);
    }
}
