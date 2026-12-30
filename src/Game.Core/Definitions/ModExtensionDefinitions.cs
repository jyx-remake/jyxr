using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Serialization;

namespace Game.Core.Definitions;

public enum FieldType { Number, Bool, Text }
public enum FieldAccess { Private, PublicRead }
public enum FieldOverflow { Reject, Clamp }

public static class FieldTypes
{
    public static ExpressionValueKind Kind(this FieldType type) => type switch
    {
        FieldType.Number => ExpressionValueKind.Number,
        FieldType.Bool => ExpressionValueKind.Boolean,
        FieldType.Text => ExpressionValueKind.String,
        _ => throw new InvalidOperationException($"Invalid type {type}.")
    };
}

public sealed record FieldDefinition
{
    public required string Id { get; init; }
    public required string Target { get; init; }
    public required FieldType Type { get; init; }
    public required JsonElement Default { get; init; }
    public FieldAccess Access { get; init; }
    public FieldOverflow Overflow { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public IReadOnlyList<string>? Choices { get; init; }

    public bool Accepts(IContentRepository repository, string targetId) => Target switch
    {
        "run" => targetId == "run",
        "character" => repository.TryGetCharacter(targetId, out _),
        "sect" => repository.TryGetSect(targetId, out _),
        _ => repository.Extensions.Collections[Target].Entries.Any(x => x.Id == targetId)
    };

    [JsonIgnore]
    public ExpressionValue Initial => Type switch
    {
        FieldType.Number => ExpressionValue.FromNumber(Default.GetDouble()),
        FieldType.Bool => ExpressionValue.FromBoolean(Default.GetBoolean()),
        _ => ExpressionValue.FromString(Default.GetString() ?? throw new InvalidOperationException(Id))
    };

    public ExpressionValue Normalize(ExpressionValue value, bool writing)
    {
        if (value.Kind != Type.Kind()) throw new InvalidOperationException($"{Id} requires {Type}, got {value.Kind}.");
        if (Choices != null && !Choices.Contains(value.Text))
            throw new InvalidOperationException($"{Id} does not allow '{value}'.");
        if (value.Number < Min || value.Number > Max)
        {
            if (!writing || Overflow != FieldOverflow.Clamp)
                throw new InvalidOperationException($"{Id} value {value} outside [{Min}, {Max}].");
            return ExpressionValue.FromNumber(Math.Clamp(value.Number, Min ?? double.MinValue, Max ?? double.MaxValue));
        }
        return value;
    }
}

public sealed record ModParameter([property: JsonRequired] string Name, [property: JsonRequired] FieldType Type);

public sealed record RuleDefinition
{
    public required string Id { get; init; }
    public IReadOnlyList<ModParameter> Parameters { get; init; } = [];
    public required FieldType Type { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public required ParsedExpression Value { get; init; }
}

public sealed record ModOperation
{
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? When { get; init; }
    [JsonConverter(typeof(ParsedCallJsonConverter))]
    public required ParsedCall Call { get; init; }
}

public sealed record ModActionDefinition
{
    public required string Id { get; init; }
    public IReadOnlyList<ModParameter> Parameters { get; init; } = [];
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? When { get; init; }
    public required IReadOnlyList<ModOperation> Steps { get; init; }
}

public sealed record SubscriptionDefinition
{
    public required string Id { get; init; }
    public required string Event { get; init; }
    public int Order { get; init; }
    public required ModOperation Handler { get; init; }
}

public sealed record ModColumn
{
    public required string Label { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public required ParsedExpression Value { get; init; }
}

public sealed record ModButton
{
    public required string Label { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? EnabledWhen { get; init; }
    [JsonConverter(typeof(ParsedCallJsonConverter))]
    public required ParsedCall Call { get; init; }
}

public sealed record ModViewDefinition
{
    public required string Id { get; init; }
    public required string Slot { get; init; }
    public required string Title { get; init; }
    public int Order { get; init; }
    public string Template { get; init; } = "single";
    public string Source { get; init; } = "run";
    public bool HideWhenEmpty { get; init; } = true;
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? VisibleWhen { get; init; }
    [JsonConverter(typeof(ParsedExpressionJsonConverter))]
    public ParsedExpression? SortBy { get; init; }
    public bool Descending { get; init; } = true;
    public int? Limit { get; init; }
    public required IReadOnlyList<ModColumn> Columns { get; init; }
    public ModButton? Button { get; init; }
}

public sealed record ModCollectionDefinition(string Id, IReadOnlyList<ModCollectionEntry> Entries);
public sealed record ModCollectionEntry(string Id, string Name);

public sealed class ModExtensions
{
    public IReadOnlyDictionary<string, FieldDefinition> Fields { get; init; } = new Dictionary<string, FieldDefinition>();
    public IReadOnlyDictionary<string, RuleDefinition> Rules { get; init; } = new Dictionary<string, RuleDefinition>();
    public IReadOnlyDictionary<string, ModActionDefinition> Actions { get; init; } = new Dictionary<string, ModActionDefinition>();
    public IReadOnlyDictionary<string, ModCollectionDefinition> Collections { get; init; } = new Dictionary<string, ModCollectionDefinition>();
    public IReadOnlyList<SubscriptionDefinition> Subscriptions { get; init; } = [];
    public IReadOnlyList<ModViewDefinition> Views { get; init; } = [];
}
