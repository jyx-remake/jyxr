using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core.Serialization;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed class ModSystemTests
{
    private static readonly Lazy<string> PrimaryModDirectory = new(CreateTestPrimaryModDirectory);

    private static string SampleContentDirectoryPath =>
        Path.Combine(AppContext.BaseDirectory, "SampleData", "sample-content");

    private static string PrimaryModDirectoryPath => PrimaryModDirectory.Value;

    private static string PrimaryModDataPath => Path.Combine(PrimaryModDirectoryPath, "data");

    [Fact]
    public void ModRegistry_DiscoversBaseModFromProjectDataRoot()
    {
        var root = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(root.ModsDirectoryPath, "test-base");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"test-base","name":"Test Base","version":"1","type":"game","dependencies":[],"saveImpact":"structural"}""");
        var mods = new ModRegistry(root).DiscoverMods();

        var mod = Assert.Single(mods);
        Assert.Equal("test-base", mod.ModId);
        Assert.Equal(Path.Combine(modDirectory, "data"), mod.DataDirectoryPath);
    }

    [Fact]
    public void ModRegistry_RejectsInvalidManifest()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "bad mod");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(Path.Combine(modDirectory, "mod.json"), """{"id":"bad mod","name":"Bad","version":"1","type":"game","dependencies":[],"saveImpact":"structural"}""");

        Assert.Throws<InvalidOperationException>(() => ModRegistry.LoadMod(tempRoot, modDirectory));
    }

    [Fact]
    public void ModRegistry_RejectsMissingSaveImpact()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "missing-save-impact");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"missing-save-impact","name":"Missing Save Impact","version":"1","type":"game","dependencies":[]}""");

        var exception = Assert.Throws<InvalidOperationException>(
            () => ModRegistry.LoadMod(tempRoot, modDirectory));

        Assert.Contains("Required mod manifest field 'saveImpact' is missing", exception.Message);
    }

    [Fact]
    public void ModRegistry_RejectsLooseAssetManifestField()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "loose-assets");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"loose-assets","name":"Loose Assets","version":"1","type":"game","dependencies":[],"saveImpact":"structural","assetsPath":"assets"}""");

        Assert.Throws<InvalidOperationException>(() => ModRegistry.LoadMod(tempRoot, modDirectory));
    }

    [Fact]
    public void ModRegistry_ResolvesPackPathsInManifestOrder()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "packed");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        Directory.CreateDirectory(Path.Combine(modDirectory, "packs"));
        File.WriteAllText(Path.Combine(modDirectory, "packs", "base.pck"), "");
        File.WriteAllText(Path.Combine(modDirectory, "packs", "ui.pck"), "");
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"packed","name":"Packed","version":"1","type":"game","dependencies":[],"saveImpact":"structural","packs":["packs/base.pck","packs/ui.pck"]}""");

        var context = ModRegistry.LoadMod(tempRoot, modDirectory);

        Assert.Equal(
            [
                Path.Combine(modDirectory, "packs", "base.pck"),
                Path.Combine(modDirectory, "packs", "ui.pck"),
            ],
            context.PackFilePaths);
    }

    [Fact]
    public void ModRegistry_RejectsMissingPack()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "missing-pack");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"missing-pack","name":"Missing Pack","version":"1","type":"game","dependencies":[],"saveImpact":"structural","packs":["packs/missing.pck"]}""");

        Assert.Throws<FileNotFoundException>(() => ModRegistry.LoadMod(tempRoot, modDirectory));
    }

    [Fact]
    public void ModRegistry_RejectsUnsupportedPackExtension()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "bad-pack");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        Directory.CreateDirectory(Path.Combine(modDirectory, "packs"));
        File.WriteAllText(Path.Combine(modDirectory, "packs", "bad.txt"), "");
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"bad-pack","name":"Bad Pack","version":"1","type":"game","dependencies":[],"saveImpact":"structural","packs":["packs/bad.txt"]}""");

        Assert.Throws<InvalidOperationException>(() => ModRegistry.LoadMod(tempRoot, modDirectory));
    }

    [Fact]
    public void ModStoragePaths_IsolateUserDataByModId()
    {
        var alpha = new ModStoragePaths("C:\\project-data", "alpha");
        var beta = new ModStoragePaths("C:\\project-data", "beta");

        Assert.NotEqual(alpha.GetSaveSlotPath(1), beta.GetSaveSlotPath(1));
        Assert.NotEqual(alpha.ProfilePath, beta.ProfilePath);
        Assert.NotEqual(alpha.SettingsPath, beta.SettingsPath);
        Assert.EndsWith(Path.Combine("userdata", "alpha", "saves", "save-slot-1.json"), alpha.GetSaveSlotPath(1));
        Assert.EndsWith(Path.Combine("userdata", "alpha", "saves", "quicksave.json"), alpha.QuickSavePath);
    }

    [Fact]
    public void ModRegistry_AllowsAddonWithoutDataDirectory()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "resource-addon");
        Directory.CreateDirectory(modDirectory);
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"resource-addon","name":"Resource Addon","version":"1","type":"addon","dependencies":["jyxr-base"],"saveImpact":"gameplay"}""");

        var context = ModRegistry.LoadMod(tempRoot, modDirectory);

        Assert.Equal(ModType.Addon, context.Manifest.Type);
        Assert.Equal(SaveImpact.Gameplay, context.Manifest.SaveImpact);
        Assert.False(Directory.Exists(context.DataDirectoryPath));
    }

    [Fact]
    public void ModRegistry_LoadsAddonWithNoSaveImpact()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "ui-addon");
        Directory.CreateDirectory(modDirectory);
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"ui-addon","name":"UI Addon","version":"1","type":"addon","dependencies":["jyxr-base"],"saveImpact":"none"}""");

        var context = ModRegistry.LoadMod(tempRoot, modDirectory);

        Assert.Equal(SaveImpact.None, context.Manifest.SaveImpact);
    }

    [Fact]
    public void ModRegistry_RejectsGameWithoutStructuralSaveImpact()
    {
        var tempRoot = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(tempRoot.Path, "mods", "unsafe-game");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            """{"id":"unsafe-game","name":"Unsafe Game","version":"1","type":"game","dependencies":[],"saveImpact":"gameplay"}""");

        var exception = Assert.Throws<InvalidOperationException>(
            () => ModRegistry.LoadMod(tempRoot, modDirectory));

        Assert.Contains("must declare structural save impact", exception.Message);
    }

    [Fact]
    public void ModLoadoutResolver_AddsTransitiveDependenciesBeforeDependents()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var dependency = CreateContext(root, "dependency", ModType.Addon, ["base"]);
        var addon = CreateContext(root, "addon", ModType.Addon, ["dependency"]);

        var loadout = new ModLoadoutResolver([addon, primary, dependency]).Resolve("base", ["addon"]);

        Assert.Equal(["base", "dependency", "addon"], loadout.ModsInLoadOrder.Select(static mod => mod.ModId));
    }

    [Fact]
    public void ModLoadoutResolver_RejectsAddonForDifferentGame()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var otherGame = CreateContext(root, "other", ModType.Game);
        var addon = CreateContext(root, "addon", ModType.Addon, ["other"]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ModLoadoutResolver([primary, otherGame, addon]).Resolve("base", ["addon"]));

        Assert.Contains("requires game mod 'other'", exception.Message);
    }

    [Fact]
    public void ModLoadoutResolver_RejectsCircularDependencies()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var alpha = CreateContext(root, "alpha", ModType.Addon, ["beta"]);
        var beta = CreateContext(root, "beta", ModType.Addon, ["alpha"]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ModLoadoutResolver([primary, alpha, beta]).Resolve("base", ["alpha"]));

        Assert.Contains("Circular mod dependency", exception.Message);
    }

    [Fact]
    public void ModLoadoutResolver_OnlyMovesAddonWhenDependencyOrderRemainsValid()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var dependency = CreateContext(root, "dependency", ModType.Addon, ["base"]);
        var addon = CreateContext(root, "addon", ModType.Addon, ["dependency"]);
        var resolver = new ModLoadoutResolver([primary, dependency, addon]);
        var loadout = resolver.Resolve("base", ["addon"]);

        Assert.False(resolver.CanMove(loadout.AddonMods, 1, 0));
        Assert.False(resolver.CanMove(loadout.AddonMods, 0, 1));
    }

    [Fact]
    public void ModLoadoutComparison_AssessesVersionAndOrderRisk()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var addon = CreateContext(root, "addon", ModType.Addon, ["base"]);
        var loadout = new ModLoadout(primary, [addon]);

        var matching = loadout.Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("addon", "1", SaveImpact.Gameplay),
        ]);
        var versionChanged = loadout.Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("addon", "2", SaveImpact.Gameplay),
        ]);
        var reordered = loadout.Compare(
        [
            new ModVersionReference("addon", "1", SaveImpact.Gameplay),
            new ModVersionReference("base", "1", SaveImpact.Structural),
        ]);

        Assert.False(matching.HasWarning);
        Assert.Equal(SaveImpact.Gameplay, versionChanged.WarningImpact);
        Assert.Equal(SaveImpact.Structural, reordered.WarningImpact);
    }

    [Fact]
    public void ModLoadoutComparison_ReportsAddedAndRemovedMods()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var addon = CreateContext(root, "addon", ModType.Addon, ["base"]);

        var added = new ModLoadout(primary, [addon]).Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
        ]);
        var removed = new ModLoadout(primary, []).Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("addon", "1", SaveImpact.Gameplay),
        ]);

        Assert.Equal(ModLoadoutDifferenceKind.Added, Assert.Single(added.Differences).Kind);
        Assert.Equal(ModLoadoutDifferenceKind.Removed, Assert.Single(removed.Differences).Kind);
    }

    [Fact]
    public void ModLoadoutComparison_TreatsMissingModsAsEmpty()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var ui = CreateContext(root, "ui", ModType.Addon, ["base"], SaveImpact.None);
        var gameplay = CreateContext(root, "gameplay", ModType.Addon, ["base"], SaveImpact.Gameplay);

        var baseOnly = new ModLoadout(primary, []).Compare(null);
        var withUi = new ModLoadout(primary, [ui]).Compare(null);
        var withGameplay = new ModLoadout(primary, [gameplay]).Compare(null);

        Assert.Equal(SaveImpact.Structural, baseOnly.WarningImpact);
        Assert.Equal(SaveImpact.Structural, withUi.WarningImpact);
        Assert.Equal(SaveImpact.Structural, withGameplay.WarningImpact);
        Assert.All(baseOnly.Differences, static difference => Assert.Equal(ModLoadoutDifferenceKind.Added, difference.Kind));
    }

    [Fact]
    public void ModLoadoutComparison_IgnoresNonSaveAddonIdentityOrderAndVersion()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var content = CreateContext(root, "content", ModType.Addon, ["base"]);
        var ui = CreateContext(root, "ui", ModType.Addon, ["base"], SaveImpact.None);
        var loadout = new ModLoadout(primary, [ui, content]);

        var comparison = loadout.Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("content", "1", SaveImpact.Gameplay),
            new ModVersionReference("different-ui", "99", SaveImpact.None),
        ]);

        Assert.False(comparison.HasWarning);
    }

    [Fact]
    public void ModLoadoutComparison_DoesNotLetUnchangedBaseRaiseAddonReorderRisk()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var alpha = CreateContext(root, "alpha", ModType.Addon, ["base"]);
        var beta = CreateContext(root, "beta", ModType.Addon, ["base"]);

        var comparison = new ModLoadout(primary, [alpha, beta]).Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("beta", "1", SaveImpact.Gameplay),
            new ModVersionReference("alpha", "1", SaveImpact.Gameplay),
        ]);

        Assert.Equal(SaveImpact.Gameplay, comparison.WarningImpact);
        Assert.DoesNotContain(comparison.Differences, static difference => difference.Id == "base");
    }

    [Fact]
    public void ModLoadoutComparison_UsesHigherSavedImpactWhenVersionChanges()
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "base", ModType.Game);
        var addon = CreateContext(root, "addon", ModType.Addon, ["base"], SaveImpact.Gameplay);

        var comparison = new ModLoadout(primary, [addon]).Compare(
        [
            new ModVersionReference("base", "1", SaveImpact.Structural),
            new ModVersionReference("addon", "0", SaveImpact.Structural),
        ]);

        Assert.Equal(SaveImpact.Structural, comparison.WarningImpact);
        Assert.Equal(
            SaveImpact.Structural,
            Assert.Single(comparison.Differences, static difference => difference.Id == "addon").Impact);
    }

    [Fact]
    public void ModVersionReference_RoundTripsSaveImpact()
    {
        var json = JsonSerializer.Serialize(
            new ModVersionReference("addon", "1", SaveImpact.Structural),
            GameJson.Default);

        var reference = JsonSerializer.Deserialize<ModVersionReference>(json, GameJson.Default);

        Assert.NotNull(reference);
        Assert.Equal(SaveImpact.Structural, reference.SaveImpact);
    }

    [Fact]
    public void LauncherSettingsStore_RoundTripsOrderedLoadout()
    {
        var root = CreateTempProjectDataRoot();
        var store = new LauncherSettingsStore(root.LauncherSettingsPath);
        var expected = new LauncherSettingsRecord(
            LauncherSettingsRecord.CurrentVersion,
            "base",
            ["dependency", "addon"]);

        store.Save(expected);
        var actual = store.LoadOrEmpty();

        Assert.Equal(expected.PrimaryModId, actual.PrimaryModId);
        Assert.Equal(expected.EnabledAddonIds, actual.EnabledAddonIds);
    }

    [Fact]
    public void JsonContentLoader_LoadsBaseModDataDirectory()
    {
        var repository = new JsonContentLoader().LoadFromDirectory(SampleContentDirectoryPath);

        Assert.NotNull(repository.GetCharacter("ally_warrior"));
        Assert.NotNull(repository.GetMap("sample_map"));
    }

    [Fact]
    public void JsonContentLoader_LoadsMapObjectsAndArraysFromNestedDirectories()
    {
        var primaryDirectory = CreateTestPrimaryModDirectory();
        var nestedDirectory = Path.Combine(primaryDirectory, "data", "maps", "regions", "north");
        Directory.CreateDirectory(nestedDirectory);
        File.WriteAllText(
            Path.Combine(nestedDirectory, "single.json"),
            """{"id":"nested_single_map","name":"Nested Single Map","locations":[]}""");
        File.WriteAllText(
            Path.Combine(primaryDirectory, "data", "maps", "batch.json"),
            """[{"id":"nested_array_map","name":"Nested Array Map","locations":[]}]""");

        var repository = new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", primaryDirectory, Required: true),
        ]);

        Assert.NotNull(repository.GetMap("nested_single_map"));
        Assert.NotNull(repository.GetMap("nested_array_map"));
    }

    [Fact]
    public void JsonContentLoader_AllowsEmptyPrimaryMapDirectory()
    {
        var primaryDirectory = CreateTestPrimaryModDirectory();
        var mapDirectory = Path.Combine(primaryDirectory, "data", "maps");
        foreach (var filePath in Directory.EnumerateFiles(mapDirectory, "*.json", SearchOption.AllDirectories))
        {
            File.Delete(filePath);
        }

        var repository = new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", primaryDirectory, Required: true),
        ]);

        Assert.False(repository.TryGetMap("sample_map", out _));
    }

    [Fact]
    public void JsonContentLoader_RejectsLegacyPrimaryMapFileWithoutMapDirectory()
    {
        var primaryDirectory = CreateTestPrimaryModDirectory();
        var dataDirectory = Path.Combine(primaryDirectory, "data");
        var mapDirectory = Path.Combine(dataDirectory, "maps");
        foreach (var filePath in Directory.EnumerateFiles(mapDirectory, "*.json", SearchOption.AllDirectories))
        {
            File.Delete(filePath);
        }

        Directory.Delete(mapDirectory, recursive: true);
        File.WriteAllText(Path.Combine(dataDirectory, "maps.json"), "[]");

        var exception = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", primaryDirectory, Required: true),
        ]));

        Assert.Contains("maps", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_LoadsMapFromSparseAddonDirectory()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        var mapDirectory = Path.Combine(addonDirectory, "data", "maps", "nested");
        Directory.CreateDirectory(mapDirectory);
        File.WriteAllText(
            Path.Combine(mapDirectory, "addon.json"),
            """{"id":"addon_map","name":"Addon Map","locations":[]}""");

        var repository = LoadWithAddon(addonDirectory).Repository;

        Assert.NotNull(repository.GetMap("addon_map"));
    }

    [Fact]
    public void JsonContentLoader_ReportsBothFilesForDuplicateMapId()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        var mapDirectory = Path.Combine(addonDirectory, "data", "maps", "nested");
        Directory.CreateDirectory(mapDirectory);
        var duplicatePath = Path.Combine(mapDirectory, "duplicate.json");
        File.WriteAllText(
            duplicatePath,
            """{"id":"sample_map","name":"Duplicate Map","locations":[]}""");

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("sample.json", exception.Message);
        Assert.Contains("duplicate.json", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_ReportsBothFilesForDuplicateMapIdWithinDirectory()
    {
        var primaryDirectory = CreateTestPrimaryModDirectory();
        var duplicatePath = Path.Combine(primaryDirectory, "data", "maps", "nested", "duplicate.json");
        Directory.CreateDirectory(Path.GetDirectoryName(duplicatePath)!);
        File.WriteAllText(
            duplicatePath,
            """{"id":"sample_map","name":"Duplicate Map","locations":[]}""");

        var exception = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", primaryDirectory, Required: true),
        ]));

        Assert.Contains("sample.json", exception.Message);
        Assert.Contains("duplicate.json", exception.Message);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("true")]
    [InlineData("[1]")]
    public void JsonContentLoader_ReportsNestedMapSourceForInvalidDocument(string content)
    {
        var addonDirectory = CreateSparseAddonDirectory();
        var invalidPath = Path.Combine(addonDirectory, "data", "maps", "nested", "invalid.json");
        Directory.CreateDirectory(Path.GetDirectoryName(invalidPath)!);
        File.WriteAllText(invalidPath, content);

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("invalid.json", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_LoadsSparseAddonAndMergesDefinitionById()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind": "character", "id": "ally_warrior"},
                  "value": {"name": "Extended Warrior", "stats": {"bili": 77}}
                }
              ]
            }
            """);

        var repository = new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("test-addon", addonDirectory, Required: false),
        ]);

        Assert.Equal("Extended Warrior", repository.GetCharacter("ally_warrior").Name);
        Assert.Equal(77, repository.GetCharacter("ally_warrior").Stats[StatType.Bili]);
        Assert.NotNull(repository.GetMap("sample_map"));
    }

    [Fact]
    public void JsonContentLoader_MaterializesRootDefinitionReplacementWithoutCloning()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "set",
                  "target": {"kind": "character", "id": "ally_warrior"},
                  "value": {
                    "id": "ally_warrior",
                    "name": "Replacement Warrior",
                    "stats": {"max_hp": 44, "speed": 35, "movement": 3, "max_mp": 10},
                    "externalSkills": [{"level": 1, "id": "basic_attack"}],
                    "internalSkills": [],
                    "talentIds": [],
                    "equipmentIds": ["iron_blade"],
                    "specialSkillIds": []
                  }
                }
              ]
            }
            """);

        var repository = LoadWithAddon(addonDirectory).Repository;

        Assert.Equal("Replacement Warrior", repository.GetCharacter("ally_warrior").Name);
    }

    [Fact]
    public void JsonContentLoader_LoadsGeneratedAddonDataAndPatch()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        File.WriteAllText(
            Path.Combine(addonDirectory, "data", "game-tips.json"),
            """[{"id":"addon_tip","text":"Generated by the test addon."}]""");
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind": "externalSkill", "id": "basic_attack"},
                  "value": {"powerBase": 9}
                }
              ]
            }
            """);
        var repository = new JsonContentLoader().LoadFromMods(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("test-addon", addonDirectory, Required: false),
        ]);

        Assert.Equal("Generated by the test addon.", repository.GetGameTip("addon_tip").Text);
        Assert.Equal(9, repository.GetExternalSkill("basic_attack").PowerBase);
    }

    [Fact]
    public void JsonContentLoader_ReplacesStorySegmentWithSource()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WriteStory(
            addonDirectory,
            "replacement.story",
            """
            # test_story
            change_yuanbao(99)
            """);

        var loaded = LoadWithAddon(addonDirectory);
        var repository = loaded.Repository;

        var segment = repository.GetStorySegment("test_story");
        var command = Assert.IsType<Game.Core.Story.CommandStep>(Assert.Single(segment.Segment.Steps));
        Assert.Equal("change_yuanbao", command.Call.Root.Name);
        Assert.Equal("test-addon/replacement", segment.ScriptId);
        Assert.Empty(repository.GetStoryScript("test-base/test").Segments);
        var warning = Assert.Single(loaded.Report.Warnings);
        Assert.Equal("story:test_story", warning.Target);
        Assert.Equal("test-base", warning.PreviousModId);
        Assert.Equal("test-addon", warning.CurrentModId);
        Assert.Contains("test.story", warning.Message);
        Assert.Contains("replacement.story", warning.Message);
    }

    [Fact]
    public void GameConfig_LoadsFromBaseModDataDirectory()
    {
        var configPath = Path.Combine(PrimaryModDataPath, "game-config.json");
        var json = File.ReadAllText(configPath);
        var config = JsonSerializer.Deserialize<GameConfig>(json, GameJson.Default);

        Assert.NotNull(config);
        Assert.NotEmpty(config.InitialPartyCharacterIds);
        Assert.False(string.IsNullOrWhiteSpace(config.InitialStorySegmentId));
    }

    [Fact]
    public void BattlePresentation_VisualPresetsComposeAcrossAllProvidersAndRestoreOnRemoval()
    {
        var addon = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(addon, "data", "battle-visual-effects.json"), """
            [
              {"id":"calm","effects":[{"type":"人物染色","color":"蓝"},{"type":"呼吸发光","color":"金"}]},
              {"id":"fire","effects":[{"type":"人物染色","color":"淡红色"},
                {"type":"粒子","preset":"气焰升腾","color":"橙色","position":"脚底","density":24,"size":1.2,"opacity":0.7,"speed":2}]},
              {"id":"veil","effects":[{"type":"透明","opacity":0.55}]}
            ]
            """);
        File.WriteAllText(Path.Combine(addon, "data", "internal-skills.json"), """
            [{"id":"step","name":"step","affixes":[{"minimumLevel":2,"requiresEquippedInternalSkill":true,
              "effect":{"type":"battle_visual","visualEffect":"fire","priority":5}}]}]
            """);
        WritePatch(addon, """
            {"format":2,"operations":[
              {"op":"merge","target":{"kind":"battleVisualEffect","id":"calm"},
               "value":{"effects":[{"type":"人物染色","color":"冰蓝"},{"type":"呼吸发光","color":"金"},
                 {"type":"粒子","preset":"光点上浮","color":"青绿"}]}},
              {"op":"append","target":{"kind":"talent","id":"battle_focus"},"path":["affixes"],
               "values":[{"type":"battle_visual","visualEffect":"calm"}]},
              {"op":"append","target":{"kind":"buff","id":"burning"},"path":["affixes"],
               "values":[{"type":"battle_visual","visualEffect":"fire","priority":10}]},
              {"op":"append","target":{"kind":"item","id":"iron_blade"},"path":["affixes"],
               "values":[{"type":"battle_visual","visualEffect":"veil"}]},
              {"op":"append","target":{"kind":"externalSkill","id":"basic_attack"},"path":["affixes"],
               "values":[{"minimumLevel":3,"effect":{"type":"battle_visual","visualEffect":"veil"}}]}
            ]}
            """);
        var repo = LoadWithAddon(addon).Repository;
        var hero = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var unit = new BattleUnit("hero", hero, 1, new GridPosition(1, 1));
        BattleAppearance? Current() => BattleAppearance.Resolve(unit, true);
        Assert.Null(Current());
        hero.LearnTalent(repo.GetTalent("battle_focus"));
        var calm = new BattleAppearance(new BattleTint("冰蓝"), null, new BattleGlow("金"),
            new BattleParticles("光点上浮", "青绿"));
        Assert.Equal(calm, Current());
        Assert.Null(BattleAppearance.Resolve(new BattleUnit("dead", hero, 1, unit.Position, hp: 0), true));
        var blade = repo.GetEquipment("iron_blade");
        hero.AddEquipmentInstance(new EquipmentInstance("weapon", blade));
        hero.RebuildSnapshot();
        var veiled = calm with { Transparency = new BattleOpacity(0.55f) };
        Assert.Equal(veiled, Current());
        hero.SetExternalSkillState(repo.GetExternalSkill("basic_attack"), 2, 0, true);
        hero.RemoveEquipment(blade.SlotType);
        hero.RebuildSnapshot();
        Assert.Equal(calm, Current());
        hero.SetExternalSkillState(repo.GetExternalSkill("basic_attack"), 3, 0, true);
        Assert.Equal(veiled, Current());
        hero.SetInternalSkillState(repo.GetInternalSkill("step"), 2, 0);
        Assert.Equal(veiled, Current());
        hero.EquipInternalSkill("step");
        var fire = veiled with
        {
            Tint = new BattleTint("淡红色"),
            Particles = new BattleParticles("气焰升腾", "橙色", "脚底", 24, 1.2f, 0.7f, 2)
        };
        Assert.Equal(fire, Current());
        hero.EquipInternalSkill(null);
        Assert.Equal(veiled, Current());
        var buff = repo.GetBuff("burning");
        Assert.True(unit.TryApplyBuff(new BattleBuffInstance(buff, 2, 3, "hero", 1)));
        Assert.Equal(fire, Current());
        Assert.Null(BattleAppearance.Resolve(unit, false));
        Assert.False(unit.TryApplyBuff(new BattleBuffInstance(buff, 1, 4, "hero", 2)));
        Assert.True(unit.TryApplyBuff(new BattleBuffInstance(buff, 2, 5, "hero", 3)));
        Assert.Equal(fire, Current());
        Assert.Single(unit.RemoveBuffs(_ => true));
        Assert.Equal(veiled, Current());
        hero.RemoveTalent("battle_focus");
        hero.RemoveExternalSkill("basic_attack");
        Assert.Null(Current());
    }

    [Theory]
    [InlineData("[]", "效果")]
    [InlineData("""[{"type":"人物染色","color":"未知"}]""", "color")]
    [InlineData("""[{"type":"人物染色","color":"绿","strength":2}]""", "strength")]
    [InlineData("""[{"type":"透明","opacity":0}]""", "opacity")]
    [InlineData("""[{"type":"呼吸发光","color":"红","seconds":0}]""", "seconds")]
    [InlineData("""[{"type":"透明"},{"type":"透明"}]""", "重复")]
    [InlineData("""[{"type":"粒子","preset":"未知","color":"红"}]""", "preset")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"未知"}]""", "color")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红","position":"未知"}]""", "position")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红","density":33}]""", "density")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红","size":0}]""", "size")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红","opacity":1.1}]""", "opacity")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红","speed":0}]""", "speed")]
    [InlineData("""[{"type":"粒子","preset":"毒雾","color":"红"},{"type":"粒子","preset":"光点上浮","color":"蓝"}]""", "重复")]
    [InlineData("""[{"type":"脚底光环","color":"绿","size":1.2}]""", "size")]
    [InlineData("""[{"type":"脚底光环","color":"绿","opacity":0}]""", "opacity")]
    [InlineData("""[{"type":"脚底光环","color":"绿","seconds":0}]""", "seconds")]
    [InlineData("""[{"type":"光盾","color":"未知"}]""", "color")]
    [InlineData("""[{"type":"光盾","color":"金","size":1.4}]""", "size")]
    [InlineData("""[{"type":"光盾","color":"金","opacity":0}]""", "opacity")]
    [InlineData("""[{"type":"光盾","color":"金","seconds":0.1}]""", "seconds")]
    [InlineData("""[{"type":"头顶标记","icon":""}]""", "icon")]
    [InlineData("""[{"type":"触发动画","color":"未知"}]""", "color")]
    [InlineData("""[{"type":"触发动画","color":"绿","seconds":0}]""", "seconds")]
    [InlineData("""[{"type":"触发动画","color":"绿","seconds":1,"interval":1}]""", "interval")]
    [InlineData("""[{"type":"触发动画","color":"绿","enter":false,"exit":false}]""", "enter")]
    [InlineData("""[{"type":"自定义场景","scene":"res://demo"}]""", "scene")]
    [InlineData("""[{"type":"自定义场景","scene":"demo/../test"}]""", "scene")]
    [InlineData("""[{"type":"自定义场景","scene":"demo/test.tscn"}]""", "scene")]
    [InlineData("""[{"type":"自定义场景","scene":"demo/test","position":"未知"}]""", "position")]
    public void BattlePresentation_ValidatesEvenUnusedPresets(string effects, string field)
    {
        var addon = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(addon, "data", "battle-visual-effects.json"),
            $$"""[{"id":"bad","effects":{{effects}}}]""");
        var error = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains("bad", error.Message);
        Assert.Contains(field, error.Message);
    }

    [Fact]
    public void BattlePresentation_TriggersFollowPresetMembershipAndRestoreLowerPriorityLayers()
    {
        var addon = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(addon, "data", "battle-visual-effects.json"), """
            [
              {"id":"lotus","effects":[{"type":"脚底光环","color":"青绿"},
                {"type":"自定义场景","scene":"demo/lotus"},{"type":"头顶标记","icon":"icon/lotus"},
                {"type":"触发动画","color":"青绿","interval":4}]},
              {"id":"sun","effects":[{"type":"脚底光环","color":"金","size":0.7,"opacity":0.5,"seconds":6},
                {"type":"触发动画","color":"金","interval":3}]}
            ]
            """);
        WritePatch(addon, """
            {"format":2,"operations":[
              {"op":"append","target":{"kind":"talent","id":"battle_focus"},"path":["affixes"],
               "values":[{"type":"battle_visual","visualEffect":"lotus"}]},
              {"op":"append","target":{"kind":"buff","id":"burning"},"path":["affixes"],
               "values":[{"type":"battle_visual","visualEffect":"lotus","priority":1},
                         {"type":"battle_visual","visualEffect":"sun","priority":10}]}
            ]}
            """);
        var repo = LoadWithAddon(addon).Repository;
        var hero = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var unit = new BattleUnit("hero", hero, 1, new GridPosition(1, 1));
        BattleAppearance Current() => Assert.IsType<BattleAppearance>(BattleAppearance.Resolve(unit, true));
        hero.LearnTalent(repo.GetTalent("battle_focus"));
        var initial = Current();
        var lotus = Assert.Single(initial.Triggers!);
        Assert.Equal(new BattleTriggerChange(lotus, false), BattleAppearance.Transition(null, initial));
        Assert.Equal(new BattleVisualTrigger("青绿", Interval: 4), lotus.Trigger);
        Assert.Equal(new BattleEffectScene("demo/lotus"), initial.Scene);
        Assert.Equal(new BattleMarker("icon/lotus"), initial.Marker);
        var buff = repo.GetBuff("burning");
        Assert.True(unit.TryApplyBuff(new BattleBuffInstance(buff, 2, 3, "hero", 1)));
        var both = Current();
        Assert.Equal(2, both.Triggers!.Count);
        Assert.Equal("sun", both.Periodic!.Id);
        Assert.Equal(new BattleAura("金", 0.7f, 0.5f, 6), both.Aura);
        Assert.Equal(initial.Scene, both.Scene);
        Assert.Equal(new BattleTriggerChange(both.Periodic, false), BattleAppearance.Transition(initial, both));
        Assert.True(unit.TryApplyBuff(new BattleBuffInstance(buff, 2, 5, "hero", 2)));
        Assert.Null(BattleAppearance.Transition(both, Current()));
        hero.RemoveTalent("battle_focus");
        Assert.Null(BattleAppearance.Transition(both, Current()));
        hero.LearnTalent(repo.GetTalent("battle_focus"));
        Assert.Single(unit.RemoveBuffs(_ => true));
        var restored = Current();
        Assert.Equal(new BattleTriggerChange(both.Periodic, true), BattleAppearance.Transition(both, restored));
        Assert.Equal(lotus, restored.Periodic);
        Assert.Equal(new BattleAura("青绿"), restored.Aura);
        hero.RemoveTalent("battle_focus");
        Assert.Null(BattleAppearance.Resolve(unit, true));
        Assert.Equal(new BattleTriggerChange(lotus, true), BattleAppearance.Transition(restored, null));
    }

    [Fact]
    public void BattlePresentation_PeriodicOnlyDoesNotFlashOnEnterOrExit()
    {
        var source = new BattleTriggerSource("pulse", new BattleVisualTrigger("金", false, false, 3));
        var active = new BattleAppearance(null, null, null, Triggers: [source]);
        Assert.Equal(source, active.Periodic);
        Assert.Null(BattleAppearance.Transition(null, active));
        Assert.Null(BattleAppearance.Transition(active, null));
    }

    [Fact]
    public void BattlePresentation_ParticlesWithoutBodyEffectFollowBuffLifetime()
    {
        var addon = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(addon, "data", "battle-visual-effects.json"),
            """[{"id":"mist","effects":[{"type":"粒子","preset":"毒雾","color":"绿"}]}]""");
        WritePatch(addon, """
            {"format":2,"operations":[{"op":"append","target":{"kind":"buff","id":"burning"},
             "path":["affixes"],"values":[{"type":"battle_visual","visualEffect":"mist"}]}]}
            """);
        var buff = LoadWithAddon(addon).Repository.GetBuff("burning");
        var hero = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var unit = new BattleUnit("hero", hero, 1, new GridPosition(1, 1));
        Assert.True(unit.TryApplyBuff(new BattleBuffInstance(buff, 1, 2, "hero", 1)));
        Assert.Equal(new BattleAppearance(null, null, null, new BattleParticles("毒雾", "绿")),
            BattleAppearance.Resolve(unit, true));
        Assert.Single(unit.RemoveBuffs(_ => true));
        Assert.Null(BattleAppearance.Resolve(unit, true));
    }

    [Fact]
    public void BattlePresentation_RejectsMissingPreset()
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[{"op":"append","target":{"kind":"buff","id":"guarded"},
             "path":["affixes"],"values":[{"type":"battle_visual","visualEffect":"missing"}]}]}
            """);
        var error = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains("missing", error.Message);
    }

    [Theory]
    [InlineData("../bell", 1, 1)]
    [InlineData("bell", 0, 1)]
    [InlineData("bell", 1, 5)]
    public void BattlePresentation_RejectsInvalidTriggerAnimation(string id, int size, int speed)
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, $$$"""
            {"format":2,"operations":[{"op":"append","target":{"kind":"talent","id":"battle_focus"},
            "path":["affixes"],"values":[{"type":"hook","timing":"BeforeDamageCalculation",
            "triggerAnimation":{"animation":"{{{id}}}","size":{{{size}}},"speed":{{{speed}}} }}]}]}
            """);
        var error = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains("triggerAnimation", error.Message);
    }

    [Fact]
    public void BattlePresentation_AfterimageLoadsNamesAndDefaultsWithoutReplacingOtherAffixes()
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[
              {"op":"append","target":{"kind":"talent","id":"battle_focus"},"path":["affixes"],
               "values":[{"type":"move_afterimage"},{"type":"move_afterimage","color":"淡蓝色",
                          "count":3,"seconds":0.32,"opacity":0.6,"priority":2}]}
            ]}
            """);
        var repo = LoadWithAddon(addon).Repository;
        var effects = repo.GetTalent("battle_focus").Affixes;
        Assert.IsType<StatModifierAffix>(effects[0]);
        Assert.Equal(new MoveAfterimageAffix(), effects[1]);
        var trail = Assert.IsType<MoveAfterimageAffix>(effects[2]);
        Assert.Equal(new MoveAfterimageAffix("淡蓝色", 3, 0.6f, 0.32, 2), trail);
        Assert.Equal("淡蓝", trail.ColorName);
        Assert.Contains("淡蓝", Game.Application.Formatters.AffixFormatter.FormatCn(trail, repo));
    }

    [Theory]
    [InlineData("color", "\"不认识的颜色\"")]
    [InlineData("color", "null")]
    [InlineData("count", "0")]
    [InlineData("count", "5")]
    [InlineData("seconds", "0.01")]
    [InlineData("seconds", "0.51")]
    [InlineData("opacity", "0")]
    [InlineData("opacity", "1.01")]
    public void BattlePresentation_AfterimageRejectsInvalidFields(string key, string value)
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[{"op":"merge","target":{"kind":"externalSkill","id":"basic_attack"},
             "value":{"affixes":[{"effect":{"type":"move_afterimage","KEY":VALUE}}]}}]}
            """.Replace("KEY", key).Replace("VALUE", value));
        var error = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains("basic_attack", error.Message);
        Assert.Contains($"move_afterimage.{key}", error.Message);
        if (key == "color") Assert.Contains("青绿", error.Message);
    }

    [Fact]
    public void BattlePresentation_LoadsGlobalAndSkillPatches()
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[
              {"op":"merge","target":{"kind":"gameConfig"},
               "value":{"battlePresentation":{"hit":{"recoil":6},"criticalHit":{"seconds":0.24}}}},
              {"op":"merge","target":{"kind":"externalSkill","id":"basic_attack"},
               "value":{"battlePresentation":{"attack":{"lunge":18},"impactMode":"targets"}}}
            ]}
            """);
        var loaded = LoadWithAddon(addon);
        Assert.Equal(new HitMotionDefinition(6), loaded.Config.BattlePresentation!.Hit);
        Assert.Equal(new HitMotionDefinition(Seconds: 0.24), loaded.Config.BattlePresentation.CriticalHit);
        Assert.Equal(new BattlePresentationDefinition(Attack: new(Lunge: 18), ImpactMode: BattleImpactMode.Targets),
            loaded.Repository.GetExternalSkill("basic_attack").BattlePresentation);
    }

    [Theory]
    [InlineData("hit", "recoil", 37)]
    [InlineData("criticalHit", "seconds", 0)]
    [InlineData("hit", "flash", -1)]
    [InlineData("attack", "lunge", 49)]
    [InlineData("attack", "windup", 25)]
    public void BattlePresentation_RejectsInvalidMotion(string group, string field, int number)
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[{"op":"merge","target":{"kind":"externalSkill","id":"basic_attack"},
             "value":{"battlePresentation":{"GROUP":{"FIELD":NUMBER}}}}]}
            """.Replace("GROUP", group).Replace("FIELD", field).Replace("NUMBER", number.ToString()));
        var exception = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains($"basic_attack.battlePresentation.{group}.{field}", exception.Message);
    }

    [Fact]
    public void BattlePresentation_NullTemplateLetsAnAddonOverrideOnlyLunge()
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {"format":2,"operations":[
              {"op":"merge","target":{"kind":"gameConfig"},
               "value":{"battlePresentation":{"attack":{"windup":5,"lunge":16},
                 "hit":{"recoil":7,"flash":0.45,"seconds":0.18},
                 "criticalHit":{"recoil":16,"flash":0.9,"seconds":0.24},"impactMode":"center"}}},
              {"op":"merge","target":{"kind":"externalSkill","id":"basic_attack"},
               "value":{"battlePresentation":{"attack":{"windup":null,"lunge":null},
                 "hit":{"recoil":null,"flash":null,"seconds":null},
                 "criticalHit":{"recoil":null,"flash":null,"seconds":null},"impactMode":null}}},
              {"op":"merge","target":{"kind":"externalSkill","id":"basic_attack"},
               "value":{"battlePresentation":{"attack":{"lunge":28}}}}
            ]}
            """);
        var loaded = LoadWithAddon(addon);
        var owner = TestContentFactory.CreateCharacterInstance("hero", TestContentFactory.CreateCharacterDefinition("hero"));
        var skill = new ExternalSkillInstance(
            loaded.Repository.GetExternalSkill("basic_attack"), owner, true);
        var action = new BattleActionResult([], [], BattleSkillCastInfo.Create(skill, skill));
        var target = new GridPosition(1, 0);
        var plan = BattleVisualPlan.Create("hero", new(0, 0), target, action,
            new Dictionary<string, GridPosition>(), loaded.Config.BattlePresentation, true);
        Assert.Equal(new AttackMotion(5, 28), plan.Attack);
        Assert.Equal(new HitMotion(7, 0.45f, 0.18), plan.Hit);
        Assert.Equal(new HitMotion(16, 0.9f, 0.24), plan.CriticalHit);
        Assert.Equal([target], plan.Impacts);
    }

    [Fact]
    public void JsonContentLoader_RejectsMissingInitialStorySegmentAfterModComposition()
    {
        var addon = CreateSparseAddonDirectory();
        WritePatch(addon, """
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind":"gameConfig"},
                  "value": {"initialStorySegmentId":"addon_start"}
                }
              ]
            }
            """);

        var exception = Assert.Throws<InvalidOperationException>(() => LoadWithAddon(addon));
        Assert.Contains("initialStorySegmentId 'addon_start'", exception.Message);

        WriteStory(addon, "start.story", "# addon_start");
        Assert.Equal("addon_start", LoadWithAddon(addon).Config.InitialStorySegmentId);
    }

    [Fact]
    public void JsonContentLoader_LoadModContentPatchesGameConfigAndReplacesStory()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WriteStory(addonDirectory, "replacement.story", "# test_story\nchange_silver(2)");
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind": "gameConfig"},
                  "value": {"maxLevel": 42}
                },
                {
                  "op": "append",
                  "target": {"kind": "gameConfig"},
                  "path": ["initialPartyCharacterIds"],
                  "values": ["ally_mage"]
                }
              ]
            }
            """);

        var loaded = new JsonContentLoader().LoadModContent(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("test-addon", addonDirectory, Required: false),
        ]);

        Assert.Equal(42, loaded.Config.MaxLevel);
        Assert.Equal(["ally_warrior", "ally_mage"], loaded.Config.InitialPartyCharacterIds);
        var steps = loaded.Repository.GetStorySegment("test_story").Segment.Steps;
        Assert.Equal("change_silver(2)", Assert.IsType<Game.Core.Story.CommandStep>(Assert.Single(steps)).Call.Source);
    }

    [Fact]
    public void JsonContentLoader_PatchesKeyedMapLocationById()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind": "map", "id": "sample_map"},
                  "path": ["locations", {"id": "sample_location"}],
                  "value": {"description": "已修改"}
                }
              ]
            }
            """);

        var repository = LoadWithAddon(addonDirectory).Repository;

        Assert.Equal("已修改", repository.GetMap("sample_map").Locations.Single(location => location.Id == "sample_location").Description);
    }

    [Fact]
    public void JsonContentLoader_InsertsAndMovesIdListItems()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "insertAfter",
                  "target": {"kind": "map", "id": "sample_map"},
                  "path": ["locations"],
                  "anchor": {"id": "sample_location"},
                  "value": {
                    "id": "测试地点",
                    "position": {"x": 1, "y": 2},
                    "description": "测试",
                    "picture": null,
                    "events": []
                  }
                },
                {
                  "op": "moveBefore",
                  "target": {"kind": "map", "id": "sample_map"},
                  "path": ["locations"],
                  "item": {"id": "测试地点"},
                  "anchor": {"id": "sample_location"}
                }
              ]
            }
            """);

        var locations = LoadWithAddon(addonDirectory).Repository.GetMap("sample_map").Locations;

        Assert.Equal("测试地点", locations[0].Id);
        Assert.Equal("sample_location", locations[1].Id);
    }

    [Fact]
    public void JsonContentLoader_RemovesIdListItem()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "remove",
                  "target": {"kind": "map", "id": "sample_map"},
                  "path": ["locations", {"id": "sample_location"}]
                }
              ]
            }
            """);

        var locations = LoadWithAddon(addonDirectory).Repository.GetMap("sample_map").Locations;

        Assert.DoesNotContain(locations, static location => location.Id == "sample_location");
    }

    [Fact]
    public void JsonContentLoader_RejectsLegacyPatchFormat()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 1,
              "operations": []
            }
            """);

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("unsupported format '1'", exception.Message);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("merge")]
    [InlineData("remove")]
    [InlineData("append")]
    public void JsonContentLoader_RejectsStoryPatchTargets(string operation)
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            $$"""
            {
              "format": 2,
              "operations": [
                {
                  "op": "{{operation}}",
                  "target": {"kind": "storySegment", "id": "test_story"},
                  "path": ["steps", {"id": "step-1"}]
                }
              ]
            }
            """);

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("unknown target kind 'storySegment'", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_RejectsCompleteDefinitionOverride()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        File.WriteAllText(
            Path.Combine(addonDirectory, "data", "characters.json"),
            """[{"id":"ally_warrior"}]""");

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("Use a patch", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_LaterAddonWinsAndReportsFieldConflict()
    {
        var firstAddon = CreateSparseAddonDirectory();
        var secondAddon = CreateSparseAddonDirectory();
        WriteCharacterNamePatch(firstAddon, "第一个");
        WriteCharacterNamePatch(secondAddon, "第二个");

        var loaded = new JsonContentLoader().LoadModContent(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("first", firstAddon, Required: false),
            new ModContentInput("second", secondAddon, Required: false),
        ]);

        Assert.Equal("第二个", loaded.Repository.GetCharacter("ally_warrior").Name);
        var warning = Assert.Single(loaded.Report.Warnings);
        Assert.Equal("first", warning.PreviousModId);
        Assert.Equal("second", warning.CurrentModId);
    }

    [Fact]
    public void JsonContentLoader_TestOperationGuardsExpectedBaseValue()
    {
        var addonDirectory = CreateSparseAddonDirectory();
        WritePatch(
            addonDirectory,
            """
            {
              "format": 2,
              "operations": [
                {
                  "op": "test",
                  "target": {"kind": "character", "id": "ally_warrior"},
                  "path": ["name"],
                  "value": "不是小虾米"
                }
              ]
            }
            """);

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addonDirectory));

        Assert.Contains("test failed", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_CompilesNestedSourcesAndResolvesCrossFileAndDependencyReferences()
    {
        var addon = CreateSparseAddonDirectory();
        var storyDirectory = Path.Combine(addon, "data", "stories", "支线");
        Directory.CreateDirectory(storyDirectory);
        File.WriteAllText(Path.Combine(storyDirectory, "a.story"), """
            # addon_start
            call addon_end
            call test_story
            """);
        File.WriteAllText(Path.Combine(storyDirectory, "b.story"), """
            # addon_end
            change_silver(7)
            """);

        var loaded = LoadWithAddon(addon);

        var script = loaded.Repository.GetStoryScript("test-addon/支线/a");
        Assert.Equal("addon_start", Assert.Single(script.Segments).Name);
        Assert.Equal("test-addon/支线/b", loaded.Repository.GetStorySegment("addon_end").ScriptId);
        Assert.Equal("test-base/test", loaded.Repository.GetStorySegment("test_story").ScriptId);
        Assert.Empty(Directory.GetFiles(storyDirectory, "*.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void JsonContentLoader_RecompilesChangedSourceOnNextLoad()
    {
        var addon = CreateSparseAddonDirectory();
        var storyDirectory = Path.Combine(addon, "data", "stories");
        Directory.CreateDirectory(storyDirectory);
        var sourcePath = Path.Combine(storyDirectory, "new.story");
        File.WriteAllText(sourcePath, "# addon_story\nchange_silver(7)");
        var first = LoadWithAddon(addon);

        File.WriteAllText(sourcePath, "# addon_story\nchange_silver(9)");
        var second = LoadWithAddon(addon);

        var original = Assert.IsType<Game.Core.Story.CommandStep>(
            Assert.Single(first.Repository.GetStorySegment("addon_story").Segment.Steps));
        var updated = Assert.IsType<Game.Core.Story.CommandStep>(
            Assert.Single(second.Repository.GetStorySegment("addon_story").Segment.Steps));
        Assert.Equal("change_silver(7)", original.Call.Source);
        Assert.Equal("change_silver(9)", updated.Call.Source);
        Assert.Single(Directory.GetFiles(storyDirectory));
    }

    [Fact]
    public void JsonContentLoader_ReportsInvalidStorySourceAndCanLoadAfterCorrection()
    {
        var addon = CreateSparseAddonDirectory();
        var storyDirectory = Path.Combine(addon, "data", "stories");
        Directory.CreateDirectory(storyDirectory);
        var sourcePath = Path.Combine(storyDirectory, "broken.story");
        const string invalidSource = "# addon_story\nif @";
        File.WriteAllText(sourcePath, invalidSource);

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addon));

        Assert.Contains(sourcePath + "(2,4)", exception.Message);
        Assert.Contains("addon_story", exception.Message);
        Assert.IsType<Game.StoryDsl.StoryCompilationException>(exception.InnerException);
        Assert.Equal(invalidSource, File.ReadAllText(sourcePath));
        Assert.Single(Directory.GetFiles(storyDirectory));

        File.WriteAllText(sourcePath, "# addon_story\nchange_silver(9)");
        Assert.NotNull(LoadWithAddon(addon).Repository.GetStorySegment("addon_story"));
    }

    [Fact]
    public void JsonContentLoader_LoadsOnlyStorySourcesFromStoryDirectory()
    {
        var addon = CreateSparseAddonDirectory();
        var storyDirectory = Path.Combine(addon, "data", "stories");
        Directory.CreateDirectory(storyDirectory);
        File.WriteAllText(Path.Combine(storyDirectory, "notes.json"), "not a story source");
        File.WriteAllText(Path.Combine(storyDirectory, "new.story"), "# addon_story");

        var loaded = LoadWithAddon(addon);

        Assert.Empty(loaded.Repository.GetStorySegment("addon_story").Segment.Steps);
        Assert.False(loaded.Repository.TryGetStoryScript("test-addon/notes", out _));
    }

    [Fact]
    public void JsonContentLoader_RejectsDuplicateCompiledSegmentsWithinMod()
    {
        var addon = CreateSparseAddonDirectory();
        var storyDirectory = Path.Combine(addon, "data", "stories");
        Directory.CreateDirectory(storyDirectory);
        File.WriteAllText(Path.Combine(storyDirectory, "first.story"), "# addon_story");
        File.WriteAllText(Path.Combine(storyDirectory, "second.story"), "# addon_story");

        var exception = Assert.Throws<ContentLoadException>(() => LoadWithAddon(addon));

        Assert.Contains("addon_story", exception.Message);
        Assert.Contains("duplicated", exception.Message);
        Assert.Contains("first.story", exception.Message);
        Assert.Contains("second.story", exception.Message);
    }

    [Fact]
    public void JsonContentLoader_PreservesOtherSegmentsAndSourceOrderWithSameFileNameAcrossMods()
    {
        var primary = CreateTestPrimaryModDirectory();
        File.AppendAllText(Path.Combine(primary, "data", "stories", "test.story"),
            "\n# kept\nchange_silver(5)");
        var addon = CreateSparseAddonDirectory();
        WriteStory(addon, "test.story", """
            # added
            call kept
            # test_story
            call added
            """);

        var loaded = new JsonContentLoader().LoadModContent(
        [
            new ModContentInput("test-base", primary, Required: true),
            new ModContentInput("test-addon", addon, Required: false),
        ]);

        Assert.Equal("kept", Assert.Single(loaded.Repository.GetStoryScript("test-base/test").Segments).Name);
        Assert.Equal(["added", "test_story"],
            loaded.Repository.GetStoryScript("test-addon/test").Segments.Select(segment => segment.Name));
        var entry = loaded.Repository.GetStorySegment("test_story");
        Assert.Equal(3, entry.Script.Segments.Count);
        Assert.Same(entry.Segment, Assert.Single(entry.Script.Segments, segment => segment.Name == "test_story"));
        Assert.Equal("added", Assert.IsType<Game.Core.Story.CallStep>(Assert.Single(entry.Segment.Steps)).Target);
        Assert.Single(loaded.Report.Warnings);
    }

    [Fact]
    public void JsonContentLoader_LaterStoryReplacementWinsAndReportsEachSource()
    {
        var first = CreateSparseAddonDirectory();
        var second = CreateSparseAddonDirectory();
        WriteStory(first, "test.story", "# test_story\nchange_silver(7)");
        WriteStory(second, "test.story", "# test_story\nchange_silver(9)");

        var loaded = new JsonContentLoader().LoadModContent(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("first-addon", first, Required: false),
            new ModContentInput("second-addon", second, Required: false),
        ]);

        var entry = loaded.Repository.GetStorySegment("test_story");
        Assert.Equal("second-addon/test", entry.ScriptId);
        Assert.Equal("change_silver(9)",
            Assert.IsType<Game.Core.Story.CommandStep>(Assert.Single(entry.Segment.Steps)).Call.Source);
        Assert.Empty(loaded.Repository.GetStoryScript("first-addon/test").Segments);
        Assert.Collection(loaded.Report.Warnings,
            warning =>
            {
                Assert.Equal("test-base", warning.PreviousModId);
                Assert.Equal("first-addon", warning.CurrentModId);
            },
            warning =>
            {
                Assert.Equal("first-addon", warning.PreviousModId);
                Assert.Equal("second-addon", warning.CurrentModId);
            });
    }

    [Fact]
    public void JsonContentLoader_ValidatesReferencesAfterStoryReplacement()
    {
        var primary = CreateTestPrimaryModDirectory();
        WriteStory(primary, "test.story", "# test_story\ncall removed_target");
        var addon = CreateSparseAddonDirectory();
        WriteStory(addon, "replacement.story", "# test_story\ncall added\n# added\nchange_silver(7)");
        var inputs = new[]
        {
            new ModContentInput("test-base", primary, Required: true),
            new ModContentInput("test-addon", addon, Required: false),
        };

        var loaded = new JsonContentLoader().LoadModContent(inputs);
        Assert.Equal(2, loaded.Repository.GetStorySegment("test_story").Script.Segments.Count);

        WriteStory(addon, "replacement.story", "# test_story\ncall missing_target");
        var exception = Assert.Throws<InvalidOperationException>(() => new JsonContentLoader().LoadModContent(inputs));
        Assert.Contains("missing_target", exception.Message);
    }

    private static ProjectDataRoot CreateTempProjectDataRoot()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TestScratch", "jyxr-mod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return ProjectDataRoot.FromPath(path);
    }

    private static ModContext CreateContext(
        ProjectDataRoot root,
        string id,
        ModType type,
        IReadOnlyList<string>? dependencies = null,
        SaveImpact saveImpact = SaveImpact.Gameplay)
    {
        var directory = Path.Combine(root.ModsDirectoryPath, id);
        Directory.CreateDirectory(directory);
        return new ModContext(
            root,
            directory,
            new ModManifest(
                id,
                id,
                "1",
                type,
                Dependencies: dependencies,
                SaveImpact: type == ModType.Game ? SaveImpact.Structural : saveImpact));
    }

    private static string CreateTestPrimaryModDirectory()
    {
        var root = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(root.ModsDirectoryPath, "test-base");
        var dataDirectory = Path.Combine(modDirectory, "data");
        Directory.CreateDirectory(dataDirectory);
        foreach (var sourcePath in Directory.EnumerateFiles(
                     SampleContentDirectoryPath,
                     "*.json",
                     SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(SampleContentDirectoryPath, sourcePath);
            var targetPath = Path.Combine(dataDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(sourcePath, targetPath);
        }

        File.WriteAllText(
            Path.Combine(dataDirectory, "game-config.json"),
            """
            {
              "initialStorySegmentId": "test_story",
              "initialPartyCharacterIds": ["ally_warrior"],
              "mainMenuMusic": "audio/test_theme",
              "mainMenuBackground": "map/test_background",
              "selectablePortraitIds": ["head/test_portrait"],
              "randomBattleMusics": ["audio/test_battle"],
              "equipmentRandomAffixCountWeights": [{"count": 1, "weight": 1}]
            }
            """);
        var storyDirectory = Path.Combine(dataDirectory, "stories");
        Directory.CreateDirectory(storyDirectory);
        File.WriteAllText(
            Path.Combine(storyDirectory, "test.story"),
            """
            # test_story
            change_silver(1)
            """);
        return modDirectory;
    }

    private static string CreateSparseAddonDirectory()
    {
        var root = CreateTempProjectDataRoot();
        var modDirectory = Path.Combine(root.ModsDirectoryPath, "test-addon");
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        return modDirectory;
    }

    private static LoadedModContent LoadWithAddon(string addonDirectory) =>
        new JsonContentLoader().LoadModContent(
        [
            new ModContentInput("test-base", PrimaryModDirectoryPath, Required: true),
            new ModContentInput("test-addon", addonDirectory, Required: false),
        ]);

    private static void WriteCharacterNamePatch(string addonDirectory, string name) =>
        WritePatch(
            addonDirectory,
            $$"""
            {
              "format": 2,
              "operations": [
                {
                  "op": "merge",
                  "target": {"kind": "character", "id": "ally_warrior"},
                  "value": {"name": "{{name}}"}
                }
              ]
            }
            """);

    private static void WritePatch(string addonDirectory, string json)
    {
        var patchDirectory = Path.Combine(addonDirectory, "patches");
        Directory.CreateDirectory(patchDirectory);
        File.WriteAllText(Path.Combine(patchDirectory, "010-test.patch.json"), json);
    }

    private static void WriteStory(string modDirectory, string relativePath, string source)
    {
        var path = Path.Combine(modDirectory, "data", "stories", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
    }
}
