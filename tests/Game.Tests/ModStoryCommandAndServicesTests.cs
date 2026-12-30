using Game.Application;
using Game.Application.Mods;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using System.Text.Json;

namespace Game.Tests;

public sealed class ModStoryCommandAndServicesTests
{
    [Fact]
    public async Task PluginStoryCommands_SupportSyncAsyncHostPromptsAndExecutionTarget()
    {
        var heroDef = TestContentFactory.CreateCharacterDefinition("主角") with { Name = "主角" };
        var companionDef = TestContentFactory.CreateCharacterDefinition("同伴") with { Name = "郭襄" };
        var sword = TestContentFactory.CreateEquipment("sword_1", EquipmentSlotType.Weapon);
        var pill = new NormalItemDefinition
        {
            Id = "pill_1",
            Name = "增益丹",
            Type = ItemType.Booster,
            ConsumeOnUse = true,
        };
        var externalSkill = TestContentFactory.CreateExternalSkill("ext_1", hard: 6);
        var script = Game.StoryDsl.StoryCompiler.Compile("""
            # test_plugin_flow
            plugin_sync_silver(250)
            plugin_async_upgrade('ext_1')
            """);

        var repository = TestContentFactory.CreateRepository(
            characters: [heroDef, companionDef],
            equipment: [sword],
            items: [pill],
            externalSkills: [externalSkill],
            storyScripts: [script]);

        var state = new GameState();
        state.Party.AddMember(TestContentFactory.CreateCharacterInstance("主角", heroDef, state.EquipmentInstanceFactory));
        var companion = TestContentFactory.CreateCharacterInstance("同伴", companionDef, state.EquipmentInstanceFactory);
        state.Party.AddMember(companion);
        state.Inventory.AddItem(sword, 2);
        state.Inventory.AddItem(pill, 10);

        ModStateService? observedSessionFromHook = null;
        var runtimeServices = ModRuntimeRegistry.CreateDefault();
        runtimeServices.OnSessionCreated(ctx =>
        {
            observedSessionFromHook = ctx.States;
            return new NoopDisposable();
        });
        runtimeServices.RegisterStoryCommands(ctx => new SamplePluginStoryCommands(ctx));

        var host = new InteractiveTestHost
        {
            OptionIndex = 1,
            TextInput = "铸魂铭文",
            IntegerInput = 4,
            SelectEntry = entries => entries.First(entry => entry.Definition.Id == "sword_1"),
            SelectMember = candidates => candidates.First(candidate => candidate.Character.Id == "同伴").Character,
        };

        var session = new GameSession(state, repository, host, runtimeServices: runtimeServices);
        Assert.Same(session.ModStates, observedSessionFromHook);
        Assert.Null(typeof(ModSessionContext).GetProperty("Session"));
        Assert.Null(typeof(ModStoryCommandContext).GetProperty("Session"));

        var execContext = new StoryExecutionContext(new Dictionary<string, ExpressionValue>(StringComparer.Ordinal)
        {
            [ItemUseService.ItemTargetCharacterIdVariable] = ExpressionValue.FromString("同伴"),
        });

        var outcome = await session.StoryService.ExecuteAsync("test_plugin_flow", execContext);
        Assert.Equal(StoryOutcome.Completed, outcome);
        Assert.Equal(250, session.State.Currency.Silver);

        Assert.Equal(1, session.State.Inventory.GetStack(sword).Quantity);
        var upgradedEntry = Assert.Single(session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>());
        var skillAffix = Assert.IsType<SkillBonusModifierAffix>(Assert.Single(upgradedEntry.Equipment.ExtraAffixes));
        Assert.Equal("ext_1", skillAffix.SkillId);
        Assert.Equal(0.4d, skillAffix.Value.Delta, 6);
        Assert.Equal(6, session.State.Inventory.GetStack(pill).Quantity);
        Assert.Contains(host.Dialogues, line => line.Speaker == "同伴" && line.Text.Contains("铸魂铭文", StringComparison.Ordinal));
    }

    [Fact]
    public void PluginStoryCommands_RejectCollisionWithBuiltInCommand()
    {
        var runtimeServices = ModRuntimeRegistry.CreateDefault();
        runtimeServices.RegisterStoryCommands(_ => new CollidingCommands());

        Assert.Throws<InvalidOperationException>(() =>
            new GameSession(new GameState(), TestContentFactory.CreateRepository(), runtimeServices: runtimeServices));
    }

