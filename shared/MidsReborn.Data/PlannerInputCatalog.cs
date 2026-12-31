using ProtoBuf;

namespace MidsReborn.Data;

/// <summary>
/// The package contract for power-local build-planner choices. Values selected by a player
/// belong to a build entry; this section contains definitions and exact source bindings only.
/// </summary>
[ProtoContract]
public sealed class PlannerInputCatalogSection
{
    [ProtoMember(1)] public List<PowerPlannerInputContract> Powers { get; set; } = [];

    /// <summary>
    /// These properties are a Builder authoring format. The typed section is their single
    /// packaged representation after review and validation.
    /// </summary>
    public static bool HasAuthoredProperties(PackageRecord record) => record.Properties.Any(property =>
        property.Name is "planner_inputs" or "planner_input_bindings");

    public static void RemoveAuthoredProperties(PackageRecord record) => record.Properties.RemoveAll(property =>
        property.Name is "planner_inputs" or "planner_input_bindings");

    public PlannerInputCatalogSection Clone() => PackageSerialization.Clone(this);

    public void Canonicalize()
    {
        foreach (var power in Powers) power.Canonicalize();
        Powers = Powers.OrderBy(power => power.PowerKey, DataKeyComparer.Instance).ToList();
    }

    /// <summary>
    /// Converts reviewed Builder properties at the package boundary. Unknown or malformed
    /// fields fail instead of disappearing from the planner during a rebuild.
    /// </summary>
    public static PlannerInputCatalogSection FromReviewedRecords(IEnumerable<PackageRecord> records)
    {
        var result = new PlannerInputCatalogSection();
        foreach (var record in records)
        {
            var inputs = record.Properties.SingleOrDefault(property => property.Name == "planner_inputs")?.Value;
            var bindings = record.Properties.SingleOrDefault(property => property.Name == "planner_input_bindings")?.Value;
            if (inputs is null && bindings is null) continue;
            if (record.Kind != RecordKind.Power || bindings?.Kind != DataValueKind.List ||
                (inputs is not null && inputs.Kind != DataValueKind.List))
                throw new InvalidDataException($"Power '{record.Key}' has malformed planner input properties.");

            var power = new PowerPlannerInputContract
            {
                PowerKey = record.Key,
                Provenance = new PackageProvenance
                {
                    SourcePath = record.SourcePath,
                    SourceHash = record.SourceHash,
                    SourceField = "planner_inputs/planner_input_bindings",
                    Reason = "Reviewed Builder planner scenario metadata"
                }
            };
            if (inputs is not null)
                foreach (var item in inputs.Items)
                {
                    RequireFields(item, record.Key, "input", ["key", "label", "kind", "owner", "minimum", "maximum", "default", "increment"],
                        ["unit", "shared_limit_group", "shared_limit_maximum", "duration_seconds"]);
                    var owner = String(item, "owner");
                    if (!DataKeyComparer.Instance.Equals(owner, record.Key))
                        throw new InvalidDataException($"Power '{record.Key}' has a planner input owned by '{owner}'.");
                    power.Definitions.Add(new PlannerInputDefinitionContract
                    {
                        Key = String(item, "key"), Label = String(item, "label"), Kind = String(item, "kind"),
                        Minimum = Integer(item, "minimum"), Maximum = Integer(item, "maximum"),
                        DefaultValue = Integer(item, "default"), Increment = Integer(item, "increment"),
                        Unit = String(item, "unit", optional: true),
                        SharedLimitGroup = String(item, "shared_limit_group", optional: true),
                        SharedLimitMaximum = Integer(item, "shared_limit_maximum", optional: true),
                        DurationSeconds = Integer(item, "duration_seconds", optional: true)
                    });
                }
            foreach (var item in bindings.Items)
            {
                RequireFields(item, record.Key, "binding", ["kind", "power_key", "source_selector"],
                    ["input_key", "variable", "grant_count", "minimum", "maximum_exclusive",
                        "granted_power_key", "seconds_per_foe", "prior_input_key", "copy_limit",
                        "target_qualification"]);
                var maximum = Field(item, "maximum_exclusive");
                var targetQualification = String(item, "target_qualification", optional: true) switch
                {
                    "" => PlannerInputTargetQualification.None,
                    "nearby-player-ally" => PlannerInputTargetQualification.NearbyPlayerAlly,
                    "source-assigned-target-rank" => PlannerInputTargetQualification.SourceAssignedTargetRank,
                    _ => throw new InvalidDataException(
                        $"Power '{record.Key}' has an unknown planner target qualification.")
                };
                power.Bindings.Add(new PlannerInputBindingContract
                {
                    InputKey = String(item, "input_key", optional: true),
                    Kind = String(item, "kind"), PowerKey = String(item, "power_key"),
                    SourceSelector = String(item, "source_selector"),
                    Variable = String(item, "variable", optional: true),
                    GrantCount = Integer(item, "grant_count", optional: true),
                    Minimum = Integer(item, "minimum", optional: true),
                    HasMaximumExclusive = maximum is not null,
                    MaximumExclusive = Integer(item, "maximum_exclusive", optional: true),
                    GrantedPowerKey = String(item, "granted_power_key", optional: true),
                    SecondsPerFoe = Number(item, "seconds_per_foe", optional: true),
                    PriorInputKey = String(item, "prior_input_key", optional: true),
                    CopyLimit = Integer(item, "copy_limit", optional: true),
                    TargetQualification = targetQualification
                });
            }
            result.Powers.Add(power);
        }
        result.Canonicalize();
        return result;
    }

