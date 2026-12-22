using Game.Core.Definitions;
using Game.Core.Persistence;

namespace Game.Core.Model;

public readonly record struct FieldKey(string Id, string TargetId);

public sealed class ModFieldState
{
    // Keep disabled packages' records intact, including their target type and schema version.
    private readonly Dictionary<FieldKey, FieldRecord> _records = [];

    public ExpressionValue Read(FieldDefinition definition, string targetId) =>
        _records.TryGetValue(new(definition.Id, targetId), out var record)
            ? record.Value.ToExpressionValue() : definition.Initial;

    public void Set(FieldDefinition definition, string targetId, ExpressionValue? value)
    {
        var key = new FieldKey(definition.Id, targetId);
        if (value is null) _records.Remove(key);
        else _records[key] = new(definition.Id, definition.Target, targetId,
            StoryVariableRecord.FromExpressionValue(definition.Normalize(value.Value, true)));
    }

    public void Validate(ModExtensions extensions)
    {
        foreach (var record in _records.Values)
        {
            if (!extensions.Fields.TryGetValue(record.Id, out var field)) continue;
            if (record.Version != 1 || record.Target != field.Target)
                throw new InvalidOperationException($"Field '{field.Id}' requires a save migration.");
            field.Normalize(record.Value.ToExpressionValue(), false);
        }
    }

    internal IReadOnlyList<FieldRecord>? ToRecord() => _records.Count == 0 ? null :
        _records.Values.OrderBy(x => x.Id, StringComparer.Ordinal)
            .ThenBy(x => x.TargetId, StringComparer.Ordinal).ToArray();

    internal static ModFieldState Restore(IReadOnlyList<FieldRecord>? records)
    {
        var result = new ModFieldState();
        foreach (var record in records ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);
            ArgumentException.ThrowIfNullOrWhiteSpace(record.TargetId);
            result._records.Add(new(record.Id, record.TargetId), record);
        }
        return result;
    }
}
