using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.Core.Definitions;

public enum StandingPortraitKind
{
    Texture,
    SpriteSheet,
    Scene,
}

public sealed record StandingPortraitSheetDefinition(
    int Columns,
    int Rows,
    int FrameCount = 0,
    double Fps = 8d,
    bool Loop = true)
{
    [JsonIgnore]
    public int EffectiveFrameCount => FrameCount > 0 ? FrameCount : Columns * Rows;
}

[JsonConverter(typeof(StandingPortraitVariantDefinitionConverter))]
public sealed record StandingPortraitVariantDefinition(
    string Asset,
    StandingPortraitKind? Kind = null,
    StandingPortraitSheetDefinition? Sheet = null,
    bool? Breathing = null,
    IReadOnlyList<double>? Offset = null,
    double? Scale = null,
    bool? FlipX = null);

[JsonConverter(typeof(StandingPortraitDefinitionConverter))]
public sealed record StandingPortraitDefinition(
    string Asset,
    StandingPortraitKind? Kind = null,
    StandingPortraitSheetDefinition? Sheet = null,
    bool? Breathing = null,
    IReadOnlyList<double>? Offset = null,
    double Scale = 1d,
    bool FlipX = false,
    IReadOnlyDictionary<string, StandingPortraitVariantDefinition>? Expressions = null)
{
    public ResolvedStandingPortraitSpec Resolve(string? expression = null)
    {
        var normalizedExpression = string.IsNullOrWhiteSpace(expression) ? null : expression.Trim();
        if (normalizedExpression is not null && TryFindExpression(normalizedExpression, out var matchedKey, out var variant))
        {
            var variantKind = ResolveEffectiveKind(variant.Asset, variant.Kind, variant.Sheet);
            var variantOffset = variant.Offset ?? Offset;
            return new ResolvedStandingPortraitSpec(
                variant.Asset.Trim(),
                variantKind,
                variantKind == StandingPortraitKind.SpriteSheet ? variant.Sheet : null,
                variant.Breathing ?? Breathing ?? (variantKind == StandingPortraitKind.Texture),
                variantOffset is { Count: > 0 } ? variantOffset[0] : 0d,
                variantOffset is { Count: > 1 } ? variantOffset[1] : 0d,
                variant.Scale ?? Scale,
                variant.FlipX ?? FlipX,
                matchedKey);
        }

        var baseKind = ResolveEffectiveKind(Asset, Kind, Sheet);
        return new ResolvedStandingPortraitSpec(
            Asset.Trim(),
            baseKind,
            baseKind == StandingPortraitKind.SpriteSheet ? Sheet : null,
            Breathing ?? (baseKind == StandingPortraitKind.Texture),
            Offset is { Count: > 0 } ? Offset[0] : 0d,
            Offset is { Count: > 1 } ? Offset[1] : 0d,
            Scale,
            FlipX,
            baseKind == StandingPortraitKind.Scene ? normalizedExpression : null);
    }

    public static StandingPortraitKind ResolveEffectiveKind(
        string asset,
        StandingPortraitKind? kind,
        StandingPortraitSheetDefinition? sheet)
    {
        if (kind.HasValue)
        {
            return kind.Value;
        }

        if (sheet is not null)
        {
            return StandingPortraitKind.SpriteSheet;
        }

        var trimmed = asset?.Trim() ?? string.Empty;
        if (trimmed.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".scn", StringComparison.OrdinalIgnoreCase))
        {
            return StandingPortraitKind.Scene;
        }

        return StandingPortraitKind.Texture;
    }

    private bool TryFindExpression(
        string expression,
        out string matchedKey,
        out StandingPortraitVariantDefinition variant)
    {
        if (Expressions is not null)
        {
            if (Expressions.TryGetValue(expression, out var exact))
            {
                matchedKey = expression;
                variant = exact;
                return true;
            }

            foreach (var pair in Expressions)
            {
                if (string.Equals(pair.Key, expression, StringComparison.OrdinalIgnoreCase))
                {
                    matchedKey = pair.Key;
                    variant = pair.Value;
                    return true;
                }
            }
        }

        matchedKey = string.Empty;
        variant = null!;
        return false;
    }
}

public sealed record ResolvedStandingPortraitSpec(
    string Asset,
    StandingPortraitKind Kind,
    StandingPortraitSheetDefinition? Sheet,
    bool Breathing,
    double OffsetX,
    double OffsetY,
    double Scale,
    bool FlipX,
    string? Expression);

