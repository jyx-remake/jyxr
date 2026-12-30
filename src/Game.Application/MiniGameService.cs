using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class MiniGameService
{
    private const string LightnessTrainingScriptId = "qinggong";
    private const string StrengthTrainingScriptId = "dianxue";
    private const string LevelUpTrainingScriptId = "levelup";
    private const string LightnessTrainingPracticeKey = "lightness_training";
    private const string StrengthTrainingPracticeKey = "strength_training";
    private const string HeroSpeaker = "主角";
    private const string TrainerSpeaker = "佟湘玉";
    private const string StrengthTrainerSpeaker = "白展堂";
    private const string LevelUpEffectId = "音效.升级";
    private const int LightnessTrainingStatIncrease = 5;
    private const int LightnessTrainingPracticeMultiplier = 2;
    private const int StrengthTrainingStatIncrease = 5;
    private readonly GameSession _session;

    public MiniGameService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;

    public async ValueTask<StoryCommandResult> RunAsync(
        IRuntimeHost host,
        string gameId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

        return gameId.Trim() switch
        {
            LightnessTrainingScriptId => await RunLightnessTrainingAsync(host, cancellationToken),
            StrengthTrainingScriptId => await RunStrengthTrainingAsync(host, cancellationToken),
            LevelUpTrainingScriptId => await RunLevelUpTrainingAsync(host, cancellationToken),
            _ => ExecuteTodoCommand(),
        };
    }

    private async ValueTask<StoryCommandResult> RunLightnessTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Lightness training requires a mini-game runtime host.");
        }

        var origin = State;
        var survivedSeconds = Math.Max(0, await miniGameHost.RunLightnessTrainingAsync(cancellationToken));
        _session.Execution.RequireCurrent(origin, cancellationToken);
        await ResolveLightnessTrainingAsync(host, survivedSeconds, cancellationToken);
        return StoryCommandResult.None;
    }

    private async ValueTask ResolveLightnessTrainingAsync(
        IRuntimeHost host,
        int survivedSeconds,
        CancellationToken cancellationToken)
    {
        await SayAsync(host, TrainerSpeaker, $"你坚持了{survivedSeconds}秒！", cancellationToken);

        var reward = ResolveLightnessTrainingReward(survivedSeconds);
        if (reward is not null)
        {
            await SayAsync(host, TrainerSpeaker, reward.Tier.Dialogue, cancellationToken);
            _session.InventoryService.AddItem(reward.ItemId);
            if (_session.Config.Training.UniqueRewardIds.Contains(reward.ItemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(reward.ItemId);
            }
            await SayAsync(host, HeroSpeaker, $"获得{reward.ItemId} x 1", cancellationToken);
        }

        await ResolveLightnessTrainingGrowthAsync(host, survivedSeconds, cancellationToken);
    }

    private async ValueTask<StoryCommandResult> RunStrengthTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Strength training requires a mini-game runtime host.");
        }

        var availableItemIds = ResolveStrengthTrainingItemCandidates();
        var origin = State;
        var (score, itemCounts) = await miniGameHost.RunStrengthTrainingAsync(availableItemIds, cancellationToken);
        _session.Execution.RequireCurrent(origin, cancellationToken);
        if (itemCounts.Any(p => p.Value > 0 && !availableItemIds.Contains(p.Key)))
            throw new InvalidOperationException("Training returned an item outside the offered pool.");
        await ResolveStrengthTrainingAsync(host, score, itemCounts, cancellationToken);
        return StoryCommandResult.None;
    }

    private async ValueTask<StoryCommandResult> RunLevelUpTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        var threshold = ResolveLevelUpTrainingThreshold();
        foreach (var character in State.Party.Members)
        {
            if (character.Level < threshold)
            {
                _session.CharacterService.LevelUp(character.Id);
            }
        }

        await host.PlayEffectAsync(LevelUpEffectId, cancellationToken);
        return StoryCommandResult.None;
    }

    private int ResolveLevelUpTrainingThreshold()
    {
        var threshold = _session.Config.Training.InitialLevelLimit;
        foreach (var stage in _session.Config.Training.Stages)
            if (State.Story.IsStoryCompleted(stage.StoryId)) threshold = stage.LevelLimit;
        return threshold;
    }

    private IReadOnlyList<string> ResolveStrengthTrainingItemCandidates()
    {
        var itemIds = _session.Config.StrengthTrainingItemIds
            .Where(itemId => !_session.Config.Training.UniqueRewardIds.Contains(itemId) || !State.MiniGame.IsUniqueRewardClaimed(itemId))
            .ToArray();
        foreach (var itemId in itemIds)
        {
            _session.ContentRepository.GetItem(itemId);
        }

        if (itemIds.Length == 0)
        {
            throw new InvalidOperationException("Strength training has no available item candidates.");
        }

        return itemIds;
    }

    private async ValueTask ResolveStrengthTrainingAsync(
        IRuntimeHost host,
        int score,
        IReadOnlyDictionary<string, int> itemCounts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemCounts);

        foreach (var (itemId, quantity) in itemCounts.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            if (quantity <= 0)
            {
                continue;
            }

            _session.InventoryService.AddItem(itemId, quantity);
            if (_session.Config.Training.UniqueRewardIds.Contains(itemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(itemId);
            }
            await SayAsync(host, StrengthTrainerSpeaker, $"获得{itemId} x {quantity}", cancellationToken);
        }

        await ResolveStrengthTrainingGrowthAsync(host, score, cancellationToken);
    }

    private LightnessTrainingReward? ResolveLightnessTrainingReward(int survivedSeconds)
    {
        var tier = _session.Config.LightnessTrainingRewardTiers.FirstOrDefault(tier => tier.Contains(survivedSeconds));
        if (tier is null)
        {
            return null;
        }

        var candidates = tier.ItemIds
            .Where(itemId => !_session.Config.Training.UniqueRewardIds.Contains(itemId) || !State.MiniGame.IsUniqueRewardClaimed(itemId))
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        return new LightnessTrainingReward(tier, candidates[_session.RandomService.Next(0, candidates.Length)]);
    }

    private async ValueTask ResolveLightnessTrainingGrowthAsync(
        IRuntimeHost host,
        int survivedSeconds,
        CancellationToken cancellationToken)
    {
        var hero = State.Party.GetMember(Party.HeroCharacterId);
        var currentLightness = hero.GetBaseStat(StatType.Shenfa);
        if (currentLightness >= _session.Config.MiniGameMaxAttribute)
        {
            await SayAsync(host, HeroSpeaker, "貌似练这个已经没什么长进了...", cancellationToken);
            return;
        }

        var practicePoints = checked(State.MiniGame.GetPracticePoints(LightnessTrainingPracticeKey) +
            survivedSeconds * LightnessTrainingPracticeMultiplier);
        if (practicePoints >= currentLightness)
        {
            State.MiniGame.SetPracticePoints(LightnessTrainingPracticeKey, 0);
            var increase = Math.Min(
                LightnessTrainingStatIncrease,
                _session.Config.MiniGameMaxAttribute - currentLightness);
            _session.CharacterService.AddBaseStat(Party.HeroCharacterId, "shenfa", increase);
            await SayAsync(
                host,
                HeroSpeaker,
                $"你的身法进步了！身法从【{currentLightness}】提高至【{currentLightness + increase}】！",
                cancellationToken);
            return;
        }

        State.MiniGame.SetPracticePoints(LightnessTrainingPracticeKey, practicePoints);
        await SayAsync(host, HeroSpeaker, "你练习了一会儿，对轻身功夫似乎有了一些心得...", cancellationToken);
    }

    private async ValueTask ResolveStrengthTrainingGrowthAsync(
        IRuntimeHost host,
        int score,
        CancellationToken cancellationToken)
    {
        var hero = State.Party.GetMember(Party.HeroCharacterId);
        var currentStrength = hero.GetBaseStat(StatType.Bili);
        if (currentStrength >= _session.Config.MiniGameMaxAttribute)
        {
            State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, 0);
            await SayAsync(host, HeroSpeaker, "貌似现在练这个已经没法提高臂力了。。", cancellationToken);
            return;
        }

        var practicePoints = checked(State.MiniGame.GetPracticePoints(StrengthTrainingPracticeKey) + score);
        if (practicePoints >= currentStrength)
        {
            State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, 0);
            var increase = Math.Min(
                StrengthTrainingStatIncrease,
                _session.Config.MiniGameMaxAttribute - currentStrength);
            _session.CharacterService.AddBaseStat(Party.HeroCharacterId, "bili", increase);
            await SayAsync(
                host,
                HeroSpeaker,
                $"你的臂力进步了！臂力从【{currentStrength}】提高至【{currentStrength + increase}】！",
                cancellationToken);
            return;
        }

        State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, practicePoints);
        await SayAsync(host, HeroSpeaker, "你练习了一会儿，对臂力功夫似乎有了一些心得...", cancellationToken);
    }

    private StoryCommandResult ExecuteTodoCommand()
    {
        _session.Events.Publish(new ToastRequestedEvent("game指令暂未实现", ToastTone.Error));
        return StoryCommandResult.None;
    }

    private async ValueTask SayAsync(
        IRuntimeHost host,
        string speaker,
        string text,
        CancellationToken cancellationToken)
    {
        var origin = State;
        await host.DialogueAsync(new DialogueContext(speaker, text), cancellationToken);
        _session.Execution.RequireCurrent(origin, cancellationToken);
    }

    private sealed record LightnessTrainingReward(
        LightnessTrainingRewardTierConfig Tier,
        string ItemId);
}
