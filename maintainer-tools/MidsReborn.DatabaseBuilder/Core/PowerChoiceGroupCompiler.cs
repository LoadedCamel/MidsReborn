using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Annotates symmetric negative ownership requirements as a provider-defined choice group.
/// The original requirement expression remains authoritative for selection validation.
/// </summary>
internal static class PowerChoiceGroupCompiler
{
    public static void Compile(StagedProviderGraph graph)
    {
        var powers = graph.Records
            .Where(record => record.Kind == RecordKind.Power)
            .ToDictionary(record => record.Key, DataKeyComparer.Instance);
        foreach (var power in powers.Values)
        {
            var excludedIdentity = SingleExcludedPower(power);
            if (string.IsNullOrWhiteSpace(excludedIdentity))
                continue;
            var excludedKey = new DataKey("power", excludedIdentity).Value;
            if (!powers.TryGetValue(excludedKey, out var excluded))
            {
                continue;
            }
            var reciprocalIdentity = SingleExcludedPower(excluded);
            if (string.IsNullOrWhiteSpace(reciprocalIdentity) ||
                !DataKeyComparer.Instance.Equals(
                    new DataKey("power", reciprocalIdentity).Value,
                    power.Key))
                continue;

            var ordered = new[] { power.Key, excludedKey }
                .OrderBy(key => key, DataKeyComparer.Instance)
                .ToArray();
            var groupKey = new DataKey(
                "power-choice",
                $"{DataKey.Parse(ordered[0]).Identity}|{DataKey.Parse(ordered[1]).Identity}").Value;
            SetProperty(power, groupKey);
            SetProperty(excluded, groupKey);
        }
    }

    private static string SingleExcludedPower(PackageRecord power)
    {
        var requires = power.Properties.FirstOrDefault(property =>
            property.Name.Equals("requires", StringComparison.Ordinal))?.Value.StringOrEmpty().Trim() ?? string.Empty;
        if (!requires.StartsWith('!') || requires.IndexOfAny([' ', '\t', '\r', '\n'], 1) >= 0)
            return string.Empty;
        return requires[1..].Trim();
    }

    private static void SetProperty(PackageRecord power, string groupKey)
    {
        var property = power.Properties.FirstOrDefault(item =>
            item.Name.Equals("power_choice_group", StringComparison.Ordinal));
        if (property == null)
            power.Properties.Add(new DataProperty { Name = "power_choice_group", Value = DataValue.From(groupKey) });
        else
            property.Value = DataValue.From(groupKey);
    }
}
