using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.Core.Model;

[JsonConverter(typeof(EquipmentSlotConverter))]
public readonly record struct EquipmentSlotType : IComparable<EquipmentSlotType>
{
    public string Id { get; }
    public EquipmentSlotType(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id != id.Trim() || id.Any(char.IsControl))
            throw new ArgumentException("Invalid equipment slot ID.", nameof(id));
        Id = id;
    }

    public static readonly EquipmentSlotType Weapon = new("weapon");
    public static readonly EquipmentSlotType Armor = new("armor");
    public static readonly EquipmentSlotType Accessory = new("accessory");
    public static readonly EquipmentSlotType Book = new("book");
    public static readonly EquipmentSlotType Title = new("title");
    private static readonly EquipmentSlotType[] OriginalOrder = [Weapon, Armor, Accessory, Book, Title];
    private int Order => Array.IndexOf(OriginalOrder, this) is >= 0 and var index ? index : int.MaxValue;
    public int CompareTo(EquipmentSlotType other) => Order != other.Order
        ? Order.CompareTo(other.Order) : string.CompareOrdinal(Id, other.Id);
    public override string ToString() => Order == int.MaxValue ? Id : char.ToUpperInvariant(Id[0]) + Id[1..];
}

public sealed class EquipmentSlotConverter : JsonConverter<EquipmentSlotType>
{
    private static EquipmentSlotType Parse(ref Utf8JsonReader reader)
    {
        try { return new(reader.GetString()!); }
        catch (ArgumentException e) { throw new JsonException("Invalid equipment slot.", e); }
    }

    public override EquipmentSlotType Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        Parse(ref reader);
    public override EquipmentSlotType ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        Parse(ref reader);
    public override void Write(Utf8JsonWriter writer, EquipmentSlotType value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Id ?? throw new JsonException("Missing equipment slot."));
    public override void WriteAsPropertyName(Utf8JsonWriter writer, EquipmentSlotType value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.Id ?? throw new JsonException("Missing equipment slot."));
}

public sealed record EquipmentSlotDefinition(EquipmentSlotType Id, string Name, bool Optional = false, bool Refinable = false);
