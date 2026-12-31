namespace MidsReborn.Data;

/// <summary>
/// Describes why a relationship exists in the provider graph.  This contract lives in
/// the package assembly so import, package validation, and runtime inspection all use
/// the same allow-list rather than maintaining subtly different string tables.
/// </summary>
public enum RelationRole
{
    Placement = 0,
    Containment = 1,
    Mechanical = 2,
    Membership = 3,
    Crafting = 4,
    Compatibility = 5
}

public enum RetainedTargetVisibility
{
    Preserve = 0,
    SelectablePlacement = 1,
    Hidden = 2,
    DisplayOnly = 3
}

public sealed record RelationPolicy(
    string Name,
    RecordKind SourceKind,
    RecordKind TargetKind,
    RelationRole Role,
    bool Required,
    bool Traverse,
    RetainedTargetVisibility TargetVisibility);

/// <summary>
/// The complete relationship vocabulary accepted in an .mrbdb package.
/// A relation name is meaningful only for the registered source kind.
/// </summary>
public static class RelationPolicyRegistry
{
    private static readonly IReadOnlyDictionary<string, RelationPolicy> PoliciesByIdentity =
        new RelationPolicy[]
        {
            new("archetype-powerset", RecordKind.Archetype, RecordKind.Powerset, RelationRole.Placement, true, true, RetainedTargetVisibility.SelectablePlacement),
            new("archetype-power-category", RecordKind.Archetype, RecordKind.Metadata, RelationRole.Placement, true, true, RetainedTargetVisibility.SelectablePlacement),
            new("archetype-class-table", RecordKind.Archetype, RecordKind.ClassTable, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("entity-class-table", RecordKind.Entity, RecordKind.ClassTable, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            // A retained pet's full class vectors live in archetypes/, while its
            // villain_classes/ table contains modifier tables. Keep both.
            new("entity-archetype", RecordKind.Entity, RecordKind.Archetype, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("power-category-powerset", RecordKind.Metadata, RecordKind.Powerset, RelationRole.Placement, true, true, RetainedTargetVisibility.SelectablePlacement),
            new("powerset-power", RecordKind.Powerset, RecordKind.Power, RelationRole.Placement, true, true, RetainedTargetVisibility.SelectablePlacement),
            new("powerset", RecordKind.Power, RecordKind.Powerset, RelationRole.Containment, false, false, RetainedTargetVisibility.Hidden),
            new("redirect", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("chain-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("granted-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("grant-boosted-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("revoked-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("executed-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("planner-state-resolution", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("summon-power-override", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("summon-powerset-override", RecordKind.Power, RecordKind.Powerset, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("summon-category-constraint", RecordKind.Power, RecordKind.Metadata, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("effect-filter-power", RecordKind.Power, RecordKind.Power, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("effect-power-payload", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("effect-filter-powerset", RecordKind.Power, RecordKind.Powerset, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("effect-filter-category", RecordKind.Power, RecordKind.Metadata, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("expression-power", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("planner-state-payload", RecordKind.Power, RecordKind.Power, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("summon-entity", RecordKind.Power, RecordKind.Entity, RelationRole.Mechanical, true, true, RetainedTargetVisibility.Hidden),
            new("entity-power", RecordKind.Entity, RecordKind.Power, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("entity-powerset", RecordKind.Entity, RecordKind.Powerset, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("enhancement-power", RecordKind.Enhancement, RecordKind.Power, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("set-bonus-power", RecordKind.EnhancementSet, RecordKind.Power, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("set-bonus-power", RecordKind.SetBonus, RecordKind.Power, RelationRole.Mechanical, false, true, RetainedTargetVisibility.Hidden),
            new("mutex-group", RecordKind.Power, RecordKind.GroupMembership, RelationRole.Membership, false, true, RetainedTargetVisibility.Hidden),
            new("recharge-group", RecordKind.Power, RecordKind.RechargeGroup, RelationRole.Membership, false, true, RetainedTargetVisibility.Hidden),
            new("membership-member", RecordKind.GroupMembership, RecordKind.Power, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("recharge-member", RecordKind.RechargeGroup, RecordKind.Power, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("enhancement-set", RecordKind.Enhancement, RecordKind.EnhancementSet, RelationRole.Crafting, false, true, RetainedTargetVisibility.DisplayOnly),
            new("enhancement-recipe", RecordKind.Enhancement, RecordKind.Recipe, RelationRole.Crafting, false, true, RetainedTargetVisibility.DisplayOnly),
            new("set-enhancement", RecordKind.EnhancementSet, RecordKind.Enhancement, RelationRole.Crafting, false, true, RetainedTargetVisibility.DisplayOnly),
            new("enhancement-set-bonus", RecordKind.EnhancementSet, RecordKind.SetBonus, RelationRole.Crafting, false, true, RetainedTargetVisibility.DisplayOnly),
            new("slotting-power", RecordKind.EnhancementSet, RecordKind.Power, RelationRole.Membership, false, false, RetainedTargetVisibility.Preserve),
            new("recipe-output", RecordKind.Recipe, RecordKind.Enhancement, RelationRole.Crafting, false, false, RetainedTargetVisibility.Preserve),
            new("recipe-power", RecordKind.Recipe, RecordKind.Power, RelationRole.Crafting, false, true, RetainedTargetVisibility.Hidden),
            new("recipe-salvage", RecordKind.Recipe, RecordKind.Salvage, RelationRole.Crafting, false, true, RetainedTargetVisibility.DisplayOnly)
        }
        .GroupBy(policy => Format(policy.Name, policy.SourceKind), StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<RelationPolicy> All { get; } = PoliciesByIdentity.Values
        .OrderBy(policy => policy.SourceKind)
        .ThenBy(policy => policy.Name, StringComparer.Ordinal)
        .ToArray();

    public static RelationPolicy Get(string name, RecordKind sourceKind)
    {
        if (TryGet(name, sourceKind, out var policy)) return policy;
        throw new InvalidDataException($"No relation policy is registered for '{name}' from {sourceKind}.");
    }

    public static bool TryGet(string name, RecordKind sourceKind, out RelationPolicy policy) =>
        PoliciesByIdentity.TryGetValue(Format(name, sourceKind), out policy!);

    private static string Format(string name, RecordKind sourceKind) => $"{(int)sourceKind}:{name}";
}

public sealed record ProjectionContainerPolicy(
    PlannerSurface Surface,
    bool ContainerRequired,
    IReadOnlySet<RecordKind> AllowedContainerKinds);

public static class ProjectionContainerPolicyRegistry
{
    private static readonly IReadOnlyDictionary<PlannerSurface, ProjectionContainerPolicy> Policies =
        new ProjectionContainerPolicy[]
        {
            Powerset(PlannerSurface.NormalPowerset),
            Powerset(PlannerSurface.Inherent),
            Powerset(PlannerSurface.Accolade),
            Powerset(PlannerSurface.Prestige),
            Powerset(PlannerSurface.Temporary),
            Powerset(PlannerSurface.DayJob),
            Powerset(PlannerSurface.Incarnate),
            Powerset(PlannerSurface.FormState),
            new(PlannerSurface.Pet, true, new HashSet<RecordKind> { RecordKind.Powerset, RecordKind.Entity }),
            new(PlannerSurface.Class, true, new HashSet<RecordKind> { RecordKind.Archetype }),
            new(PlannerSurface.Power, true, new HashSet<RecordKind> { RecordKind.Power, RecordKind.Powerset })
        }.ToDictionary(policy => policy.Surface);

    public static bool TryGet(PlannerSurface surface, out ProjectionContainerPolicy policy) =>
        Policies.TryGetValue(surface, out policy!);

    private static ProjectionContainerPolicy Powerset(PlannerSurface surface) =>
        new(surface, true, new HashSet<RecordKind> { RecordKind.Powerset });
}