file static class StandingPortraitJsonReader
{
    public static StandingPortraitSheetDefinition? ReadSheet(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("standingPortrait.sheet must be a JSON object.");
        }

        int? columns = null;
        int? rows = null;
        var frameCount = 0;
        var fps = 8d;
        var loop = true;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (!columns.HasValue || !rows.HasValue)
                {
                    throw new JsonException("standingPortrait.sheet requires 'columns' and 'rows'.");
                }

                return new StandingPortraitSheetDefinition(columns.Value, rows.Value, frameCount, fps, loop);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in standingPortrait.sheet.");
            }

            var name = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON in standingPortrait.sheet.");
            }

            switch (name)
            {
                case "columns":
                    columns = reader.GetInt32();
                    break;
                case "rows":
                    rows = reader.GetInt32();
                    break;
                case "frameCount":
                    frameCount = reader.GetInt32();
                    break;
                case "fps":
                    fps = reader.GetDouble();
                    break;
                case "loop":
                    loop = reader.GetBoolean();
                    break;
                default:
                    throw new JsonException($"Unknown property '{name}' in standingPortrait.sheet.");
            }
        }

        throw new JsonException("Unterminated JSON object in standingPortrait.sheet.");
    }

    public static StandingPortraitKind? ReadKind(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("standingPortrait.kind must be a string.");
        }

        var text = reader.GetString();
        if (Enum.TryParse<StandingPortraitKind>(text, ignoreCase: true, out var kind) &&
            Enum.IsDefined(kind))
        {
            return kind;
        }

        throw new JsonException($"Unsupported standingPortrait.kind '{text}'. Expected texture, spriteSheet, or scene.");
    }

    public static IReadOnlyList<double>? ReadOffset(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("standingPortrait.offset must be an array of two numbers.");
        }

        var values = new List<double>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return values;
            }

            if (reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException("standingPortrait.offset elements must be numbers.");
            }

            values.Add(reader.GetDouble());
        }

        throw new JsonException("Unterminated JSON array in standingPortrait.offset.");
    }

    public static bool? ReadNullableBoolean(ref Utf8JsonReader reader, string owner)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            _ => throw new JsonException($"{owner} must be a boolean or null."),
        };
    }

    public static double? ReadNullableDouble(ref Utf8JsonReader reader, string owner)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => reader.GetDouble(),
            _ => throw new JsonException($"{owner} must be a number or null."),
        };
    }

    public static void WriteSheet(Utf8JsonWriter writer, StandingPortraitSheetDefinition sheet)
    {
        writer.WriteStartObject();
        writer.WriteNumber("columns", sheet.Columns);
        writer.WriteNumber("rows", sheet.Rows);
        writer.WriteNumber("frameCount", sheet.FrameCount);
        writer.WriteNumber("fps", sheet.Fps);
        writer.WriteBoolean("loop", sheet.Loop);
        writer.WriteEndObject();
    }

    public static void WriteOffset(Utf8JsonWriter writer, IReadOnlyList<double> offset)
    {
        writer.WriteStartArray();
        foreach (var item in offset)
        {
            writer.WriteNumberValue(item);
        }
        writer.WriteEndArray();
    }
}

public sealed class StandingPortraitVariantDefinitionConverter : JsonConverter<StandingPortraitVariantDefinition>
{
    public override StandingPortraitVariantDefinition Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new StandingPortraitVariantDefinition(reader.GetString() ?? string.Empty);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("standingPortrait expression variant must be a string or JSON object.");
        }

        string? asset = null;
        StandingPortraitKind? kind = null;
        StandingPortraitSheetDefinition? sheet = null;
        bool? breathing = null;
        IReadOnlyList<double>? offset = null;
        double? scale = null;
        bool? flipX = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (asset is null)
                {
                    throw new JsonException("standingPortrait expression variant requires 'asset'.");
                }

                return new StandingPortraitVariantDefinition(asset, kind, sheet, breathing, offset, scale, flipX);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in standingPortrait expression variant.");
            }

            var name = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON in standingPortrait expression variant.");
            }

            switch (name)
            {
                case "asset":
                    asset = reader.TokenType == JsonTokenType.String
                        ? reader.GetString()
                        : throw new JsonException("standingPortrait expression variant 'asset' must be a string.");
                    break;
                case "kind":
                    kind = StandingPortraitJsonReader.ReadKind(ref reader);
                    break;
                case "sheet":
                    sheet = StandingPortraitJsonReader.ReadSheet(ref reader);
                    break;
                case "breathing":
                    breathing = StandingPortraitJsonReader.ReadNullableBoolean(ref reader, "standingPortrait expression variant 'breathing'");
                    break;
                case "offset":
                    offset = StandingPortraitJsonReader.ReadOffset(ref reader);
                    break;
                case "scale":
                    scale = StandingPortraitJsonReader.ReadNullableDouble(ref reader, "standingPortrait expression variant 'scale'");
                    break;
                case "flipX":
                    flipX = StandingPortraitJsonReader.ReadNullableBoolean(ref reader, "standingPortrait expression variant 'flipX'");
                    break;
                default:
                    throw new JsonException($"Unknown property '{name}' in standingPortrait expression variant.");
            }
        }

        throw new JsonException("Unterminated JSON object in standingPortrait expression variant.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        StandingPortraitVariantDefinition value,
        JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("asset", value.Asset);
        if (value.Kind.HasValue)
        {
            writer.WriteString("kind", value.Kind.Value.ToString());
        }
        if (value.Sheet is not null)
        {
            writer.WritePropertyName("sheet");
            StandingPortraitJsonReader.WriteSheet(writer, value.Sheet);
        }
        if (value.Breathing.HasValue)
        {
            writer.WriteBoolean("breathing", value.Breathing.Value);
        }
        if (value.Offset is not null)
        {
            writer.WritePropertyName("offset");
            StandingPortraitJsonReader.WriteOffset(writer, value.Offset);
        }
        if (value.Scale.HasValue)
        {
            writer.WriteNumber("scale", value.Scale.Value);
        }
        if (value.FlipX.HasValue)
        {
            writer.WriteBoolean("flipX", value.FlipX.Value);
        }
        writer.WriteEndObject();
    }
}