    [Fact]
    public async Task ModStoryCommandContext_DiscardsPromptResultWhenStateReplacedDuringAwait()
    {
        var sword = TestContentFactory.CreateEquipment("sword_1", EquipmentSlotType.Weapon);
        var script = Game.StoryDsl.StoryCompiler.Compile("""
            # test_replace
            plugin_replace_check()
            """);
        var repository = TestContentFactory.CreateRepository(equipment: [sword], storyScripts: [script]);
        var initialState = new GameState();
        initialState.Inventory.AddItem(sword, 1);

        var runtimeServices = ModRuntimeRegistry.CreateDefault();
        var mutatedAfterReplace = false;
        runtimeServices.RegisterStoryCommands(ctx => new ReplaceAwareCommands(ctx, () => mutatedAfterReplace = true));

        GameSession? session = null;
        var host = new InteractiveTestHost
        {
            SelectEntry = entries =>
            {
                session!.ReplaceState(new GameState());
                return entries[0];
            },
        };
        session = new GameSession(initialState, repository, host, runtimeServices: runtimeServices);

        var outcome = await session.StoryService.ExecuteAsync("test_replace");
        Assert.Equal(StoryOutcome.StateReplaced, outcome);
        Assert.False(mutatedAfterReplace);
        Assert.Empty(session.State.Inventory.Entries);
    }

    [Fact]
    public void ChestService_EnforcesCapacityQuestItemRuleAndSupportsControlledReadWrite()
    {
        var token = new NormalItemDefinition
        {
            Id = "token_a",
            Name = "通行证",
            Type = ItemType.Utility,
            ConsumeOnUse = false,
        };
        var questItem = new NormalItemDefinition
        {
            Id = "quest_a",
            Name = "剧情密信",
            Type = ItemType.QuestItem,
            ConsumeOnUse = false,
        };
        var sword = TestContentFactory.CreateEquipment("sword_a", EquipmentSlotType.Weapon);
        var repository = TestContentFactory.CreateRepository(items: [token, questItem], equipment: [sword]);
        var config = new GameConfig { ChestBaseCapacity = 3, ChestPerRoundCapacity = 0 };
        var session = new GameSession(new GameState(), repository, config: config);

        var chestEvents = 0;
        session.Events.Subscribe<ChestChangedEvent>(_ => chestEvents++);

        Assert.False(session.ChestService.AddItem(questItem, 1).Success);
        Assert.Equal(0, chestEvents);

        Assert.True(session.ChestService.AddItem("token_a", 2).Success);
        Assert.Equal(2, session.ChestService.GetItemCount("token_a"));
        Assert.False(session.ChestService.AddItem("token_a", 2).Success);

        var extraAffix = new StatModifierAffix(StatType.Attack, ModifierValue.Add(15));
        session.InventoryService.AddEquipmentInstance(sword, [extraAffix]);
        var bagInstance = Assert.Single(session.State.Inventory.Entries);
        Assert.True(session.ChestService.Deposit(bagInstance, 1).Success);
        Assert.Equal(1, session.ChestService.GetItemCount("sword_a"));
        Assert.Equal(3, session.ChestService.Open().StoredItemCount);
        Assert.False(session.ChestService.Deposit(bagInstance).Success);
        Assert.False(session.ChestService.ExchangeStackItem("token_a", "quest_a").Success);
        Assert.False(session.ChestService.ExchangeStackItem("sword_a", "token_a").Success);
        var eventsBefore = chestEvents;
        Assert.True(session.ChestService.ExchangeStackItem("token_a", "sword_a").Success);
        Assert.Equal(eventsBefore + 1, chestEvents);
        Assert.Equal(3, session.ChestService.Open().StoredItemCount);
        var stack = Assert.Single(session.ChestService.GetEntries(e => e is StackInventoryEntry && e.Definition == sword));
        Assert.True(session.ChestService.ExchangeStackItem("sword_a", "token_a").Success);
        Assert.False(session.ChestService.Withdraw(stack).Success);

        Assert.True(session.ChestService.RemoveItem("sword_a", 1).Success);
        Assert.Equal(0, session.ChestService.GetItemCount("sword_a"));

        Assert.True(session.ChestService.WithdrawItem("token_a", 1).Success);
        Assert.Equal(1, session.ChestService.GetItemCount("token_a"));
        Assert.Equal(1, session.InventoryService.GetItemCount("token_a"));

        Assert.True(session.ChestService.DepositItem("token_a", 1).Success);
        Assert.Equal(2, session.ChestService.GetItemCount("token_a"));
        Assert.Equal(0, session.InventoryService.GetItemCount("token_a"));
        Assert.True(chestEvents >= 4);
    }

