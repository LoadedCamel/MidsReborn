using System.ComponentModel;
using ProtoBuf;

namespace MidsReborn.Data;

public enum ProviderId
{
    Unknown = 0,
    Homecoming = 1,
    Rebirth = 2,
    Thunderspy = 3
}

public enum RecordKind
{
    Unknown = 0,
    Archetype = 1,
    ClassTable = 2,
    Powerset = 3,
    Power = 4,
    Effect = 5,
    Entity = 6,
    Enhancement = 7,
    EnhancementSet = 8,
    Recipe = 9,
    Salvage = 10,
    Progression = 11,
    CalculationRule = 12,
    Origin = 13,
    EnhancementClass = 14,
    GroupMembership = 15,
    RechargeGroup = 16,
    SetBonus = 17,
    Projection = 18,
    Alias = 19,
    LegacyMap = 20,
    Metadata = 21
}

public enum RecordVisibility
{
    Unspecified = 0,
    Selectable = 1,
    DisplayOnly = 2,
    HiddenDependency = 3,
    Excluded = 4
}

public enum DiagnosticSeverity
{
    Information = 0,
    Warning = 1,
    Error = 2
}

public enum EvaluationMode
{
    Build = 0,
    TargetSimulation = 1,
    ReportOnly = 2,
    Unsupported = 3
}

public enum PlannerSurface
{
    Unspecified = 0,
    NormalPowerset = 1,
    Inherent = 2,
    Accolade = 3,
    Prestige = 4,
    Temporary = 5,
    DayJob = 6,
    Incarnate = 7,
    FormState = 8,
    Pet = 9,
    Class = 10,
    Power = 11
}

public enum ProjectionAudienceScope
{
    Unspecified = 0,
    All = 1,
    HeroSide = 2,
    VillainSide = 3
}

public enum CatalogReviewReadinessStatus
{
    Unknown = 0,
    Draft = 1,
    Complete = 2
}

public enum ProviderContentUnit
{
    Page = 1,
    Volume = 2
}

public enum CustomDatabaseKind
{
    Unspecified = 0,
    PersonalVariant = 1,
    NewServer = 2
}

[ProtoContract]
public sealed class ProviderDatabaseIdentity
{
    [ProtoMember(1)]
    public int Issue { get; set; }

    [ProtoMember(2)]
    public ProviderContentUnit ContentUnit { get; set; }

    [ProtoMember(3)]
    public int ContentUnitNumber { get; set; }

