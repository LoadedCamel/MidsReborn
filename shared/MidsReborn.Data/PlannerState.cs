using ProtoBuf;

namespace MidsReborn.Data;

public enum PlannerStateSourceKind
{
    Unknown = 0,
    OmniPower = 1,
    PlannerOnly = 2
}

public enum PlannerStatePresentation
{
    Unspecified = 0,
    Toggle = 1,
    ExclusiveToggle = 2,
    StackSelector = 3,
    DisplayOnly = 4
}

public enum PlannerStateVisibilityPredicate
{
    Unspecified = 0,
    Always = 1,
    AnyRequiredPowerset = 2,
    AnyRequiredPower = 3,
    AllRequiredPowers = 4
}

[ProtoContract]
public sealed class PlannerStateFamilyDefinition
{
    [ProtoMember(1)] public string FamilyKey { get; set; } = string.Empty;
    [ProtoMember(2)] public string DisplayName { get; set; } = string.Empty;
    [ProtoMember(3)] public List<string> ControlRuleKeys { get; set; } = [];
    [ProtoMember(4)] public PackageProvenance Provenance { get; set; } = new();
    /// <summary>
    /// Provider-owned controls whose mechanics remain in ordinary power records rather than
    /// in <see cref="PlannerStateSection.Controls"/>.  Staff Fighting Forms are the first
    /// example: Omni owns the toggle and its effects, while Mids owns the companion
    /// Perfection-level controls.
    /// </summary>
    [ProtoMember(5)] public List<string> RequiredImportedControlPowerKeys { get; set; } = [];
    /// <summary>
    /// Static projections compiled from the provider's state-machine powers.  Mids evaluates
    /// these cases against the selected planner controls; it never replays live combat events.
    /// </summary>
    [ProtoMember(6)] public List<PlannerStateResolutionDefinition> Resolutions { get; set; } = [];

    internal void Canonicalize()
    {
        FamilyKey = DataKey.Parse(FamilyKey).Value;
        ControlRuleKeys = ControlRuleKeys
            .Select(key => DataKey.Parse(key).Value)
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToList();
        RequiredImportedControlPowerKeys = RequiredImportedControlPowerKeys
            .Select(key => DataKey.Parse(key).Value)
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToList();
        foreach (var resolution in Resolutions) resolution.Canonicalize();
        Resolutions = Resolutions
            .OrderBy(resolution => resolution.ResolutionKey, DataKeyComparer.Instance)
            .ToList();
    }
}

[ProtoContract]
public sealed class PlannerStateResolutionDefinition
{
    [ProtoMember(1)] public string ResolutionKey { get; set; } = string.Empty;
    [ProtoMember(2)] public List<string> RequiredControlRuleKeys { get; set; } = [];
    [ProtoMember(3)] public List<string> RequiredArchetypeKeys { get; set; } = [];
    [ProtoMember(4)] public List<string> RequiredPowersetKeys { get; set; } = [];
    [ProtoMember(5)] public List<string> PayloadPowerKeys { get; set; } = [];
    [ProtoMember(6)] public List<string> ResolverPowerKeys { get; set; } = [];
    [ProtoMember(7)] public PackageProvenance Provenance { get; set; } = new();

    internal void Canonicalize()
    {
        ResolutionKey = DataKey.Parse(ResolutionKey).Value;
        RequiredControlRuleKeys = CanonicalKeys(RequiredControlRuleKeys);
        RequiredArchetypeKeys = CanonicalKeys(RequiredArchetypeKeys);
        RequiredPowersetKeys = CanonicalKeys(RequiredPowersetKeys);
        PayloadPowerKeys = CanonicalKeys(PayloadPowerKeys);
        ResolverPowerKeys = CanonicalKeys(ResolverPowerKeys);
    }

    private static List<string> CanonicalKeys(IEnumerable<string> keys) => keys
        .Select(key => DataKey.Parse(key).Value)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();
}

[ProtoContract]
public sealed class PlannerStateControlDefinition
{
    [ProtoMember(1)] public string RuleKey { get; set; } = string.Empty;
    [ProtoMember(2)] public string PowerKey { get; set; } = string.Empty;
    [ProtoMember(3)] public PlannerStateSourceKind SourceKind { get; set; }
    [ProtoMember(4)] public PlannerStatePresentation Presentation { get; set; }
    [ProtoMember(5)] public PlannerStateVisibilityPredicate Visibility { get; set; }
    [ProtoMember(6)] public string Mode { get; set; } = string.Empty;
    [ProtoMember(7)] public string MutexGroupKey { get; set; } = string.Empty;
    [ProtoMember(8)] public List<string> RequiredPowersetKeys { get; set; } = [];
    [ProtoMember(9)] public List<string> RequiredPowerKeys { get; set; } = [];
    [ProtoMember(10)] public List<string> PayloadPowerKeys { get; set; } = [];
    [ProtoMember(11)] public PackageProvenance Provenance { get; set; } = new();
    [ProtoMember(12)] public List<string> RequiredArchetypeKeys { get; set; } = [];

    internal void Canonicalize()
    {
        RuleKey = DataKey.Parse(RuleKey).Value;
        PowerKey = DataKey.Parse(PowerKey).Value;
        if (!string.IsNullOrWhiteSpace(MutexGroupKey))
            MutexGroupKey = DataKey.Parse(MutexGroupKey).Value;
        RequiredPowersetKeys = CanonicalKeys(RequiredPowersetKeys);
        RequiredPowerKeys = CanonicalKeys(RequiredPowerKeys);
        PayloadPowerKeys = CanonicalKeys(PayloadPowerKeys);
        RequiredArchetypeKeys = CanonicalKeys(RequiredArchetypeKeys);
    }

    private static List<string> CanonicalKeys(IEnumerable<string> keys) => keys
        .Select(key => DataKey.Parse(key).Value)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();
}

[ProtoContract]
public sealed class PlannerStateSection
{
    [ProtoMember(1)] public List<PlannerStateFamilyDefinition> Families { get; set; } = [];
    [ProtoMember(2)] public List<PlannerStateControlDefinition> Controls { get; set; } = [];
    [ProtoMember(3)] public List<PlannerStatePowerMetadata> Powers { get; set; } = [];

    public void Canonicalize()
    {
        foreach (var family in Families) family.Canonicalize();
        foreach (var control in Controls) control.Canonicalize();
        foreach (var power in Powers) power.Canonicalize();
        Families = Families.OrderBy(family => family.FamilyKey, DataKeyComparer.Instance).ToList();
        Controls = Controls.OrderBy(control => control.RuleKey, DataKeyComparer.Instance).ToList();
        Powers = Powers.OrderBy(power => power.PowerKey, DataKeyComparer.Instance).ToList();
    }
}
