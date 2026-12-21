using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Model.Skills;

public sealed class ExternalSkillInstance(
    ExternalSkillDefinition definition,
    CharacterInstance owner,
    bool active,
    IEnumerable<string>? disabledFormSkillIds = null) : SkillInstance(owner), IFormSkillSource
{
    private bool _isActive = active;
    private readonly FormSkillActivationState _formSkillActivation = new(
        (definition ?? throw new ArgumentNullException(nameof(definition))).FormSkills,
        disabledFormSkillIds);
    private IReadOnlyList<FormSkillInstance>? _formSkills;

    public ExternalSkillDefinition Definition { get; } = definition ?? throw new ArgumentNullException(nameof(definition));

    public override string Id => Definition.Id;
    public override BattlePresentationDefinition BattlePresentation =>
        (Definition.BattlePresentation ?? base.BattlePresentation).Overlay(CurrentLevelOverride?.BattlePresentation);
    public override string Name => Definition.Name;
    public override string Description => Definition.Description;
    public override string Icon => Definition.Icon;
    public override string Animation => CurrentLevelOverride?.Animation ?? Definition.Animation;
    public override string Audio => Definition.Audio;
    public override int CurrentCooldown { get; set; }
    public override SkillKind SkillKind => SkillKind.External;
    public override WeaponType WeaponType => Definition.Type;
    public override double Power
    {
        get
        {
            if (Level < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(Level));
            }

            if (Definition.LevelOverrides.TryGetValue(Level, out var overrideDefinition)
                && overrideDefinition.PowerOverride is not null)
            {
                return overrideDefinition.PowerOverride.Value * (1 + Bonus);
            }

            return (Definition.PowerBase + (Level - 1) * Definition.PowerStep) * (1 + Bonus);
        }
    }

    public override bool IsActive => _isActive;
    public IReadOnlySet<string> DisabledFormSkillIds => _formSkillActivation.DisabledFormSkillIds;
    public override int MpCost => Definition.Cost?.Mp ?? SkillHelper.GetMpCost(this);
    public override int RageCost => Definition.Cost.Rage;
    public override int Cooldown => CurrentLevelOverride?.Cooldown ?? Definition.Cooldown;
    public override bool CanCastAtSelf =>
        CurrentTargeting.CanCastAtSelf ?? SkillTargetingDefaults.CanCastAtSelf(ImpactType);
    public override bool CanImpactSelf =>
        CurrentTargeting.CanImpactSelf ?? SkillTargetingDefaults.CanImpactSelf;
    public override int CastSize => CurrentTargeting.CastSize ?? SkillHelper.GetCastSize(this);
    public override SkillImpactType ImpactType => CurrentTargeting.ImpactType ?? SkillHelper.GetImpactType(this);
    public override int ImpactSize => CurrentTargeting.ImpactSize ?? SkillHelper.GetImpactSize(this);
    public override IReadOnlyList<SkillBuffDefinition> Buffs => Definition.Buffs;
    public override bool IsHarmony => Definition.IsHarmony;
    public override double Affinity => Definition.Affinity;

    public IReadOnlyList<FormSkillInstance> GetFormSkills() =>
        _formSkills ??= Definition.FormSkills.Select(definition => new FormSkillInstance(definition, this)).ToList();

    public override void ResetBattleCooldown()
    {
        base.ResetBattleCooldown();
        if (_formSkills is null)
        {
            return;
        }

        foreach (var formSkill in _formSkills)
        {
            formSkill.ResetBattleCooldown();
        }
    }

    public bool SetActive(bool isActive)
    {
        if (_isActive == isActive)
        {
            return false;
        }

        _isActive = isActive;
        return true;
    }

    public bool IsFormSkillEnabled(string formSkillId) =>
        _formSkillActivation.IsEnabled(Id, formSkillId);

    public bool SetFormSkillActive(string formSkillId, bool isActive) =>
        _formSkillActivation.SetActive(Id, formSkillId, isActive);

    public void SetState(int level, int exp, bool isActive)
    {
        Level = level;
        Exp = exp;
        _isActive = isActive;
    }

    public SkillLevelChange<ExternalSkillInstance> UpgradeLevel(int levels, int maxLevel)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        ValidateMaxLevel(maxLevel);

        var oldLevel = Level;
        var targetLevel = Math.Max(oldLevel, Math.Min(checked(oldLevel + levels), maxLevel));
        if (targetLevel == oldLevel)
        {
            return new SkillLevelChange<ExternalSkillInstance>(this, oldLevel, targetLevel, false);
        }

        Level = targetLevel;
        Exp = 0;
        return new SkillLevelChange<ExternalSkillInstance>(this, oldLevel, targetLevel, false);
    }

    public int LevelUpExp => GetLevelUpExp(Level);

    public int GetLevelUpExp(int currentLevel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(currentLevel, 1);
        return (int)((currentLevel / 4f) * ((float)Definition.Hard + 1f) / 4f * 15f * 8f);
    }

    private ExternalSkillLevelDefinition? CurrentLevelOverride =>
        Definition.LevelOverrides.GetValueOrDefault(Level);

    private SkillTargetingDefinition CurrentTargeting =>
        CurrentLevelOverride?.Targeting ?? Definition.Targeting;
}