    /// <summary>
    /// The date on which this provider database version was prepared, formatted as yyyy-MM-dd.
    /// This is reviewed release identity, not a wall-clock package-build timestamp.
    /// </summary>
    [ProtoMember(4)]
    public string DatabaseDate { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class ProviderManifest
{
    public const int CurrentSchemaVersion = 11;

    [ProtoMember(1)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [ProtoMember(2)]
    public ProviderId Provider { get; set; }

    [ProtoMember(3)]
    public string PackageVersion { get; set; } = string.Empty;

    [ProtoMember(4)]
    public string SourceRevision { get; set; } = string.Empty;

    [ProtoMember(5)]
    public string MinimumApplicationVersion { get; set; } = string.Empty;

    [ProtoMember(6)]
    public string BuildTimestampUtc { get; set; } = string.Empty;

    [ProtoMember(7)]
    public List<PackageSectionDescriptor> Sections { get; set; } = [];

    [ProtoMember(8)]
    public List<PackageStatistic> Statistics { get; set; } = [];

    [ProtoMember(9)]
    public string PublicKeyId { get; set; } = string.Empty;

    [ProtoMember(10)]
    public string SignatureAlgorithm { get; set; } = string.Empty;

    [ProtoMember(11)]
    public byte[] Signature { get; set; } = [];

    [ProtoMember(12)]
    [DefaultValue(true)]
    public bool DevelopmentPackage { get; set; } = true;

    [ProtoMember(13)]
    public string BuilderVersion { get; set; } = string.Empty;

    [ProtoMember(14)]
    public int CatalogRevision { get; set; }

    [ProtoMember(15)]
    public string CatalogSha256 { get; set; } = string.Empty;

    [ProtoMember(16)]
    public string RulesSha256 { get; set; } = string.Empty;

    [ProtoMember(17)]
    public string InputDigestSha256 { get; set; } = string.Empty;

    [ProtoMember(18)]
    public string RuntimeProfileId { get; set; } = string.Empty;

    [ProtoMember(19)]
    public CatalogReviewReadinessStatus CatalogReviewStatus { get; set; }

    [ProtoMember(20)]
    public int CatalogEntryCount { get; set; }

    [ProtoMember(21)]
    public int CatalogCoverageCount { get; set; }

    [ProtoMember(22)]
    public int CatalogOrphanCount { get; set; }

    [ProtoMember(23)]
    public int CatalogUnresolvedCount { get; set; }

    [ProtoMember(24)]
    public LocalDatabaseMetadata LocalDatabase { get; set; } = new();

    [ProtoMember(25)]
    public ProviderDatabaseIdentity DatabaseIdentity { get; set; } = new();
}

[ProtoContract]
public sealed class LocalDatabaseMetadata
{
    [ProtoMember(1)]
    public bool LocallyModified { get; set; }

    [ProtoMember(2)]
    public string DatabaseId { get; set; } = string.Empty;

    [ProtoMember(3)]
    public string DisplayName { get; set; } = string.Empty;

    [ProtoMember(4)]
    public ProviderId BaseProvider { get; set; }

    [ProtoMember(5)]
    public string BasePackageVersion { get; set; } = string.Empty;

    [ProtoMember(6)]
    public string BasePackageSha256 { get; set; } = string.Empty;

    [ProtoMember(7)]
    public string EditorVersion { get; set; } = string.Empty;

    [ProtoMember(8)]
    public string ModifiedAtUtc { get; set; } = string.Empty;

    [ProtoMember(9)]
    public CustomDatabaseKind Kind { get; set; }

    [ProtoMember(10)]
    public string ParentDatabaseId { get; set; } = string.Empty;

    [ProtoMember(11)]
    public string ParentDisplayName { get; set; } = string.Empty;

    [ProtoMember(12)]
    public string ParentPackageVersion { get; set; } = string.Empty;

    [ProtoMember(13)]
    public string ParentContentSha256 { get; set; } = string.Empty;

    [ProtoMember(14)]
    public string CreatedAtUtc { get; set; } = string.Empty;

    public bool IsCustom => DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase);
}

[ProtoContract]
public sealed class PackageSectionDescriptor
{
    [ProtoMember(1)]
    public string Name { get; set; } = string.Empty;

    [ProtoMember(2)]
    public string EntryPath { get; set; } = string.Empty;

    [ProtoMember(3)]
    public string Sha256 { get; set; } = string.Empty;

    [ProtoMember(4)]
    public int RecordCount { get; set; }

    [ProtoMember(5)]
    public long UncompressedLength { get; set; }
}

[ProtoContract]
public sealed class PackageStatistic
{
    [ProtoMember(1)]
    public string Name { get; set; } = string.Empty;

    [ProtoMember(2)]
    public long Value { get; set; }
}

[ProtoContract]
public sealed class PackageDiagnostic
{
    [ProtoMember(1)]
    public DiagnosticSeverity Severity { get; set; }

    [ProtoMember(2)]
    public string Code { get; set; } = string.Empty;

    [ProtoMember(3)]
    public string Message { get; set; } = string.Empty;

    [ProtoMember(4)]
    public string RecordKey { get; set; } = string.Empty;

    [ProtoMember(5)]
    public string SourcePath { get; set; } = string.Empty;

    [ProtoMember(6)]
    public string SourceField { get; set; } = string.Empty;
}
