using System.Globalization;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Makes the powerset relationship the single authoritative planner order.  Omni's
/// available_level wins whenever present; local_available_level is only a missing-field
/// fallback.  Source order is retained as the deterministic tie-breaker.
/// </summary>
internal static class RelationalPowerPlacementCompiler
{
    public static void Compile(StagedProviderGraph graph)
    {
        foreach (var powerset in graph.Records.Where(record => record.Kind == RecordKind.Powerset))
        {
            var namesProperty = powerset.Properties.FirstOrDefault(property =>
                property.Name.Equals("power_names", StringComparison.Ordinal));
            if (namesProperty?.Value.Kind == DataValueKind.List)
            {
                namesProperty.Value.Items = namesProperty.Value.Items
                    .Select((value, ordinal) => new PlacementValue(
                        value,
                        ordinal,
                        EffectiveLevel(graph, value.StringOrEmpty())))
                    .OrderBy(item => item.Level)
                    .ThenBy(item => item.Ordinal)
                    .ThenBy(item => item.Value.StringOrEmpty(), StringComparer.OrdinalIgnoreCase)
                    .Select(item => item.Value)
                    .ToList();
            }

            var powersProperty = powerset.Properties.FirstOrDefault(property =>
                property.Name.Equals("powers", StringComparison.Ordinal));
            if (powersProperty?.Value.Kind == DataValueKind.List)
            {
                powersProperty.Value.Items = powersProperty.Value.Items
                    .Select((value, ordinal) => new PlacementValue(
                        value,
                        ordinal,
                        EffectiveLevel(graph, value)))
                    .OrderBy(item => item.Level)
                    .ThenBy(item => item.Ordinal)
                    .ThenBy(item => PowerName(item.Value), StringComparer.OrdinalIgnoreCase)
                    .Select(item => item.Value)
                    .ToList();
            }

            SetProperty(powerset, "relational_power_order", DataValue.From("available_level,source_ordinal,power_key"));
        }
    }

    private static int EffectiveLevel(StagedProviderGraph graph, DataValue placement)
    {
        if (TryLevel(placement.FindObjectProperty("available_level"), out var level))
            return level;
        if (TryLevel(placement.FindObjectProperty("local_available_level"), out level))
            return level;
        return EffectiveLevel(graph, PowerName(placement));
    }

    private static int EffectiveLevel(StagedProviderGraph graph, string powerName)
    {
        if (string.IsNullOrWhiteSpace(powerName))
            return int.MaxValue;
        var key = new DataKey("power", powerName).Value;
        if (!graph.TryGet(key, out var power))
            return int.MaxValue;
        if (TryLevel(Property(power, "available_level"), out var level))
            return level;
        return TryLevel(Property(power, "local_available_level"), out level)
            ? level
            : int.MaxValue;
    }

    private static bool TryLevel(DataValue? value, out int level)
    {
        level = 0;
        if (value is null || value.Kind == DataValueKind.Null)
            return false;
        switch (value.Kind)
        {
            case DataValueKind.Integer:
                level = checked((int)value.IntegerValue);
                return true;
            case DataValueKind.Number:
                level = checked((int)value.NumberValue);
                return true;
            case DataValueKind.String:
                return int.TryParse(value.StringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out level);
            default:
                return false;
        }
    }

    private static string PowerName(DataValue value) =>
        value.Kind == DataValueKind.String
            ? value.StringOrEmpty()
            : value.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;

    private static DataValue? Property(PackageRecord record, string name) => record.Properties
        .FirstOrDefault(property => property.Name.Equals(name, StringComparison.Ordinal))?.Value;

    private static void SetProperty(PackageRecord record, string name, DataValue value)
    {
        var property = record.Properties.FirstOrDefault(item => item.Name.Equals(name, StringComparison.Ordinal));
        if (property == null)
            record.Properties.Add(new DataProperty { Name = name, Value = value });
        else
            property.Value = value;
    }

    private sealed record PlacementValue(DataValue Value, int Ordinal, int Level);
}
