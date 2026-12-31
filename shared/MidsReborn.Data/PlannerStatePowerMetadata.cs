using ProtoBuf;

namespace MidsReborn.Data;

/// <summary>
/// Planner semantics compiled once from reviewed Builder properties. The generic
/// properties stay with the canonical source record for correction and provenance;
/// the runtime reads this typed projection.
/// </summary>
[ProtoContract]
public sealed class PlannerStatePowerMetadata
{
    [ProtoMember(1)] public string PowerKey { get; set; } = string.Empty;
    [ProtoMember(2)] public string RuntimeBehavior { get; set; } = string.Empty;
    [ProtoMember(3)] public string Grid { get; set; } = string.Empty;
    [ProtoMember(4)] public bool HasVariableEnabled { get; set; }
    [ProtoMember(5)] public bool VariableEnabled { get; set; }
    [ProtoMember(6)] public string VariableName { get; set; } = string.Empty;
    [ProtoMember(7)] public int VariableMinimum { get; set; }
    [ProtoMember(8)] public int VariableMaximum { get; set; }
    [ProtoMember(9)] public int VariableStart { get; set; }
    [ProtoMember(10)] public string VariableSemantic { get; set; } = string.Empty;
    [ProtoMember(11)] public List<string> ConditionAliases { get; set; } = [];
    [ProtoMember(12)] public List<string> VariableSyncTargets { get; set; } = [];
    [ProtoMember(13)] public int ActiveValue { get; set; }
    [ProtoMember(14)] public string ActiveMode { get; set; } = string.Empty;
    [ProtoMember(15)] public string CountSource { get; set; } = string.Empty;
    [ProtoMember(16)] public bool ApplyVariableScaling { get; set; }
    [ProtoMember(17)] public List<string> ImpliedModes { get; set; } = [];
    [ProtoMember(18)] public string LevelShiftBranch { get; set; } = string.Empty;
    [ProtoMember(19)] public int LevelShiftAmount { get; set; }
    [ProtoMember(20)] public string LevelShiftEligibility { get; set; } = string.Empty;
    [ProtoMember(21)] public string InherentBehavior { get; set; } = string.Empty;
    [ProtoMember(22)] public string InherentOwnerArchetypeKey { get; set; } = string.Empty;
    [ProtoMember(23)] public string TeamAdjustmentPowerKey { get; set; } = string.Empty;
    [ProtoMember(24)] public List<string> ForcedByPowerKeys { get; set; } = [];
    [ProtoMember(25)] public bool CatalogExcluded { get; set; }

    internal void Canonicalize()
    {
        PowerKey = DataKey.Parse(PowerKey).Value;
        ConditionAliases = SortedDistinct(ConditionAliases);
        VariableSyncTargets = SortedDistinct(VariableSyncTargets);
        ImpliedModes = SortedDistinct(ImpliedModes);
        ForcedByPowerKeys = ForcedByPowerKeys.Select(key => DataKey.Parse(key).Value)
            .Distinct(DataKeyComparer.Instance).OrderBy(key => key, DataKeyComparer.Instance).ToList();
    }

    private static List<string> SortedDistinct(IEnumerable<string> values) => values
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToList();

