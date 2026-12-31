using System.ComponentModel;
using ProtoBuf;

namespace MidsReborn.Data;

[ProtoContract]
public sealed class PackageRecord
{
    [ProtoMember(1)]
    public string Key { get; set; } = string.Empty;

    [ProtoMember(2)]
    public RecordKind Kind { get; set; }

    [ProtoMember(3)]
    public string InternalName { get; set; } = string.Empty;

    [ProtoMember(4)]
    public string DisplayName { get; set; } = string.Empty;

    [ProtoMember(5)]
    public RecordVisibility Visibility { get; set; }

    [ProtoMember(6)]
    public bool Playable { get; set; }

    [ProtoMember(7)]
    public bool Reachable { get; set; }

    [ProtoMember(8)]
    public bool PlannerOnly { get; set; }

    [ProtoMember(9)]
    public string SourcePath { get; set; } = string.Empty;

    [ProtoMember(10)]
    public string SourceHash { get; set; } = string.Empty;

    [ProtoMember(11)]
    public List<RecordReference> References { get; set; } = [];

    [ProtoMember(12)]
    public List<DataProperty> Properties { get; set; } = [];

    [ProtoMember(13)]
    public List<AdvancedConditionContract> Requirements { get; set; } = [];

    [ProtoMember(14)]
    public List<AdvancedConditionContract> Conditions { get; set; } = [];

    public void Canonicalize()
    {
        Key = DataKey.Parse(Key).Value;
        foreach (var reference in References)
        {
            reference.TargetKey = DataKey.Parse(reference.TargetKey).Value;
        }
        References = References
            .OrderBy(r => r.Relation, StringComparer.Ordinal)
            .ThenBy(r => r.TargetKey, DataKeyComparer.Instance)
            .ToList();
        Properties = Properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        Requirements = Requirements.OrderBy(c => c.Context, StringComparer.Ordinal).ThenBy(c => c.RawExpression, StringComparer.Ordinal).ToList();
        Conditions = Conditions.OrderBy(c => c.Context, StringComparer.Ordinal).ThenBy(c => c.RawExpression, StringComparer.Ordinal).ToList();

        foreach (var property in Properties)
        {
            property.Value.Canonicalize();
        }

        foreach (var condition in Requirements.Concat(Conditions))
        {
            condition.ExpressionTree.Canonicalize();
        }
    }
}

[ProtoContract]
public sealed class RecordReference
{
    [ProtoMember(1)]
    public string Relation { get; set; } = string.Empty;

    [ProtoMember(2)]
    public string TargetKey { get; set; } = string.Empty;

    [ProtoMember(3)]
    [DefaultValue(true)]
    public bool Required { get; set; } = true;
}

[ProtoContract]
public sealed class AdvancedConditionContract
{
    [ProtoMember(1)]
    public string Context { get; set; } = string.Empty;

    [ProtoMember(2)]
    public EvaluationMode EvaluationMode { get; set; }

    [ProtoMember(3)]
    public string RawExpression { get; set; } = string.Empty;

    [ProtoMember(4)]
    public DataValue ExpressionTree { get; set; } = DataValue.Null();

    [ProtoMember(5)]
    public string Explanation { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class PowerProjection
{
    [ProtoMember(1)]
    public string ProjectionKey { get; set; } = string.Empty;

    [ProtoMember(2)]
    public string PowerKey { get; set; } = string.Empty;

    [ProtoMember(3)]
    public string ContainerKey { get; set; } = string.Empty;

    [ProtoMember(4)]
    public string DisplayGroup { get; set; } = string.Empty;

    [ProtoMember(5)]
    public int Order { get; set; }

    [ProtoMember(6)]
    public bool Selectable { get; set; }

    [ProtoMember(7)]
    public PlannerSurface Surface { get; set; }

    [ProtoMember(8)]
    public string CatalogEntryId { get; set; } = string.Empty;

    [ProtoMember(9)]
    public ProjectionAudienceScope AudienceScope { get; set; }

    public void Canonicalize()
    {
        ProjectionKey = DataKey.Parse(ProjectionKey).Value;
        PowerKey = DataKey.Parse(PowerKey).Value;
        if (!string.IsNullOrWhiteSpace(ContainerKey))
        {
            ContainerKey = DataKey.Parse(ContainerKey).Value;
        }

        if (!string.IsNullOrWhiteSpace(CatalogEntryId))
        {
            CatalogEntryId = DataKey.Parse(CatalogEntryId).Value;
        }
    }
}

[ProtoContract]
public sealed class ProviderAlias
{
    [ProtoMember(1)]
    public ProviderId SourceProvider { get; set; }

    [ProtoMember(2)]
    public string SourceKey { get; set; } = string.Empty;

    [ProtoMember(3)]
    public ProviderId TargetProvider { get; set; }

    [ProtoMember(4)]
    public string TargetKey { get; set; } = string.Empty;

    [ProtoMember(5)]
    public string Reason { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class PackageRecordSection
{
    [ProtoMember(1)]
    public RecordKind Kind { get; set; }

    [ProtoMember(2)]
    public List<PackageRecord> Records { get; set; } = [];
}

[ProtoContract]
public sealed class PackagePresentationSection
{
    [ProtoMember(1)]
    public List<PowerProjection> Projections { get; set; } = [];

    [ProtoMember(2)]
    public List<ProviderAlias> Aliases { get; set; } = [];
}
