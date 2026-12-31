using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class DataValueExtensions
{
    public static DataValue ToDataValue(this JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => DataValue.Null(),
            JsonValueKind.True => DataValue.From(true),
            JsonValueKind.False => DataValue.From(false),
            JsonValueKind.String => DataValue.From(element.GetString()),
            JsonValueKind.Number when element.TryGetInt64(out var integer) => DataValue.From(integer),
            JsonValueKind.Number => DataValue.From(element.GetDouble()),
            JsonValueKind.Array => DataValue.FromList(element.EnumerateArray().Select(ToDataValue)),
            JsonValueKind.Object => DataValue.FromObject(element.EnumerateObject().Select(p => new DataProperty
            {
                Name = p.Name,
                Value = p.Value.ToDataValue()
            })),
            _ => DataValue.From(element.GetRawText())
        };
    }

    public static bool TryGetProperty(this PackageRecord record, string name, out DataValue value)
    {
        var property = record.Properties.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.Name, name));
        value = property?.Value ?? DataValue.Null();
        return property is not null;
    }

    public static string StringOrEmpty(this DataValue value) => value.Kind switch
    {
        DataValueKind.String => value.StringValue,
        DataValueKind.Integer => value.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DataValueKind.Number => value.NumberValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => string.Empty
    };

    public static IEnumerable<string> EnumerateStrings(this DataValue value)
    {
        if (value.Kind == DataValueKind.String && !string.IsNullOrWhiteSpace(value.StringValue))
        {
            yield return value.StringValue;
        }

        foreach (var item in value.Items)
        {
            foreach (var nested in item.EnumerateStrings())
            {
                yield return nested;
            }
        }

        foreach (var property in value.Properties)
        {
            foreach (var nested in property.Value.EnumerateStrings())
            {
                yield return nested;
            }
        }
    }

    public static DataValue? FindObjectProperty(this DataValue value, string name)
    {
        return value.Properties.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.Name, name))?.Value;
    }

    public static int IntegerOrDefault(this DataValue value, int fallback = 0) => value.Kind switch
    {
        DataValueKind.Integer => checked((int)value.IntegerValue),
        DataValueKind.Number => checked((int)value.NumberValue),
        DataValueKind.String when int.TryParse(value.StringValue, out var parsed) => parsed,
        _ => fallback
    };

    public static double NumberOrDefault(this DataValue value, double fallback = 0d) => value.Kind switch
    {
        DataValueKind.Integer => value.IntegerValue,
        DataValueKind.Number => value.NumberValue,
        DataValueKind.String when double.TryParse(value.StringValue, System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => fallback
    };

    public static bool BooleanOrDefault(this DataValue value, bool fallback = false) => value.Kind switch
    {
        DataValueKind.Boolean => value.BooleanValue,
        DataValueKind.Integer => value.IntegerValue != 0,
        DataValueKind.String when bool.TryParse(value.StringValue, out var parsed) => parsed,
        _ => fallback
    };

    public static IEnumerable<DataValue> EnumerateObjects(this DataValue value) =>
        value.Kind == DataValueKind.List ? value.Items.Where(item => item.Kind == DataValueKind.Object) : [];
}