public sealed class StandingPortraitDefinitionConverter : JsonConverter<StandingPortraitDefinition>
{
    public override StandingPortraitDefinition Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new StandingPortraitDefinition(reader.GetString() ?? string.Empty);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("standingPortrait must be a string or JSON object.");
        }

        string? asset = null;
        StandingPortraitKind? kind = null;
        StandingPortraitSheetDefinition? sheet = null;
        bool? breathing = null;
        IReadOnlyList<double>? offset = null;
        var scale = 1d;
        var flipX = false;
        Dictionary<string, StandingPortraitVariantDefinition>? expressions = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (asset is null)
                {
                    throw new JsonException("standingPortrait requires 'asset'.");
                }

                return new StandingPortraitDefinition(asset, kind, sheet, breathing, offset, scale, flipX, expressions);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in standingPortrait.");
            }

            var name = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON in standingPortrait.");
            }

            switch (name)
            {
                case "asset":
                    asset = reader.TokenType == JsonTokenType.String
                        ? reader.GetString()
                        : throw new JsonException("standingPortrait.asset must be a string.");
                    break;
                case "kind":
                    kind = StandingPortraitJsonReader.ReadKind(ref reader);
                    break;
                case "sheet":
                    sheet = StandingPortraitJsonReader.ReadSheet(ref reader);
                    break;
                case "breathing":
                    breathing = StandingPortraitJsonReader.ReadNullableBoolean(ref reader, "standingPortrait.breathing");
                    break;
                case "offset":
                    offset = StandingPortraitJsonReader.ReadOffset(ref reader);
                    break;
                case "scale":
                    if (reader.TokenType != JsonTokenType.Number)
                    {
                        throw new JsonException("standingPortrait.scale must be a number.");
                    }
                    scale = reader.GetDouble();
                    break;
                case "flipX":
                    if (reader.TokenType is not (JsonTokenType.True or JsonTokenType.False))
                    {
                        throw new JsonException("standingPortrait.flipX must be a boolean.");
                    }
                    flipX = reader.GetBoolean();
                    break;
                case "expressions":
                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        expressions = null;
                        break;
                    }
                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        throw new JsonException("standingPortrait.expressions must be a JSON object.");
                    }
                    expressions = JsonSerializer.Deserialize<Dictionary<string, StandingPortraitVariantDefinition>>(
                        ref reader, options);
                    break;
                default:
                    throw new JsonException($"Unknown property '{name}' in standingPortrait.");
            }
        }

        throw new JsonException("Unterminated JSON object in standingPortrait.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        StandingPortraitDefinition value,
        JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("asset", value.Asset);
        if (value.Kind.HasValue)
        {
            writer.WriteString("kind", value.Kind.Value.ToString());
        }
        if (value.Sheet is not null)
        {
            writer.WritePropertyName("sheet");
            StandingPortraitJsonReader.WriteSheet(writer, value.Sheet);
        }
        if (value.Breathing.HasValue)
        {
            writer.WriteBoolean("breathing", value.Breathing.Value);
        }
        if (value.Offset is not null)
        {
            writer.WritePropertyName("offset");
            StandingPortraitJsonReader.WriteOffset(writer, value.Offset);
        }
        writer.WriteNumber("scale", value.Scale);
        writer.WriteBoolean("flipX", value.FlipX);
        if (value.Expressions is not null)
        {
            writer.WritePropertyName("expressions");
            JsonSerializer.Serialize(writer, value.Expressions, options);
        }
        writer.WriteEndObject();
    }
}
