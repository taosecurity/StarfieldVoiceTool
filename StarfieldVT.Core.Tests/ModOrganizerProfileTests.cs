using System.Text;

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
    public void TryResolve_ReturnsNull_ForDataFolderWithModOrganizerIni()
    {
        using var dir = new TempDir();
        var data = Path.Combine(dir.Path, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "Starfield.esm"), "");
        File.WriteAllText(Path.Combine(data, "ModOrganizer.ini"),
            "[General]\nselected_profile=@ByteArray(Default)\n");
        File.WriteAllText(Path.Combine(data, "modlist.txt"), "+ModA\n");

        Assert.Null(ModOrganizerProfile.TryResolve(data));
        Assert.False(ModOrganizerProfile.IsModOrganizerPath(data));
    }

    [Fact]
    public void TryResolve_ResolvesProfileDirectory()
    {
        if (!OperatingSystem.IsWindows()) return;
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
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);

        var profile = ModOrganizerProfile.TryResolve(layout.InstanceRoot);

        Assert.NotNull(profile);
        Assert.Equal(layout.ProfileDir, profile!.ProfileDir);
    }

    [Fact]
    public void MaterializeMergedDataFolder_LinksPluginsAndArchivesWithoutCopy()
    {
        if (!OperatingSystem.IsWindows()) return;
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

    [Fact]
    public void TryResolve_UsesBaseDirectoryForDefaultFolders()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var instanceRoot = Path.Combine(root.Path, "MO2");
        var baseDir = Path.Combine(root.Path, "PortableBase");
        var profilesDir = Path.Combine(baseDir, "profiles");
        var profileDir = Path.Combine(profilesDir, "Default");
        var modsDir = Path.Combine(baseDir, "mods");
        var overwriteDir = Path.Combine(baseDir, "overwrite");
        var gameDir = Path.Combine(root.Path, "Game");
        var gameDataDir = Path.Combine(gameDir, "Data");

        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(Path.Combine(modsDir, "ModA"));
        Directory.CreateDirectory(overwriteDir);
        Directory.CreateDirectory(gameDataDir);
        File.WriteAllText(Path.Combine(gameDataDir, "Starfield.esm"), "base");
        File.WriteAllText(Path.Combine(modsDir, "ModA", "ModA.esm"), "moda");
        File.WriteAllLines(Path.Combine(profileDir, "modlist.txt"), ["+ModA"]);
        File.WriteAllLines(Path.Combine(profileDir, "plugins.txt"), ["*Starfield.esm", "*ModA.esm"]);

        var ini = $"""
[General]
gamePath=@ByteArray({Escape(gameDir)})
selected_profile=@ByteArray(Default)
base_directory=@ByteArray({Escape(baseDir)})
""";
        Directory.CreateDirectory(instanceRoot);
        File.WriteAllText(Path.Combine(instanceRoot, "ModOrganizer.ini"), ini);

        var profile = ModOrganizerProfile.TryResolve(instanceRoot);

        Assert.NotNull(profile);
        Assert.Equal(profileDir, profile!.ProfileDir);
        Assert.Equal(Path.Combine(profileDir, "plugins.txt"), profile.PluginsTxtPath);
        Assert.Equal(
            new[] { overwriteDir, Path.Combine(modsDir, "ModA"), gameDataDir },
            profile.OrderedDataFolders);
    }

    [Fact]
    public void Rematerialize_PicksUpNewlyEnabledMod()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path, enabledMods: ["ModA"]);

        using var target = new TempDir();
        var merged = Path.Combine(target.Path, "merged");

        var first = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(first);
        first!.MaterializeMergedDataFolder(merged);
        Assert.True(File.Exists(Path.Combine(merged, "ModA.esm")));
        Assert.False(File.Exists(Path.Combine(merged, "ModB.esp")));

        File.WriteAllLines(Path.Combine(layout.ProfileDir, "modlist.txt"), ["+ModA", "+ModB", "-DisabledMod"]);

        var reloaded = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(reloaded);
        reloaded!.MaterializeMergedDataFolder(merged);
        Assert.True(File.Exists(Path.Combine(merged, "ModA.esm")));
        Assert.True(File.Exists(Path.Combine(merged, "ModB.esp")));
    }

    [Fact]
    public void Compute_UsesPassedMo2Profile_NotSavedSettingsPath()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(profile);

        // A normal Data folder should get a normal fingerprint when no MO2 profile is passed.
        var normalHash = GameFingerprint.Compute(layout.GameDataDir, includeAllModVoices: false, mo2Profile: null);
        var mo2Hash = GameFingerprint.Compute(layout.GameDataDir, includeAllModVoices: false, mo2Profile: profile);

        Assert.NotEqual(normalHash, mo2Hash);

        // When the MO2 profile is passed, fingerprint is based on that profile, not the dataFolderPath.
        using var other = new TempDir();
        var otherData = Path.Combine(other.Path, "Data");
        Directory.CreateDirectory(otherData);
        File.WriteAllText(Path.Combine(otherData, "Starfield.esm"), "base");
        var mo2Hash2 = GameFingerprint.Compute(otherData, includeAllModVoices: false, mo2Profile: profile);
        Assert.Equal(mo2Hash, mo2Hash2);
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

    private static Mo2Layout CreateMo2Layout(string root, IReadOnlyList<string>? enabledMods = null)
    {
        enabledMods ??= ["ModA", "ModB"];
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

        var modList = new List<string>();
        foreach (var name in new[] { "ModA", "ModB", "DisabledMod" })
            modList.Add((enabledMods.Contains(name) ? "+" : "-") + name);
        File.WriteAllLines(Path.Combine(profileDir, "modlist.txt"), modList);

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

    [Fact]
    public void TryResolve_UsesBaseDirPlaceholderForConfiguredDirectories()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var instanceRoot = Path.Combine(root.Path, "MO2");
        var baseDir = Path.Combine(root.Path, "PortableBase");
        var profilesDir = Path.Combine(baseDir, "profiles");
        var profileDir = Path.Combine(profilesDir, "Default");
        var modsDir = Path.Combine(baseDir, "mods");
        var overwriteDir = Path.Combine(baseDir, "overwrite");
        var gameDir = Path.Combine(root.Path, "Game");
        var gameDataDir = Path.Combine(gameDir, "Data");

        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(Path.Combine(modsDir, "ModA"));
        Directory.CreateDirectory(overwriteDir);
        Directory.CreateDirectory(gameDataDir);
        File.WriteAllText(Path.Combine(gameDataDir, "Starfield.esm"), "base");
        File.WriteAllText(Path.Combine(modsDir, "ModA", "ModA.esm"), "moda");
        File.WriteAllLines(Path.Combine(profileDir, "modlist.txt"), ["+ModA"]);
        File.WriteAllLines(Path.Combine(profileDir, "plugins.txt"), ["*Starfield.esm", "*ModA.esm"]);

        var ini = $"""
[General]
gamePath=@ByteArray({Escape(gameDir)})
selected_profile=@ByteArray(Default)
base_directory=@ByteArray({Escape(baseDir)})

[Settings]
profiles_directory=%BASE_DIR%/profiles
mod_directory=%BASE_DIR%/mods
overwrite_directory=%BASE_DIR%/overwrite
""";
        Directory.CreateDirectory(instanceRoot);
        File.WriteAllText(Path.Combine(instanceRoot, "ModOrganizer.ini"), ini);

        var profile = ModOrganizerProfile.TryResolve(instanceRoot);

        Assert.NotNull(profile);
        Assert.Equal(profileDir, profile!.ProfileDir);
        Assert.Equal(
            new[] { overwriteDir, Path.Combine(modsDir, "ModA"), gameDataDir },
            profile.OrderedDataFolders);
    }

    [Fact]
    public void ShouldLoadUnlistedPlugins_FalseWhenMo2PluginsUsed()
    {
        // When MO2's plugins.txt is the source of truth, do not fall back to loading every plugin
        // in the Data folder just because %LOCALAPPDATA%\Starfield\Plugins.txt is missing.
        Assert.False(DialogueTreeBuilder.ShouldLoadUnlistedPlugins(mo2PluginsUsed: true));
    }

    [Fact]
    public void ResolvePath_DoesNotRematerialize_WhenCached()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path, enabledMods: ["ModA"]);
        using var appData = new TempDir();

        var first = StarfieldManager.ResolvePath(layout.ProfileDir, rematerialize: true, appDataFolder: appData.Path);
        Assert.True(File.Exists(Path.Combine(first.DataPath, "ModA.esm")));
        Assert.False(File.Exists(Path.Combine(first.DataPath, "ModB.esp")));

        // Change MO2 profile on disk but do not rematerialize (simulates Sound Effects / playback).
        File.WriteAllLines(Path.Combine(layout.ProfileDir, "modlist.txt"), ["+ModA", "+ModB", "-DisabledMod"]);

        var cached = StarfieldManager.ResolvePath(layout.ProfileDir, rematerialize: false, appDataFolder: appData.Path);
        Assert.Equal(first.DataPath, cached.DataPath);
        Assert.False(File.Exists(Path.Combine(cached.DataPath, "ModB.esp")));

        // A load rematerializes and picks up the change.
        var reloaded = StarfieldManager.ResolvePath(layout.ProfileDir, rematerialize: true, appDataFolder: appData.Path);
        Assert.True(File.Exists(Path.Combine(reloaded.DataPath, "ModB.esp")));
    }

    [Fact]
    public void MaterializeMergedDataFolder_LinksLooseStrings_AndFingerprintChanges()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        var modAStrings = Path.Combine(layout.ModsDir, "ModA", "Strings");
        Directory.CreateDirectory(modAStrings);
        File.WriteAllText(Path.Combine(modAStrings, "ModA_en.STRINGS"), "strings");

        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(profile);

        using var target = new TempDir();
        var merged = Path.Combine(target.Path, "merged");
        profile!.MaterializeMergedDataFolder(merged);

        var mergedString = Path.Combine(merged, "Strings", "ModA_en.STRINGS");
        Assert.True(File.Exists(mergedString));
        AssertLinkedToSource(Path.Combine(modAStrings, "ModA_en.STRINGS"), mergedString);

        var hash1 = GameFingerprint.Compute(merged, includeAllModVoices: false, mo2Profile: profile);
        File.WriteAllText(Path.Combine(modAStrings, "ModA_en.STRINGS"), "strings-changed");
        var hash2 = GameFingerprint.Compute(merged, includeAllModVoices: false, mo2Profile: profile);

        Assert.NotEqual(hash1, hash2);
    }

    [Fact]
    public void Compute_Mo2LooseVoiceFileChangesFingerprint_WhenIncludeModVoices()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        var voiceDir = Path.Combine(layout.ModsDir, "ModA", "Sound", "Voice", "moda.esp", "npc");
        Directory.CreateDirectory(voiceDir);
        File.WriteAllText(Path.Combine(voiceDir, "line1.fuz"), "a");

        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(profile);

        var off = GameFingerprint.Compute(layout.GameDataDir, includeAllModVoices: false, mo2Profile: profile);
        var on1 = GameFingerprint.Compute(layout.GameDataDir, includeAllModVoices: true, mo2Profile: profile);

        File.WriteAllText(Path.Combine(voiceDir, "line1.fuz"), "b");
        var on2 = GameFingerprint.Compute(layout.GameDataDir, includeAllModVoices: true, mo2Profile: profile);

        Assert.NotEqual(off, on1);
        Assert.NotEqual(on1, on2);
    }

    [Fact]
    public void ResolvePath_UsesDistinctMergedFoldersPerProfile()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path, enabledMods: ["ModA"]);
        var secondProfile = Path.Combine(layout.InstanceRoot, "profiles", "Second");
        Directory.CreateDirectory(secondProfile);
        File.WriteAllLines(Path.Combine(secondProfile, "modlist.txt"), ["+ModB"]);
        File.WriteAllLines(Path.Combine(secondProfile, "plugins.txt"), ["*Starfield.esm", "*ModB.esp"]);

        using var appData = new TempDir();
        var first = StarfieldManager.ResolvePath(layout.ProfileDir, rematerialize: true, appDataFolder: appData.Path);
        var second = StarfieldManager.ResolvePath(secondProfile, rematerialize: true, appDataFolder: appData.Path);

        Assert.NotEqual(first.DataPath, second.DataPath);
        Assert.Equal(appData.Path, Path.GetDirectoryName(first.DataPath));
        Assert.Equal(appData.Path, Path.GetDirectoryName(second.DataPath));
        Assert.StartsWith("mo2_merged_data_", Path.GetFileName(first.DataPath));
        Assert.StartsWith("mo2_merged_data_", Path.GetFileName(second.DataPath));
        Assert.NotEqual("mo2_merged_data", Path.GetFileName(first.DataPath));
        Assert.True(File.Exists(Path.Combine(first.DataPath, "ModA.esm")));
        Assert.False(File.Exists(Path.Combine(first.DataPath, "ModB.esp")));
        Assert.True(File.Exists(Path.Combine(second.DataPath, "ModB.esp")));
        Assert.False(File.Exists(Path.Combine(second.DataPath, "ModA.esm")));
    }

    [Fact]
    public void MaterializeMergedDataFolder_LinksLooseSoundbanksInPriorityOrder_AndFingerprintChanges()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);

        var modASoundbanks = Path.Combine(layout.ModsDir, "ModA", "Sound", "Soundbanks");
        var modBSoundbanks = Path.Combine(layout.ModsDir, "ModB", "Sound", "Soundbanks");
        var gameSoundbanks = Path.Combine(layout.GameDataDir, "Sound", "Soundbanks");
        Directory.CreateDirectory(modASoundbanks);
        Directory.CreateDirectory(modBSoundbanks);
        Directory.CreateDirectory(gameSoundbanks);
        File.WriteAllText(Path.Combine(modASoundbanks, "moda.bnk"), "moda");
        File.WriteAllText(Path.Combine(modASoundbanks, "shared.bnk"), "moda-shared");
        File.WriteAllText(Path.Combine(modBSoundbanks, "modb.wem"), "modb");
        File.WriteAllText(Path.Combine(modBSoundbanks, "shared.bnk"), "modb-shared");
        File.WriteAllText(Path.Combine(gameSoundbanks, "base.bnk"), "base");

        var profile = ModOrganizerProfile.TryResolve(layout.ProfileDir);
        Assert.NotNull(profile);

        using var target = new TempDir();
        var merged = Path.Combine(target.Path, "merged");
        profile!.MaterializeMergedDataFolder(merged);

        var mergedSoundbanks = Path.Combine(merged, "Sound", "Soundbanks");
        Assert.True(File.Exists(Path.Combine(mergedSoundbanks, "moda.bnk")));
        Assert.True(File.Exists(Path.Combine(mergedSoundbanks, "modb.wem")));
        Assert.True(File.Exists(Path.Combine(mergedSoundbanks, "base.bnk")));
        AssertLinkedToSource(Path.Combine(modASoundbanks, "moda.bnk"), Path.Combine(mergedSoundbanks, "moda.bnk"));
        AssertLinkedToSource(Path.Combine(modBSoundbanks, "modb.wem"), Path.Combine(mergedSoundbanks, "modb.wem"));
        AssertLinkedToSource(Path.Combine(gameSoundbanks, "base.bnk"), Path.Combine(mergedSoundbanks, "base.bnk"));
        // ModA is earlier in modlist order than ModB, so its shared.bnk wins.
        AssertLinkedToSource(Path.Combine(modASoundbanks, "shared.bnk"), Path.Combine(mergedSoundbanks, "shared.bnk"));

        var hash1 = GameFingerprint.Compute(merged, includeAllModVoices: false, mo2Profile: profile);
        File.WriteAllText(Path.Combine(modASoundbanks, "moda.bnk"), "moda-changed");
        var hash2 = GameFingerprint.Compute(merged, includeAllModVoices: false, mo2Profile: profile);
        Assert.NotEqual(hash1, hash2);
    }

    [Fact]
    public void TryResolve_DecodesByteArrayUtf8Escapes()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var instanceRoot = Path.Combine(root.Path, "MO2");
        var profilesDir = Path.Combine(instanceRoot, "profiles");
        var profileName = "Français";
        var profileDir = Path.Combine(profilesDir, profileName);
        var modsDir = Path.Combine(instanceRoot, "mods");
        var overwriteDir = Path.Combine(instanceRoot, "overwrite");
        var gameDir = Path.Combine(root.Path, "Jeu Français");
        var gameDataDir = Path.Combine(gameDir, "Data");

        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(modsDir);
        Directory.CreateDirectory(overwriteDir);
        Directory.CreateDirectory(gameDataDir);
        File.WriteAllText(Path.Combine(gameDataDir, "Starfield.esm"), "base");
        File.WriteAllLines(Path.Combine(profileDir, "modlist.txt"), []);
        File.WriteAllLines(Path.Combine(profileDir, "plugins.txt"), ["*Starfield.esm"]);

        var ini = $"""
[General]
gamePath={ByteArray(gameDir)}
selected_profile={ByteArray(profileName)}
""";
        File.WriteAllText(Path.Combine(instanceRoot, "ModOrganizer.ini"), ini);

        var profile = ModOrganizerProfile.TryResolve(instanceRoot);

        Assert.NotNull(profile);
        Assert.Equal(profileDir, profile!.ProfileDir);
        Assert.Equal(gameDataDir, profile.BaseGameDataPath);
    }

    [Fact]
    public void TryResolve_ThrowsWhenSelectedProfileMissing()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        var iniPath = Path.Combine(layout.InstanceRoot, "ModOrganizer.ini");
        var ini = File.ReadAllText(iniPath)
            .Replace("selected_profile=@ByteArray(Default)", "");
        File.WriteAllText(iniPath, ini);

        var ex = Assert.Throws<InvalidOperationException>(() => ModOrganizerProfile.TryResolve(layout.InstanceRoot));
        Assert.Contains("selected_profile", ex.Message);
    }

    [Fact]
    public void TryResolve_ThrowsWhenProfileInstanceLacksModOrganizerIni()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        File.Delete(Path.Combine(layout.InstanceRoot, "ModOrganizer.ini"));

        var ex = Assert.Throws<InvalidOperationException>(() => ModOrganizerProfile.TryResolve(layout.ProfileDir));
        Assert.Contains("ModOrganizer.ini", ex.Message);
    }

    [Fact]
    public void ResolvePath_DeletesMergedFolders_WhenSwitchingToPlainDataFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TempDir();
        var layout = CreateMo2Layout(root.Path);
        using var appData = new TempDir();
        var stale = Path.Combine(appData.Path, "mo2_merged_data_old");
        Directory.CreateDirectory(stale);

        var mo2 = StarfieldManager.ResolvePath(layout.ProfileDir, rematerialize: true, appDataFolder: appData.Path);
        Assert.True(Directory.Exists(mo2.DataPath));
        Assert.True(Directory.Exists(stale));

        var plainData = Path.Combine(root.Path, "PlainData");
        Directory.CreateDirectory(plainData);
        File.WriteAllText(Path.Combine(plainData, "Starfield.esm"), "base");

        var plain = StarfieldManager.ResolvePath(plainData, rematerialize: true, appDataFolder: appData.Path);

        Assert.Equal(plainData, plain.DataPath);
        Assert.Null(plain.Mo2Profile);
        Assert.False(Directory.Exists(mo2.DataPath));
        Assert.False(Directory.Exists(stale));
        Assert.Empty(Directory.GetDirectories(appData.Path, "mo2_merged_data*"));
    }

    private static string ByteArray(string value)
    {
        var sb = new StringBuilder("@ByteArray(");
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            if (b == (byte)'\\') sb.Append("\\\\");
            else if (b >= 0x20 && b < 0x7f) sb.Append((char)b);
            else sb.Append($"\\x{b:x2}");
        }
        sb.Append(')');
        return sb.ToString();
    }

    private sealed record Mo2Layout(
        string InstanceRoot,
        string ProfileDir,
        string ModsDir,
        string OverwriteDir,
        string GameDataDir);
}