    [Fact]
    public void EquipmentAffixService_SplitsAndFoldsStackCleanlyAcrossSaveLoadAndRefreshesEquippedStats()
    {
        var heroDef = TestContentFactory.CreateCharacterDefinition("主角");
        var sword = TestContentFactory.CreateEquipment("iron_sword", EquipmentSlotType.Weapon);
        var talent = new TalentDefinition { Id = "sharp_eye", Name = "锐眼" };
        var externalSkill = TestContentFactory.CreateExternalSkill("basic_slash");
        var repository = TestContentFactory.CreateRepository(
            characters: [heroDef],
            equipment: [sword],
            talents: [talent],
            externalSkills: [externalSkill]);

        var state = new GameState();
        var hero = TestContentFactory.CreateCharacterInstance("主角", heroDef, state.EquipmentInstanceFactory);
        state.Party.AddMember(hero);
        var session = new GameSession(state, repository);

        var initialStack = session.InventoryService.AddItem(sword, 2);
        var comboAffixes = new AffixDefinition[]
        {
            new StatModifierAffix(StatType.Attack, ModifierValue.Add(20)),
            new StatModifierAffix(StatType.CritChance, ModifierValue.Add(0.05)),
        };

        var instanceEntry = Assert.IsType<EquipmentInstanceInventoryEntry>(
            session.EquipmentAffixService.AppendExtraAffixes(initialStack, comboAffixes));
        Assert.Equal(1, session.State.Inventory.GetStack(sword).Quantity);
        Assert.Single(session.EquipmentAffixService.GetExtraAffixGroups(instanceEntry));

        instanceEntry = Assert.IsType<EquipmentInstanceInventoryEntry>(
            session.EquipmentAffixService.AppendExtraAffixes(instanceEntry, [new GrantTalentAffix("sharp_eye")]));
        Assert.Equal(2, session.EquipmentAffixService.GetExtraAffixGroups(instanceEntry).Count);
        var resolvedTalentAffix = Assert.IsType<GrantTalentAffix>(instanceEntry.Equipment.ExtraAffixes[2]);
        Assert.Equal("锐眼", resolvedTalentAffix.Talent.Name);

        instanceEntry = Assert.IsType<EquipmentInstanceInventoryEntry>(
            session.EquipmentAffixService.ReplaceExtraAffixGroupAt(
                instanceEntry,
                0,
                [new SkillBonusModifierAffix("basic_slash", ModifierValue.Add(0.25))]));
        Assert.Equal(2, session.EquipmentAffixService.GetExtraAffixGroups(instanceEntry).Count);

        var afterFirstRemove = Assert.IsType<EquipmentInstanceInventoryEntry>(
            session.EquipmentAffixService.RemoveExtraAffixGroupAt(instanceEntry, 0));
        var foldedBackToStack = Assert.IsType<StackInventoryEntry>(
            session.EquipmentAffixService.RemoveExtraAffixGroupAt(afterFirstRemove, 0));
        Assert.Equal(2, foldedBackToStack.Quantity);
        Assert.Empty(session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>());

        var save = session.SaveGameService.CreateSave();
        var json = JsonSerializer.Serialize(save, GameJson.Default);
        var restored = JsonSerializer.Deserialize<SaveGame>(json, GameJson.Default)!;
        session.SaveGameService.LoadSave(restored);
        Assert.Equal(2, session.InventoryService.GetItemCount("iron_sword"));

        var reloadedHero = session.State.Party.GetMember("主角");
        session.InventoryService.EquipFromStack(reloadedHero, sword);
        var baseBili = reloadedHero.GetStat(StatType.Bili);
        session.EquipmentAffixService.SetEquippedExtraAffixes(
            reloadedHero,
            EquipmentSlotType.Weapon,
            [new StatModifierAffix(StatType.Bili, ModifierValue.Add(12))]);
        Assert.Equal(baseBili + 12, reloadedHero.GetStat(StatType.Bili));

        var currentBagEntry = Assert.Single(session.State.Inventory.Entries);
        Assert.Throws<InvalidOperationException>(() =>
            session.EquipmentAffixService.AppendExtraAffixes(
                currentBagEntry,
                [new SkillBonusModifierAffix("missing_skill", ModifierValue.Add(0.1))]));
        Assert.Throws<InvalidOperationException>(() =>
            session.EquipmentAffixService.AppendExtraAffixes(
                currentBagEntry,
                [new BuffLevelStatModifierAffix(StatType.Attack, AddPerLevel: 5)]));
    }

    private sealed class SamplePluginStoryCommands(ModStoryCommandContext context)
    {
        [StoryCommand("plugin_sync_silver")]
        public void AddSilver(int amount)
        {
            context.ChangeSilver(amount);
        }