    private static void RequireFields(DataValue value, string powerKey, string kind,
        IReadOnlyCollection<string> required, IReadOnlyCollection<string> optional)
    {
        if (value.Kind != DataValueKind.Object ||
            value.Properties.GroupBy(property => property.Name, StringComparer.Ordinal).Any(group => group.Count() != 1) ||
            required.Any(name => Field(value, name) is null) ||
            value.Properties.Any(property => !required.Contains(property.Name) && !optional.Contains(property.Name)))
            throw new InvalidDataException($"Power '{powerKey}' contains an unsupported or incomplete planner {kind}.");
    }

    private static DataValue? Field(DataValue value, string name) =>
        value.Properties.SingleOrDefault(property => property.Name == name)?.Value;

    private static string String(DataValue value, string name, bool optional = false)
    {
        var field = Field(value, name);
        if (field is null && optional) return string.Empty;
        if (field?.Kind != DataValueKind.String)
            throw new InvalidDataException($"Planner field '{name}' must be a string.");
        return field.StringValue;
    }

    private static int Integer(DataValue value, string name, bool optional = false)
    {
        var field = Field(value, name);
        if (field is null && optional) return 0;
        if (field?.Kind != DataValueKind.Integer || field.IntegerValue is < int.MinValue or > int.MaxValue)
            throw new InvalidDataException($"Planner field '{name}' must be a 32-bit integer.");
        return (int)field.IntegerValue;
    }

    private static double Number(DataValue value, string name, bool optional = false)
    {
        var field = Field(value, name);
        if (field is null && optional) return 0;
        var number = field?.Kind switch
        {
            DataValueKind.Integer => field.IntegerValue,
            DataValueKind.Number => field.NumberValue,
            _ => double.NaN
        };
        if (!double.IsFinite(number))
            throw new InvalidDataException($"Planner field '{name}' must be a finite number.");
        return number;
    }
}

[ProtoContract]
public sealed class PowerPlannerInputContract
{
    [ProtoMember(1)] public string PowerKey { get; set; } = string.Empty;
    [ProtoMember(2)] public List<PlannerInputDefinitionContract> Definitions { get; set; } = [];
    [ProtoMember(3)] public List<PlannerInputBindingContract> Bindings { get; set; } = [];
    [ProtoMember(4)] public PackageProvenance Provenance { get; set; } = new();

    internal void Canonicalize()
    {
        PowerKey = DataKey.Parse(PowerKey).Value;
        foreach (var binding in Bindings) binding.Canonicalize();
        // Definition and binding order is authored and also determines slider order in
        // the HUD. Keep it stable while sorting only the outer power index.
    }
}

[ProtoContract]
public sealed class PlannerInputDefinitionContract
{
    [ProtoMember(1)] public string Key { get; set; } = string.Empty;
    [ProtoMember(2)] public string Label { get; set; } = string.Empty;
    [ProtoMember(3)] public string Kind { get; set; } = string.Empty;
    [ProtoMember(4)] public int Minimum { get; set; }
    [ProtoMember(5)] public int Maximum { get; set; }
    [ProtoMember(6)] public int DefaultValue { get; set; }
    [ProtoMember(7)] public int Increment { get; set; }
    [ProtoMember(8)] public string Unit { get; set; } = string.Empty;
    [ProtoMember(9)] public string SharedLimitGroup { get; set; } = string.Empty;
    [ProtoMember(10)] public int SharedLimitMaximum { get; set; }
    [ProtoMember(11)] public int DurationSeconds { get; set; }
}

[ProtoContract]
public sealed class PlannerInputBindingContract
{
    [ProtoMember(1)] public string InputKey { get; set; } = string.Empty;
    [ProtoMember(2)] public string Kind { get; set; } = string.Empty;
    [ProtoMember(3)] public string PowerKey { get; set; } = string.Empty;
    [ProtoMember(4)] public string SourceSelector { get; set; } = string.Empty;
    [ProtoMember(5)] public string Variable { get; set; } = string.Empty;
    [ProtoMember(6)] public int GrantCount { get; set; }
    [ProtoMember(7)] public int Minimum { get; set; }
    [ProtoMember(8)] public int MaximumExclusive { get; set; }
    [ProtoMember(9)] public bool HasMaximumExclusive { get; set; }
    [ProtoMember(10)] public string GrantedPowerKey { get; set; } = string.Empty;
    [ProtoMember(11)] public double SecondsPerFoe { get; set; }
    [ProtoMember(12)] public string PriorInputKey { get; set; } = string.Empty;
    [ProtoMember(13)] public int CopyLimit { get; set; }
    [ProtoMember(14)] public PlannerInputTargetQualification TargetQualification { get; set; }

    internal void Canonicalize()
    {
        PowerKey = DataKey.Parse(PowerKey).Value;
        if (GrantedPowerKey.Length > 0) GrantedPowerKey = DataKey.Parse(GrantedPowerKey).Value;
    }
}

/// <summary>
/// A declared planner assumption satisfying an authored target predicate for a bound effect.
/// It does not change the source power's PvE/PvP applicability or effect recipient.
/// </summary>
public enum PlannerInputTargetQualification
{
    None = 0,
    NearbyPlayerAlly = 1,
    SourceAssignedTargetRank = 2
}
