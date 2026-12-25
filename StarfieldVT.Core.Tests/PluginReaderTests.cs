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
    public void EmbeddedText_ReadsUtf8AndWindows1252(string text)
    {
        Assert.Equal(text, PluginReader.EmbeddedText.GetString(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(text, PluginReader.EmbeddedText.GetString(Windows1252.GetBytes(text)));
    }

    [Fact]
    public void Open_ReadsUtf8AndWindows1252Plugins()
    {
        using var dir = new TempDir();
        WritePlugin(dir.Path, "Utf8.esm", Encoding.UTF8);
        WritePlugin(dir.Path, "Windows1252.esm", Windows1252);

        using var loadOrder = PluginReader.Open(dir.Path, ["Utf8.esm", "Windows1252.esm"]);

        Assert.Equal(["Utf8.esm", "Windows1252.esm"], loadOrder.ListedOrder.Select(listing => listing.ModKey.FileName.String));
        foreach (var listing in loadOrder.ListedOrder)
        {
            var response = listing.Mod!.Quests.Single().DialogTopics.Single().Responses.Single().Responses.Single();
            Assert.Equal(German, response.Text.String);
        }
    }

    /// <summary>A plugin with one dialogue line, whose text is stored in the plugin in the given encoding.</summary>
    private static void WritePlugin(string folder, string name, Encoding encoding)
    {
        var mod = new StarfieldMod(ModKey.FromFileName(name), StarfieldRelease.Starfield);
        var quest = new Quest(mod);
        mod.Quests.Add(quest);
        var topic = new DialogTopic(mod);
        var responses = new DialogResponses(mod);
        // same length as the encoded text, so the real bytes can be put in its place
        var placeholder = new string('#', encoding.GetByteCount(German));
        responses.Responses.Add(new DialogResponse { Text = placeholder });
        topic.Responses.Add(responses);
        quest.DialogTopics.Add(topic);

        var path = Path.Combine(folder, name);
        mod.WriteToBinary(path);
        var bytes = File.ReadAllBytes(path);
        var at = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(placeholder));
        Assert.True(at > 0, "the placeholder text is not in the plugin");
        encoding.GetBytes(German).CopyTo(bytes, at);
        File.WriteAllBytes(path, bytes);
    }
}
