using Game.Core.Battle;
using Game.Core.Model;

namespace Game.Presentation.Battle;

public enum BattleVoicePriority { Hurt, Attack, Speech, Skill, Defeat, Legend }

public interface IBattleVoiceDirector
{
    void Cast(BattleUnit unit, BattleSkillCastInfo skill, IReadOnlyList<BattleMessage> messages);
    void Speech(BattleUnit unit, string text);
    void React(BattleUnit unit, bool defeated);
}

public sealed record BattleVoiceDirectorCreationContext(
    GameConfig Config,
    Func<string, BattleVoicePriority, bool> Play,
    Func<long> Milliseconds,
    Random Random,
    Func<string, bool>? ClipAvailable = null,
    IModFieldReader? ModFields = null);

public interface IBattleVoiceDirectorFactory
{
    IBattleVoiceDirector Create(BattleVoiceDirectorCreationContext context);
}

public sealed class DefaultBattleVoiceDirectorFactory : IBattleVoiceDirectorFactory
{
    public IBattleVoiceDirector Create(BattleVoiceDirectorCreationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new BattleVoiceDirector(
            context.Config,
            context.Play,
            context.Milliseconds,
            context.Random,
            context.ClipAvailable);
    }
}

/// <summary>One per battle. Uses wall time and presentation randomness, independent of combat simulation.</summary>
public sealed class BattleVoiceDirector(
    GameConfig config,
    Func<string, BattleVoicePriority, bool> play,
    Func<long> milliseconds,
    Random random,
    Func<string, bool>? clipAvailable = null) : IBattleVoiceDirector
{
    private readonly Dictionary<string, long> _lastActor = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), long> _lastSkill = [];
    private long? _lastCall;
    private string? _lastClip;

    public void Cast(BattleUnit unit, BattleSkillCastInfo skill, IReadOnlyList<BattleMessage> messages)
    {
        var now = milliseconds();
        var key = (unit.Id, skill.ResolvedSkillId);
        if (!skill.IsLegend && Cooling(unit, now)) return;

        var priority = skill.IsLegend ? BattleVoicePriority.Legend : BattleVoicePriority.Skill;
        var canName = skill.IsLegend || !_lastSkill.TryGetValue(key, out var last) ||
            now - last >= config.BattleVoice.SkillCooldownMs;
        if (canName && (TryCue(unit, "skill:" + skill.ResolvedSkillId, priority) ||
            (skill.BaseSkillId != skill.ResolvedSkillId && TryCue(unit, "skill:" + skill.BaseSkillId, priority))))
        {
            _lastSkill[key] = now;
        }
        else if (skill.IsLegend)
        {
            if (!TryCue(unit, "legend", priority) && !TryClips(unit.Character.Gender switch
                {
                    CharacterGender.Female => config.LegendFemaleVoiceSfxIds,
                    CharacterGender.Animal => [],
                    _ => config.LegendMaleVoiceSfxIds
                }, priority)) return;
        }
        else if (!AllowsAttackShout(unit, messages) || random.NextDouble() >= config.BattleVoice.AttackChance ||
                 !TryCue(unit, "attack", BattleVoicePriority.Attack))
        {
            return;
        }
        _lastActor[unit.Id] = now;
        _lastCall = now;
    }

    private bool AllowsAttackShout(BattleUnit unit, IReadOnlyList<BattleMessage> messages)
    {
        var attacksAnotherUnit = false;
        foreach (var message in messages)
        {
            if (message is BattleFact { Kind: BattleFactKind.Damaged, Damage: { } damage } &&
                damage.SourceUnitId == unit.Id && message.UnitId != unit.Id) attacksAnotherUnit = true;
            if (message is BattleCue { Kind: BattleCueKind.SpeechRequested, Speech: { } speech } &&
                message.UnitId == unit.Id &&
                config.Voices.Clips(unit.Character.Definition.Id, unit.Character.Gender, "speech:" + speech.Text)
                    .Any(pool => pool.Any(clip => clipAvailable?.Invoke(clip) ?? true)))
                return false;
        }
        return attacksAnotherUnit;
    }

    public void Speech(BattleUnit unit, string text)
    {
        var now = milliseconds();
        if (!Cooling(unit, now) && TryCue(unit, "speech:" + text, BattleVoicePriority.Speech))
        {
            _lastActor[unit.Id] = now;
            _lastCall = now;
        }
    }

    public void React(BattleUnit unit, bool defeated)
    {
        var now = milliseconds();
        if (!defeated && (!unit.IsAlive || Cooling(unit, now) ||
            random.NextDouble() >= config.BattleVoice.HurtChance)) return;
        if (TryCue(unit, defeated ? "defeat" : "hurt",
            defeated ? BattleVoicePriority.Defeat : BattleVoicePriority.Hurt))
        {
            _lastCall = now;
            _lastActor[unit.Id] = now;
        }
    }

    private bool Cooling(BattleUnit unit, long now) =>
        now - _lastCall < config.BattleVoice.GlobalCooldownMs ||
        (_lastActor.TryGetValue(unit.Id, out var last) && now - last < config.BattleVoice.ActorCooldownMs);

    private bool TryCue(BattleUnit unit, string cue, BattleVoicePriority priority)
    {
        foreach (var pool in config.Voices.Clips(unit.Character.Definition.Id, unit.Character.Gender, cue))
            if (TryClips(pool, priority)) return true;
        return false;
    }

    private bool TryClips(IReadOnlyList<string> clips, BattleVoicePriority priority)
    {
        if (clips.Count == 0) return false;
        var start = random.Next(clips.Count);
        var repeat = false;
        for (var i = 0; i < clips.Count; i++)
        {
            var clip = clips[(start + i) % clips.Count];
            if (clip == _lastClip)
            {
                repeat = true;
                continue;
            }
            if (!play(clip, priority)) continue;
            _lastClip = clip;
            return true;
        }
        return repeat && play(_lastClip!, priority);
    }
}
