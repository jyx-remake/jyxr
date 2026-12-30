using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

public sealed class EquipmentAffixService
{
    private readonly GameSession _session;

    public EquipmentAffixService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private IContentRepository ContentRepository => _session.ContentRepository;

    public IReadOnlyList<AffixDefinition> GetExtraAffixes(InventoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        EnsureEquipmentEntry(entry);
        return entry is EquipmentInstanceInventoryEntry instanceEntry
            ? instanceEntry.Equipment.ExtraAffixes
            : [];
    }

    public IReadOnlyList<EquipmentAffixGroup> GetExtraAffixGroups(InventoryEntry entry) =>
        EquipmentAffixGroups.Group(GetExtraAffixes(entry));

    public InventoryEntry SetExtraAffixes(InventoryEntry entry, IEnumerable<AffixDefinition> extraAffixes) =>
        SetExtraAffixesCore(entry, extraAffixes, publishEvent: true);

    public InventoryEntry AppendExtraAffixes(InventoryEntry entry, IEnumerable<AffixDefinition> additionalAffixes)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(additionalAffixes);
        var next = GetExtraAffixes(entry).Concat(additionalAffixes).ToArray();
        return SetExtraAffixes(entry, next);
    }

    public InventoryEntry ReplaceExtraAffixGroupAt(
        InventoryEntry entry,
        int groupIndex,
        IEnumerable<AffixDefinition> replacementGroup)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(replacementGroup);
        var current = GetExtraAffixes(entry).ToList();
        var groups = EquipmentAffixGroups.Group(current);
        if (groupIndex < 0 || groupIndex >= groups.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(groupIndex), "Equipment affix group index is out of range.");
        }

        var group = groups[groupIndex];
        var replacement = replacementGroup.ToArray();
        if (replacement.Length == 0)
        {
            throw new ArgumentException("Replacement affix group cannot be empty.", nameof(replacementGroup));
        }

        current.RemoveRange(group.StartIndex, group.Count);
        current.InsertRange(group.StartIndex, replacement);
        return SetExtraAffixes(entry, current);
    }

    public InventoryEntry RemoveExtraAffixGroupAt(InventoryEntry entry, int groupIndex)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var current = GetExtraAffixes(entry).ToList();
        var groups = EquipmentAffixGroups.Group(current);
        if (groupIndex < 0 || groupIndex >= groups.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(groupIndex), "Equipment affix group index is out of range.");
        }

        var group = groups[groupIndex];
        current.RemoveRange(group.StartIndex, group.Count);
        return SetExtraAffixes(entry, current);
    }

    public void SetEquippedExtraAffixes(
        CharacterInstance character,
        EquipmentSlotType slotType,
        IEnumerable<AffixDefinition> extraAffixes)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(extraAffixes);
        if (!State.Party.TryGetCharacter(character.Id, out var partyCharacter) || !ReferenceEquals(partyCharacter, character))
        {
            throw new InvalidOperationException($"Character '{character.Id}' does not belong to the active session state.");
        }

        var equipped = character.GetEquipment(slotType)
            ?? throw new InvalidOperationException($"Character '{character.Id}' has no equipped item in slot '{slotType}'.");
        var resolved = ValidateAndResolveAffixes(extraAffixes);
        equipped.ReplaceExtraAffixes(resolved);
        character.RebuildSnapshot();
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    internal InventoryEntry SetExtraAffixesCore(
        InventoryEntry entry,
        IEnumerable<AffixDefinition> extraAffixes,
        bool publishEvent)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(extraAffixes);
        var equipmentDef = EnsureEquipmentEntry(entry);
        if (!State.Inventory.Entries.Contains(entry))
        {
            throw new InvalidOperationException("Target equipment entry does not belong to the current inventory.");
        }

        var resolved = ValidateAndResolveAffixes(extraAffixes);
        InventoryEntry updatedEntry;
        if (resolved.Count == 0 && entry is not EquipmentInstanceInventoryEntry { Equipment.InstanceData: not null })
        {
            if (entry is EquipmentInstanceInventoryEntry instanceEntry)
            {
                State.Inventory.RemoveEquipmentInstance(instanceEntry.Equipment.Id);
                updatedEntry = State.Inventory.AddItem(equipmentDef, 1);
            }
            else
            {
                return entry;
            }
        }
        else if (entry is EquipmentInstanceInventoryEntry existingInstanceEntry)
        {
            existingInstanceEntry.Equipment.ReplaceExtraAffixes(resolved);
            updatedEntry = existingInstanceEntry;
        }
        else
        {
            var instance = State.EquipmentInstanceFactory.Create(equipmentDef, resolved);
            State.Inventory.RemoveItem(equipmentDef, 1);
            updatedEntry = State.Inventory.AddEquipmentInstance(instance);
        }

        if (publishEvent)
        {
            _session.Events.Publish(new InventoryChangedEvent());
        }

        return updatedEntry;
    }

    private static EquipmentDefinition EnsureEquipmentEntry(InventoryEntry entry) =>
        entry.Definition as EquipmentDefinition
        ?? throw new InvalidOperationException($"Item '{entry.Definition.Id}' is not an equipment definition.");

    private IReadOnlyList<AffixDefinition> ValidateAndResolveAffixes(IEnumerable<AffixDefinition> affixes)
    {
        var list = new List<AffixDefinition>();
        foreach (var affix in affixes)
        {
            if (affix is null)
            {
                throw new ArgumentException("Equipment extra affixes cannot contain null entries.", nameof(affixes));
            }

            switch (affix)
            {
                case BuffLevelStatModifierAffix:
                    throw new InvalidOperationException("Equipment cannot contain a buff-level modifier.");

                case StatModifierAffix stat when !double.IsFinite(stat.Value.Delta):
                    throw new InvalidOperationException($"Equipment stat modifier '{stat.Stat}' requires a finite delta.");

                case WeaponBonusModifierAffix weapon when !double.IsFinite(weapon.Value.Delta):
                    throw new InvalidOperationException($"Equipment weapon bonus '{weapon.WeaponType}' requires a finite delta.");

                case SkillBonusModifierAffix skillBonus:
                    if (!double.IsFinite(skillBonus.Value.Delta))
                    {
                        throw new InvalidOperationException($"Equipment skill bonus '{skillBonus.SkillId}' requires a finite delta.");
                    }

                    if (!IsKnownSkillOrLegendId(skillBonus.SkillId))
                    {
                        throw new InvalidOperationException($"Equipment skill bonus references unknown skill '{skillBonus.SkillId}'.");
                    }
                    break;

                case LegendSkillChanceModifierAffix legendChance:
                    if (!double.IsFinite(legendChance.Value.Delta))
                    {
                        throw new InvalidOperationException($"Equipment legend skill chance '{legendChance.SkillId}' requires a finite delta.");
                    }

                    if (!ContentRepository.GetLegendSkills().Any(skill => string.Equals(skill.Id, legendChance.SkillId, StringComparison.Ordinal)))
                    {
                        throw new InvalidOperationException($"Equipment legend skill chance references unknown legend skill '{legendChance.SkillId}'.");
                    }
                    break;
            }

            affix.Resolve(ContentRepository);
            list.Add(affix);
        }

        return list;
    }

    private bool IsKnownSkillOrLegendId(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return false;
        }

        if (ContentRepository.TryGetExternalSkill(skillId, out _)
            || ContentRepository.TryGetInternalSkill(skillId, out _)
            || ContentRepository.TryGetSpecialSkill(skillId, out _))
        {
            return true;
        }

        if (ContentRepository.GetLegendSkills().Any(skill => string.Equals(skill.Id, skillId, StringComparison.Ordinal)))
        {
            return true;
        }

        return ContentRepository.GetExternalSkills().SelectMany(static skill => skill.FormSkills)
            .Concat(ContentRepository.GetInternalSkills().SelectMany(static skill => skill.FormSkills))
            .Any(form => string.Equals(form.Id, skillId, StringComparison.Ordinal));
    }
}
