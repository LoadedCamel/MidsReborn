using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class ProviderProgressionCompiler
{
    public static ProviderProgressionSection Compile(
        StagedProviderGraph graph,
        PlannerRuleSet rules,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics)
    {
        var progressionRecord = graph.Records.SingleOrDefault(record => record.Kind == RecordKind.Progression);
        if (progressionRecord == null)
        {
            diagnostics.Add(Error(provider, "MRBPROG001", "The Omni export has no progression_schedules record."));
            return new ProviderProgressionSection();
        }

        var characterLevels = ReadObjectRows(progressionRecord, "character_levels")
            .Select(row => new CharacterLevelProgression
            {
                Level = Integer(row, "level"),
                PowerPicks = Integer(row, "power_picks"),
                EnhancementSlotPicks = Integer(row, "enhancement_slot_picks"),
                PoolPowerSetUnlocks = Integer(row, "pool_power_set_unlocks"),
                EpicPowerSetUnlocks = Integer(row, "epic_power_set_unlocks")
            })
            .Where(row => row.Level > 0)
            .OrderBy(row => row.Level)
            .ToList();
        var powerOwnedLevels = ReadObjectRows(progressionRecord, "power_owned_levels")
            .Select(row => new PowerOwnedProgression
            {
                Level = Integer(row, "level"),
                FreeEnhancementSlotsOnPower = Integer(row, "free_enhancement_slots_on_power")
            })
            .Where(row => row is { Level: > 0, FreeEnhancementSlotsOnPower: > 0 })
            .OrderBy(row => row.Level)
            .ToList();

        if (characterLevels.Count == 0)
            diagnostics.Add(Error(provider, "MRBPROG002", "The Omni progression schedule contains no valid character levels.", progressionRecord));
        if (powerOwnedLevels.Count == 0)
            diagnostics.Add(Error(provider, "MRBPROG003", "The Omni progression schedule contains no power-owned slot schedule.", progressionRecord));

        var result = new ProviderProgressionSection
        {
            CharacterLevels = characterLevels,
            PowerOwnedLevels = powerOwnedLevels,
            FixedPowerSlotGrants = rules.FixedPowerSlotGrants.ToList()
        };
        ValidateFixedGrants(result, graph, provider, diagnostics);
        result.Canonicalize();
        return result;
    }

    private static void ValidateFixedGrants(
        ProviderProgressionSection progression,
        StagedProviderGraph graph,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics)
    {
        var maxLevel = progression.CharacterLevels.Select(row => row.Level).DefaultIfEmpty(0).Max();
        var duplicateRule = progression.FixedPowerSlotGrants
            .GroupBy(grant => grant.RuleKey, DataKeyComparer.Instance)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateRule != null)
            diagnostics.Add(Error(provider, "MRBPROG004", $"Fixed-slot rule '{duplicateRule.Key}' is duplicated."));

        var duplicateTargetLevel = progression.FixedPowerSlotGrants
            .SelectMany(grant => grant.GrantLevels.Select(level => (grant.TargetPowerKey, Level: level)))
            .GroupBy(item => $"{item.TargetPowerKey}|{item.Level}", StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateTargetLevel != null)
            diagnostics.Add(Error(provider, "MRBPROG005", $"Multiple fixed-slot facts grant the same target and level '{duplicateTargetLevel.Key}'."));

        var initialSlots = progression.PowerOwnedLevels
            .Where(row => row.Level <= 1)
            .Sum(row => row.FreeEnhancementSlotsOnPower);
        foreach (var grant in progression.FixedPowerSlotGrants)
        {
            if (!graph.TryGet(grant.TargetPowerKey, out var target))
            {
                diagnostics.Add(Error(provider, "MRBPROG006", $"Fixed-slot target '{grant.TargetPowerKey}' was not retained.", recordKey: grant.TargetPowerKey));
                continue;
            }

            if (!target.Reachable)
                diagnostics.Add(Error(provider, "MRBPROG007", $"Fixed-slot target '{grant.TargetPowerKey}' is outside playable dependency scope.", target));
            if (!IsSlottable(target))
                diagnostics.Add(Error(provider, "MRBPROG008", $"Fixed-slot target '{grant.TargetPowerKey}' is not slottable.", target));
            if (grant.LevelBasis == GrantLevelBasis.Unknown)
                diagnostics.Add(Error(provider, "MRBPROG009", $"Fixed-slot rule '{grant.RuleKey}' has no level basis.", target));
            if (grant.GrantLevels.Count == 0 || grant.GrantLevels.Any(level => level <= 0 || level > maxLevel))
                diagnostics.Add(Error(provider, "MRBPROG010", $"Fixed-slot rule '{grant.RuleKey}' contains a level outside 1-{maxLevel}.", target));
            if (!grant.GrantLevels.SequenceEqual(grant.GrantLevels.OrderBy(level => level)) || grant.GrantLevels.Distinct().Count() != grant.GrantLevels.Count)
                diagnostics.Add(Error(provider, "MRBPROG011", $"Fixed-slot rule '{grant.RuleKey}' must have sorted unique levels.", target));

            var cap = PositiveInteger(target, "max_boosts") ?? 6;
            var totalFixedForTarget = progression.FixedPowerSlotGrants
                .Where(candidate => DataKeyComparer.Instance.Equals(candidate.TargetPowerKey, grant.TargetPowerKey))
                .Sum(candidate => candidate.GrantLevels.Count);
            if (initialSlots + totalFixedForTarget > cap)
                diagnostics.Add(Error(provider, "MRBPROG012", $"Initial plus fixed slots exceed the {cap}-slot cap for '{grant.TargetPowerKey}'.", target));
        }
    }

    private static bool IsSlottable(PackageRecord record)
    {
        if (record.TryGetProperty("boosts_allowed", out var boosts) && boosts.Kind == DataValueKind.List && boosts.Items.Count > 0) return true;
        return PositiveInteger(record, "max_boosts") > 0;
    }

    private static int? PositiveInteger(PackageRecord record, string propertyName)
    {
        if (!record.TryGetProperty(propertyName, out var value)) return null;
        return value.Kind switch
        {
            DataValueKind.Integer when value.IntegerValue is > 0 and <= int.MaxValue => (int)value.IntegerValue,
            DataValueKind.String when int.TryParse(value.StringValue, out var parsed) && parsed > 0 => parsed,
            _ => null
        };
    }

    private static IEnumerable<DataValue> ReadObjectRows(PackageRecord record, string name)
    {
        if (!record.TryGetProperty(name, out var value) || value.Kind != DataValueKind.List) return [];
        return value.Items.Where(item => item.Kind == DataValueKind.Object);
    }

    private static int Integer(DataValue row, string name)
    {
        var value = row.FindObjectProperty(name);
        return value?.Kind == DataValueKind.Integer && value.IntegerValue is >= int.MinValue and <= int.MaxValue
            ? (int)value.IntegerValue
            : 0;
    }

    private static BuildDiagnostic Error(ProviderId provider, string code, string message, PackageRecord? record = null, string recordKey = "") => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Message = message,
        Provider = provider,
        RecordKey = record?.Key ?? recordKey,
        SourcePath = record?.SourcePath ?? string.Empty,
        PlayableReachable = true
    };
}