    public static List<PlannerStatePowerMetadata> FromReviewedRecords(IEnumerable<PackageRecord> records)
    {
        var result = new List<PlannerStatePowerMetadata>();
        foreach (var record in records)
        {
            if (record.Kind != RecordKind.Power) continue;
            var properties = record.Properties.ToDictionary(property => property.Name, property => property.Value,
                StringComparer.Ordinal);
            if (!properties.Keys.Any(name => name.StartsWith("planner_state_", StringComparison.Ordinal) ||
                                             name is "planner_level_shift" or "planner_inherent_behavior" or
                                                 "planner_inherent_owner_archetype_key" or
                                                 "planner_team_adjustment_power_key") &&
                !(properties.TryGetValue("catalog_disposition", out var disposition) &&
                  disposition.Kind == DataValueKind.String &&
                  disposition.StringValue is "IntentionallyExcluded" or "Unsupported"))
                continue;
            var levelShift = Object("planner_level_shift");
            var metadata = new PlannerStatePowerMetadata
            {
                PowerKey = record.Key,
                RuntimeBehavior = String("planner_state_runtime_behavior"),
                Grid = String("planner_state_grid"),
                HasVariableEnabled = properties.ContainsKey("planner_state_variable_enabled"),
                VariableEnabled = Boolean("planner_state_variable_enabled"),
                VariableName = String("planner_state_variable_name"),
                VariableMinimum = Integer("planner_state_variable_min"),
                VariableMaximum = Integer("planner_state_variable_max"),
                VariableStart = Integer("planner_state_variable_start"),
                VariableSemantic = String("planner_state_variable_semantic"),
                ConditionAliases = StringList("planner_state_condition_aliases"),
                VariableSyncTargets = StringList("planner_state_variable_sync_targets"),
                ActiveValue = Integer("planner_state_active_value"),
                ActiveMode = String("planner_state_active_mode"),
                CountSource = String("planner_state_count_source"),
                ApplyVariableScaling = Boolean("planner_state_apply_variable_scaling"),
                ImpliedModes = StringList("planner_state_implied_modes"),
                LevelShiftBranch = ObjectString(levelShift, "branch"),
                LevelShiftAmount = ObjectInteger(levelShift, "amount"),
                LevelShiftEligibility = ObjectString(levelShift, "eligibility"),
                InherentBehavior = String("planner_inherent_behavior"),
                InherentOwnerArchetypeKey = String("planner_inherent_owner_archetype_key"),
                TeamAdjustmentPowerKey = String("planner_team_adjustment_power_key"),
                ForcedByPowerKeys = StringList("planner_state_forced_by_power_keys"),
                CatalogExcluded = String("catalog_disposition") is "IntentionallyExcluded" or "Unsupported"
            };
            metadata.Canonicalize();
            result.Add(metadata);

            DataValue? Object(string name)
            {
                if (!properties.TryGetValue(name, out var value)) return null;
                if (value.Kind != DataValueKind.Object)
                    throw new InvalidDataException($"Power '{record.Key}' has malformed {name} metadata.");
                return value;
            }

            string String(string name)
            {
                if (!properties.TryGetValue(name, out var value)) return string.Empty;
                if (value.Kind != DataValueKind.String)
                    throw new InvalidDataException($"Power '{record.Key}' has malformed {name} metadata.");
                return value.StringValue;
            }

            bool Boolean(string name)
            {
                if (!properties.TryGetValue(name, out var value)) return false;
                if (value.Kind != DataValueKind.Boolean)
                    throw new InvalidDataException($"Power '{record.Key}' has malformed {name} metadata.");
                return value.BooleanValue;
            }

            int Integer(string name)
            {
                if (!properties.TryGetValue(name, out var value)) return 0;
                if (value.Kind != DataValueKind.Integer || value.IntegerValue is < int.MinValue or > int.MaxValue)
                    throw new InvalidDataException($"Power '{record.Key}' has malformed {name} metadata.");
                return (int)value.IntegerValue;
            }

            List<string> StringList(string name)
            {
                if (!properties.TryGetValue(name, out var value)) return [];
                if (value.Kind != DataValueKind.List || value.Items.Any(item => item.Kind != DataValueKind.String))
                    throw new InvalidDataException($"Power '{record.Key}' has malformed {name} metadata.");
                return value.Items.Select(item => item.StringValue).ToList();
            }
        }
        return result.OrderBy(item => item.PowerKey, DataKeyComparer.Instance).ToList();
    }

    private static string ObjectString(DataValue? value, string name)
    {
        var item = value?.Properties.SingleOrDefault(property => property.Name == name)?.Value;
        if (item is null) return string.Empty;
        if (item.Kind != DataValueKind.String)
            throw new InvalidDataException($"Level-shift {name} has the wrong type.");
        return item.StringValue;
    }

    private static int ObjectInteger(DataValue? value, string name)
    {
        var item = value?.Properties.SingleOrDefault(property => property.Name == name)?.Value;
        if (item is null) return 0;
        if (item.Kind != DataValueKind.Integer || item.IntegerValue is < int.MinValue or > int.MaxValue)
            throw new InvalidDataException($"Level-shift {name} has the wrong type.");
        return (int)item.IntegerValue;
    }
}