        [StoryCommand("plugin_async_upgrade")]
        public async ValueTask<StoryCommandResult> UpgradeAsync(string skillId, CancellationToken cancellationToken)
        {
            var member = await context.SelectPartyMemberAsync(
                "选择角色",
                useExecutionItemTarget: true,
                cancellationToken: cancellationToken);
            if (member is null)
            {
                return StoryCommandResult.None;
            }

            var entry = await context.SelectInventoryEntryAsync(
                "选择装备",
                candidate => candidate.Definition is EquipmentDefinition,
                cancellationToken: cancellationToken);
            if (entry is null)
            {
                return StoryCommandResult.None;
            }

            var option = await context.SelectOptionAsync(
                "确认强化方案",
                ["普通", "强力"],
                speaker: member.Id,
                allowCancel: true,
                cancellationToken: cancellationToken);
            if (option is null)
            {
                return StoryCommandResult.None;
            }

            var inscription = await context.PromptTextAsync(
                new TextInputRequest("输入铭文", DefaultValue: "默认"),
                cancellationToken);
            var count = await context.PromptIntegerAsync(
                new IntegerInputRequest("输入消耗丹药数", DefaultValue: 1, MinValue: 1, MaxValue: 10),
                cancellationToken);
            if (inscription is null || count is null)
            {
                return StoryCommandResult.None;
            }

            context.Inventory.RemoveItem("pill_1", count.Value);
            context.Affixes.AppendExtraAffixes(
                entry,
                [new SkillBonusModifierAffix(skillId, ModifierValue.Add(count.Value * 0.1d))]);
            await context.DialogueAsync(member.Id, $"已完成【{inscription}】强化（档位 {option.Value}）", cancellationToken);
            return StoryCommandResult.None;
        }
    }

    [Fact]
    public void InstanceDataSurvivesAffixRemovalAndChestClone()
    {
        var sword = TestContentFactory.CreateEquipment("sword", EquipmentSlotType.Weapon);
        var repository = TestContentFactory.CreateRepository(equipment: [sword]);
        var session = new GameSession(new GameState(), repository);
        var entry = session.InventoryService.AddEquipmentInstance(sword, [], "custom:17");
        Assert.Same(entry, session.EquipmentAffixService.SetExtraAffixes(entry, []));
        Assert.True(session.ChestService.Deposit(entry).Success);
        var cloned = session.State.Chest.Clone(repository);
        var copy = Assert.IsType<EquipmentInstanceInventoryEntry>(Assert.Single(cloned.Inventory.Entries));
        Assert.Equal("custom:17", copy.Equipment.InstanceData);
    }

    private sealed class CollidingCommands
    {
        [StoryCommand("change_item")]
        public void DuplicateBuiltIn(string itemId) { }
    }

    private sealed class ReplaceAwareCommands(ModStoryCommandContext context, Action onUnexpectedCommit)
    {
        [StoryCommand("plugin_replace_check")]
        public async ValueTask CheckAsync(CancellationToken cancellationToken)
        {
            var entry = await context.SelectInventoryEntryAsync(
                "选择装备",
                candidate => candidate.Definition is EquipmentDefinition,
                cancellationToken: cancellationToken);
            if (entry is not null)
            {
                onUnexpectedCommit();
            }
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class InteractiveTestHost : IRuntimeHost
    {
        public List<DialogueContext> Dialogues { get; } = [];
        public int? OptionIndex { get; init; }
        public string? TextInput { get; init; }
        public int? IntegerInput { get; init; }
        public Func<IReadOnlyList<InventoryEntry>, InventoryEntry?>? SelectEntry { get; init; }
        public Func<IReadOnlyList<PartyMemberCandidate>, CharacterInstance?>? SelectMember { get; init; }

        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken)
        {
            Dialogues.Add(dialogue);
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken) =>
            ValueTask.FromResult(OptionIndex ?? 0);

        public ValueTask<int?> SelectOptionAsync(OptionSelectionRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(OptionIndex);

        public ValueTask<CharacterInstance?> SelectPartyMemberAsync(
            PartyMemberSelectionRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(SelectMember?.Invoke(request.Candidates));

        public ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
            InventoryEntrySelectionRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(SelectEntry?.Invoke(request.Entries));

        public ValueTask<string?> PromptTextAsync(TextInputRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(TextInput);

        public ValueTask<int?> PromptIntegerAsync(IntegerInputRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(IntegerInput);

        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken) =>
            ValueTask.FromResult(BattleOutcome.Win);
    }
}
