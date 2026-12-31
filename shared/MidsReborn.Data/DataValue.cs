using ProtoBuf;

namespace MidsReborn.Data;

public enum DataValueKind
{
    Null = 0,
    Boolean = 1,
    Integer = 2,
    Number = 3,
    String = 4,
    List = 5,
    Object = 6
}

[ProtoContract]
public sealed class DataValue
{
    [ProtoMember(1)]
    public DataValueKind Kind { get; set; }

    [ProtoMember(2)]
    public bool BooleanValue { get; set; }

    [ProtoMember(3)]
    public long IntegerValue { get; set; }

    [ProtoMember(4)]
    public double NumberValue { get; set; }

    [ProtoMember(5)]
    public string StringValue { get; set; } = string.Empty;

    [ProtoMember(6)]
    public List<DataValue> Items { get; set; } = [];

    [ProtoMember(7)]
    public List<DataProperty> Properties { get; set; } = [];

    public static DataValue Null() => new() { Kind = DataValueKind.Null };

    public static DataValue From(bool value) => new() { Kind = DataValueKind.Boolean, BooleanValue = value };

    public static DataValue From(long value) => new() { Kind = DataValueKind.Integer, IntegerValue = value };

    public static DataValue From(double value) => new() { Kind = DataValueKind.Number, NumberValue = value };

    public static DataValue From(string? value) => value is null
        ? Null()
        : new DataValue { Kind = DataValueKind.String, StringValue = value };

    public static DataValue FromList(IEnumerable<DataValue> values) => new()
    {
        Kind = DataValueKind.List,
        Items = values.ToList()
    };

    public static DataValue FromObject(IEnumerable<DataProperty> properties) => new()
    {
        Kind = DataValueKind.Object,
        Properties = properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList()
    };

    public void Canonicalize()
    {
        foreach (var item in Items)
        {
            item.Canonicalize();
        }

        foreach (var property in Properties)
        {
            property.Value.Canonicalize();
        }

        Properties = Properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
    }
}

[ProtoContract]
public sealed class DataProperty
{
    [ProtoMember(1)]
    public string Name { get; set; } = string.Empty;

    [ProtoMember(2)]
    public DataValue Value { get; set; } = DataValue.Null();
}
