using StarfieldVT.Core;

namespace StarfieldVT.Core.Tests;

public class ModOrganizerProfileTests
{
    [Fact]
    public void TryResolve_ReturnsNull_ForStandardDataFolder()
    {
        using var dir = new TempDir();
        var data = Path.Combine(dir.Path, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "Starfield.esm"), "");

        Assert.Null(ModOrganizerProfile.TryResolve(data));
        Assert.False(ModOrganizerProfile.IsModOrganizerPath(data));
    }

    [Fact]
    public void TryResolve_ResolvesProfileDirectory()
    {
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);

        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);

        Assert.NotNull(profile);
        Assert.True(ModOrganizerProfile.IsModOrganizerPath(layout.ProfileDir));
        Assert.Equal(layout.ProfileDir, profile!.ProfileDir);
        Assert.Equal(layout.GameDataDir, profile.BaseGameDataPath);
        Assert.Equal(Path.Combine(layout.ProfileDir, "plugins.txt"), profile.PluginsTxtPath);
        Assert.Equal(Path.Combine(layout.ProfileDir, "modlist.txt"), profile.ModListTxtPath);

        // overwrite comes first, then enabled mods in modlist order, then base game data
        Assert.Equal(
            new[]
            {
                layout.OverwriteDir,
                Path.Combine(layout.ModsDir, "ModA"),
                Path.Combine(layout.ModsDir, "ModB"),
                layout.GameDataDir
            },
            profile.OrderedDataFolders);
    }

    [Fact]
    public void TryResolve_ResolvesInstanceRootAndSelectsProfile()
    {
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);

        var profile = ModOrganizerProfile.TryResolve(layout.InstanceRoot);

        Assert.NotNull(profile);
        Assert.Equal(layout.ProfileDir, profile!.ProfileDir);
    }

    [Fact]
    public void MaterializeMergedDataFolder_LinksPluginsAndArchivesWithoutCopy()
    {
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(profile);

        using var target = new TempDir();
        var merged = Path.Combine(target.Path, "merged");
        profile!.MaterializeMergedDataFolder(merged);

        var modAEsm = Path.Combine(merged, "ModA.esm");
        var modAMain = Path.Combine(merged, "ModA - Main.ba2");
        var starfield = Path.Combine(merged, "Starfield.esm");

        Assert.True(File.Exists(modAEsm));
        Assert.True(File.Exists(modAMain));
        Assert.True(File.Exists(starfield));

        // the merged file must point at the original source (symlink) or share content via hardlink;
        // it must not be an independent copy.
        AssertLinkedToSource(Path.Combine(layout.ModsDir, "ModA", "ModA.esm"), modAEsm);
        AssertLinkedToSource(Path.Combine(layout.ModsDir, "ModA", "ModA - Main.ba2"), modAMain);
        AssertLinkedToSource(Path.Combine(layout.GameDataDir, "Starfield.esm"), starfield);

        // disabled mod must not be present
        Assert.False(File.Exists(Path.Combine(merged, "Disabled.esm")));
    }

    private static void AssertLinkedToSource(string source, string merged)
    {
        var mergedInfo = new FileInfo(merged);
        if (mergedInfo.LinkTarget != null)
        {
            var target = mergedInfo.LinkTarget;
            if (!Path.IsPathRooted(target))
                target = Path.GetFullPath(target, Path.GetDirectoryName(merged)!);
            Assert.True(string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase),
                $"Expected link target '{target}' to resolve to '{source}'.");
            return;
        }

        // Hardlink: prove it is not an independent copy by changing the source and seeing the merged view.
        var original = File.ReadAllBytes(source);
        var marker = original.Concat(new byte[] { 42 }).ToArray();
        File.WriteAllBytes(source, marker);
        Assert.Equal(marker, File.ReadAllBytes(merged));
        File.WriteAllBytes(source, original);
    }

    private static Mo2Layout CreateMo2Layout(string root)
    {
        var instanceRoot = Path.Combine(root, "MO2");
        var profilesDir = Path.Combine(instanceRoot, "profiles");
        var profileDir = Path.Combine(profilesDir, "Default");
        var modsDir = Path.Combine(instanceRoot, "mods");
        var overwriteDir = Path.Combine(instanceRoot, "overwrite");
        var gameDir = Path.Combine(root, "Game");
        var gameDataDir = Path.Combine(gameDir, "Data");

        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(modsDir);
        Directory.CreateDirectory(overwriteDir);
        Directory.CreateDirectory(gameDataDir);

        // base game
        File.WriteAllText(Path.Combine(gameDataDir, "Starfield.esm"), "base");
        File.WriteAllText(Path.Combine(gameDataDir, "Starfield - Voices01.ba2"), "voices");

        // enabled mod A
        var modA = Path.Combine(modsDir, "ModA");
        Directory.CreateDirectory(modA);
        File.WriteAllText(Path.Combine(modA, "ModA.esm"), "moda");
        File.WriteAllText(Path.Combine(modA, "ModA - Main.ba2"), "moda-main");

        // enabled mod B
        var modB = Path.Combine(modsDir, "ModB");
        Directory.CreateDirectory(modB);
        File.WriteAllText(Path.Combine(modB, "ModB.esp"), "modb");

        // disabled mod
        var disabled = Path.Combine(modsDir, "DisabledMod");
        Directory.CreateDirectory(disabled);
        File.WriteAllText(Path.Combine(disabled, "Disabled.esm"), "disabled");

        File.WriteAllLines(Path.Combine(profileDir, "modlist.txt"),
        [
            "+ModA",
            "+ModB",
            "-DisabledMod",
        ]);

        File.WriteAllLines(Path.Combine(profileDir, "plugins.txt"),
        [
            "*Starfield.esm",
            "*ModA.esm",
            "*ModB.esp",
        ]);

        var ini = $"""
[General]
gamePath=@ByteArray({Escape(gameDir)})
selected_profile=@ByteArray(Default)

[customExecutables]
size=0

[Settings]
profiles_directory=@ByteArray({Escape(profilesDir)})
mod_directory=@ByteArray({Escape(modsDir)})
overwrite_directory=@ByteArray({Escape(overwriteDir)})
""";
        File.WriteAllText(Path.Combine(instanceRoot, "ModOrganizer.ini"), ini);

        return new Mo2Layout(instanceRoot, profileDir, modsDir, overwriteDir, gameDataDir);
    }

    private static string Escape(string path) => path.Replace("\\", "\\\\");

    private sealed record Mo2Layout(
        string InstanceRoot,
        string ProfileDir,
        string ModsDir,
        string OverwriteDir,
        string GameDataDir);
}
