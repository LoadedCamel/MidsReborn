using MidsReborn.Data;
using System.Security.Cryptography;
using System.Text;

namespace MidsReborn.DatabaseBuilder.Core;

public enum BuilderStage
{
    Initializing = 0,
    Discovering = 1,
    Importing = 2,
    ResolvingReferences = 3,
    ApplyingRules = 4,
    SelectingScope = 5,
    Validating = 6,
    Comparing = 7,
    Writing = 8,
    Completed = 9
}

public enum BuilderEventType
{
    RunStarted = 0,
    StageStarted = 1,
    StageCompleted = 2,
    ProgressChanged = 3,
    CountersChanged = 4,
    DiagnosticAdded = 5,
    DependencyClosureUpdated = 6,
    RecordDifferenceBatch = 7,
    PackageValidationStarted = 8,
    PackageValidationCompleted = 9,
    RunCompleted = 10,
    RunCancelled = 11,
    RunFailed = 12,
    RuleDraftCreated = 13,
    RuleDraftApplied = 14
}

public enum BuilderOperation
{
    PackageBuild = 0,
    CatalogAudit = 1,
    Discovery = 2
}

public sealed class BuildRequest
{
    public string SessionId { get; init; } = string.Empty;

    public string ParentSessionId { get; init; } = string.Empty;

    public string Trigger { get; init; } = "Manual";

    public required ProviderId Provider { get; init; }

    public required string SourceDirectory { get; init; }

    public required string OutputPath { get; init; }

    public string? RulesDirectory { get; init; }

    public string? CatalogDirectory { get; init; }

    public string? MetadataDirectory { get; init; }

    /// <summary>
    /// Optional typed override for focused tests. Normal Database Builder workflows load the
    /// provider's strict YAML document from <see cref="MetadataDirectory"/>.
    /// </summary>
    public ProviderDatabaseMetadata? DatabaseMetadata { get; init; }

    public BuilderOperation Operation { get; init; } = BuilderOperation.PackageBuild;

    /// <summary>
    /// Optional maintainer report destination. Package builds do not create a
    /// sidecar in the provider database directory unless explicitly requested.
    /// </summary>
    public string? ReportPath { get; init; }

    /// <summary>
    /// Optional destination for an explicit discovery operation. Discovery
    /// results remain available in BuildResult when no file is requested.
    /// </summary>
    public string? DiscoveryReportPath { get; init; }

    public string? PreviousPackagePath { get; init; }

    /// <summary>
    /// Optional source override for focused tests and maintenance tooling. Normal Homecoming
    /// builds use the builder-owned embedded snapshot.
    /// </summary>
    public ILegacyMapSource? LegacyMapSource { get; init; }

    [Obsolete("Database versions are provider-specific and loaded from ProviderDatabaseMetadata.")]
    public string PackageVersion { get; init; } = string.Empty;

    public string MinimumApplicationVersion { get; init; } = "4.0.0";

    [Obsolete("Wall-clock build timestamps are not database identity. Use ProviderDatabaseMetadata.DatabaseDate.")]
    public string? BuildTimestampUtc { get; init; }

    public bool DevelopmentPackage { get; init; } = true;

    public bool FailOnSourceErrors { get; init; } = true;

    /// <summary>
    /// Strictly compiles the fully serialized temporary archive with the Mids
    /// runtime before a release package may replace its destination.
    /// </summary>
    public IProviderPackageRuntimeVerifier? RuntimeVerifier { get; init; }
}

public sealed class BuildResult
{
    public required string SessionId { get; init; }

    public string ParentSessionId { get; init; } = string.Empty;

    public string Trigger { get; init; } = "Manual";

    public required string RunId { get; init; }

    public required ProviderId Provider { get; init; }

    public required string OutputPath { get; init; }

    public string SourceRevision { get; init; } = string.Empty;

    public int CatalogRevision { get; init; }

    public string CatalogDigest { get; init; } = string.Empty;

    public string RulesDigest { get; init; } = string.Empty;

    public string InputDigest { get; init; } = string.Empty;

    public required BuildCounters Counters { get; init; }

    public required IReadOnlyList<BuildDiagnostic> Diagnostics { get; init; }

    public required IReadOnlyList<RecordDifference> Differences { get; init; }

    public required IReadOnlyList<RuleAuditEntry> RuleAudits { get; init; }

    public BuilderOperation Operation { get; init; }

    public required CatalogCoverageSummary CatalogCoverage { get; init; }

    public required IReadOnlyList<CatalogCoverageRow> CatalogCoverageRows { get; init; }

    public required IReadOnlyList<CatalogCoverageGroup> CatalogCoverageGroups { get; init; }

    public required IReadOnlyList<CatalogAuditEntry> CatalogAudits { get; init; }

    /// <summary>
    /// Lightweight exact power identities captured from the Omni source index used
    /// for this build. The maintainer dashboard uses these rows for reviewed rename
    /// and replacement selection; it never asks a maintainer to type a DataKey.
    /// </summary>
    public IReadOnlyList<ImportedPowerChoice> ImportedPowerChoices { get; init; } = [];

    public string DiscoveryReportPath { get; init; } = string.Empty;

    public required IReadOnlyList<LegacyCompatibilityAuditEntry> LegacyCompatibility { get; init; }

    public ReleaseReadinessSummary ReleaseReadiness { get; init; } = new();

    public IReadOnlyList<ReleaseRequirement> ReleaseRequirements { get; init; } = [];

    public DatabaseOutputSummary DatabaseOutput { get; init; } = new();

    public PackageWriteResult? Package { get; init; }

    public TimeSpan Duration { get; init; }

    public DateTimeOffset StartedAtUtc { get; init; }

    public DateTimeOffset CompletedAtUtc { get; init; }

    public bool Cancelled { get; init; }

    public bool Succeeded => !Cancelled &&
        (Operation != BuilderOperation.PackageBuild || Package is not null) &&
        Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error || d.Waived);
}

public enum DatabaseOutputOperation
{
    Created = 0,
    Updated = 1,
    Unchanged = 2,
    Failed = 3,
    Cancelled = 4
}

public sealed class DatabaseOutputSummary
{
    public DatabaseOutputOperation Operation { get; init; } = DatabaseOutputOperation.Failed;
    public string Path { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public long Size { get; init; }
    public ProviderId Provider { get; init; }
    public string PackageVersion { get; init; } = string.Empty;
    public int Issue { get; init; }
    public ProviderContentUnit ContentUnit { get; init; }
    public int ContentUnitNumber { get; init; }
    public string DatabaseDate { get; init; } = string.Empty;
    public string SourceRevision { get; init; } = string.Empty;
    public int Records { get; init; }
    public int Projections { get; init; }
    public int Added { get; init; }
    public int Changed { get; init; }
    public int Removed { get; init; }
    public bool DevelopmentValidationPassed { get; init; }
}

public enum DashboardRoute
{
    Overview = 0,
    Diagnostics = 1,
    Changes = 2,
    Rules = 3,
    CatalogCoverage = 4,
    DatabaseOutput = 5,
    BuildTranslations = 6
}

public enum ReleaseRequirementOwner
{
    Maintainer = 0,
    CI = 1
}

public sealed class ReleaseRequirement
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public string ResolutionLabel { get; init; } = string.Empty;
    public DashboardRoute ResolutionRoute { get; init; }
    public bool BlockingRelease { get; init; } = true;
    public ReleaseRequirementOwner Owner { get; init; } = ReleaseRequirementOwner.Maintainer;
}

public enum ReleaseGateStatus
{
    Ready = 0,
    Warning = 1,
    Blocked = 2,
    NotVerified = 3,
    NotApplicable = 4
}

public sealed class ReleaseReadinessGate
{
    public ReleaseGateStatus Status { get; init; } = ReleaseGateStatus.NotVerified;
    public int Findings { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool Ready => Status is ReleaseGateStatus.Ready or ReleaseGateStatus.NotApplicable;
}

public sealed class ReleaseReadinessSummary
{
    public ReleaseReadinessGate PlayableData { get; init; } = new();
    public ReleaseReadinessGate SourceQuality { get; init; } = new();
    public ReleaseReadinessGate LegacyCompatibility { get; init; } = new();
    public ReleaseReadinessGate CatalogCoverage { get; init; } = new();
    public ReleaseReadinessGate PackageRuntimeValidation { get; init; } = new();
    public bool ReleaseReady => PlayableData.Ready && SourceQuality.Ready && LegacyCompatibility.Ready &&
                                CatalogCoverage.Ready && PackageRuntimeValidation.Ready;
}

public sealed class CatalogCoverageRow
{
    public ProviderId Provider { get; init; }
    public required string Key { get; init; }
    public RecordKind RecordKind { get; init; }
    public string Category { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ShortHelp { get; init; } = string.Empty;
    public string MechanicsSummary { get; init; } = string.Empty;
    public CatalogCoverageState State { get; init; }
    public CatalogClassificationReason ClassificationReason { get; init; }
    public CatalogDisposition Disposition { get; init; }
    public PlannerSurface Surface { get; init; }
    public CatalogAudience Audience { get; init; } = CatalogAudience.All;
    public string DisplayGroup { get; init; } = string.Empty;
    public int Order { get; init; }
    public string CatalogEntryId { get; init; } = string.Empty;
    public string CatalogFamilyId { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public IReadOnlyList<CatalogEvidence> Evidence { get; init; } = [];
    public IReadOnlyList<string> HeuristicSignals { get; init; } = [];
    public IReadOnlyList<string> Contradictions { get; init; } = [];
    public string DependencyPath { get; init; } = string.Empty;
    public string PlannerCapability { get; init; } = string.Empty;
    public int DependencyCount { get; init; }
    public int ProjectionCount { get; init; }
    public bool Retained { get; init; }
    public RecordVisibility Visibility { get; init; }
    public string SourcePath { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string GroupKey { get; init; } = string.Empty;
    public bool ReleaseBlocking { get; init; }
    public string ReleaseBlockingReason { get; init; } = string.Empty;
}

public sealed class ImportedPowerChoice
{
    public ProviderId Provider { get; init; }
    public string Key { get; init; } = string.Empty;
    public string SourceCategory { get; init; } = string.Empty;
    public string PowersetKey { get; init; } = string.Empty;
    public string PowersetName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string InternalName { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
}

public sealed class ImportedPowerCategory
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int PowersetCount { get; init; }
    public int PowerCount { get; init; }
}

public sealed class CatalogCoverageGroup
{
    public ProviderId Provider { get; init; }
    public string GroupKey { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public IReadOnlyList<string> ItemKeys { get; init; } = [];
    public int CatalogedCount { get; init; }
    public int HistoricalSelectableCount { get; init; }
    public int AutomaticallyPlayableCount { get; init; }
    public int HiddenDependencyCount { get; init; }
    public int LegacyCompatibilityOnlyCount { get; init; }
    public int DiscoveredProviderCandidateCount { get; init; }
    public int DisabledProviderContentCount { get; init; }
    public int InternalCount { get; init; }
    public int PlannerIrrelevantCount { get; init; }
    public int OutsideScopeCount { get; init; }
    public int OrphanCount { get; init; }
    public int UnresolvedCount { get; init; }
    public bool ReleaseBlocking { get; init; }
}

public sealed class CatalogCoverageSummary
{
    public CatalogReviewStatus ReviewStatus { get; init; }
    public int Total { get; init; }
    public int CatalogedSelectable { get; init; }
    public int CatalogedDisplayOnly { get; init; }
    public int CatalogedUnsupported { get; init; }
    public int ReviewedExcluded { get; init; }
    public int HistoricalSelectable { get; init; }
    public int AutomaticallyPlayable { get; init; }
    public int HiddenDependencies { get; init; }
    public int LegacyCompatibilityOnly { get; init; }
    public int DiscoveredProviderCandidates { get; init; }
    public int DisabledProviderContent { get; init; }
    public int ClassifiedInternal { get; init; }
    public int PlannerIrrelevant { get; init; }
    public int OutsidePlayerScope { get; init; }
    public int CatalogOrphans { get; init; }
    public int UnresolvedCandidates { get; init; }
}

public enum CatalogAuditStatus
{
    Applied = 0,
    Orphan = 1,
    IncompleteEvidence = 2,
    Blocked = 3
}

public sealed class CatalogAuditEntry
{
    public ProviderId Provider { get; init; }
    public string CatalogId { get; init; } = string.Empty;
    public string TargetKey { get; init; } = string.Empty;
    public bool FamilyPolicy { get; init; }
    public CatalogDisposition Disposition { get; init; }
    public CatalogAuditStatus Status { get; init; }
    public string Reason { get; init; } = string.Empty;
    public IReadOnlyList<CatalogEvidence> Evidence { get; init; } = [];
    public string CatalogPath { get; init; } = string.Empty;
}

public sealed class LegacyCompatibilityAuditEntry
{
    public ProviderId Provider { get; init; }
    public LegacyRecordKind Kind { get; init; }
    public int? StaticIndex { get; init; }
    public string LegacyName { get; init; } = string.Empty;
    public string LegacyFullName { get; init; } = string.Empty;
    public string OriginalTarget { get; init; } = string.Empty;
    public LegacyResolutionStatus Status { get; init; }
    public LegacyResolutionMethod ResolutionMethod { get; init; }
    public string TargetDataKey { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public int SourceLine { get; init; }
    public string SnapshotHash { get; init; } = string.Empty;
    public LegacyCompatibilityApplicability Applicability { get; init; }
    public string ApplicabilityEvidence { get; init; } = string.Empty;
}

public enum RuleAuditKind
{
    ProviderFact = 0,
    SharedPlannerOverride = 1,
    ProviderPlannerOverride = 2,
    DiagnosticWaiver = 3,
    PlannerStateFamily = 4,
    LegacyPowersetAlias = 5,
    LegacyMappingOverride = 6,
    LegacyBuildTranslation = 7,
    ImportRule = 8,
    TransformRule = 9,
    CompatibilityRule = 10,
    ExclusionRule = 11,
    StaticProjectionRule = 12
}

public enum RuleAuditStatus
{
    Applied = 0,
    SupersededByOmni = 1,
    Unused = 2,
    Blocked = 3,
    Incomplete = 4
}

public sealed class RuleAuditEntry
{
    public required string RuleId { get; init; }

    public RuleAuditKind Kind { get; init; }

    public RuleAuditStatus Status { get; init; }

    public ProviderId Provider { get; init; }

    public string Scope { get; init; } = string.Empty;

    public string TargetKey { get; init; } = string.Empty;

    public string RuleFile { get; init; } = string.Empty;

    public string SourcePath { get; init; } = string.Empty;

    public string ExpectedSourceHash { get; init; } = string.Empty;

    public string Reason { get; init; } = string.Empty;

    public string DiagnosticMessage { get; init; } = string.Empty;

    public string SemanticReference { get; init; } = string.Empty;

    public bool TemporaryFallback { get; init; }

    public IReadOnlyList<string> RecordsChanged { get; init; } = [];

    public int? AffectedRecordCount { get; init; }
}

public sealed class BuildCounters
{
    public int FilesDiscovered { get; set; }

    public int FilesRead { get; set; }

    public int IndexedSourceRecords { get; set; }

    public int MaterializedSourceRecords { get; set; }

    public int Imported { get; set; }

    public int EquivalentDuplicates { get; set; }

    public int ConflictingDuplicates { get; set; }

    public int Added { get; set; }

    public int Changed { get; set; }

    public int Unchanged { get; set; }

    public int Removed { get; set; }

    public int Retained { get; set; }

    public int Pruned { get; set; }

    public int PlayerPowers { get; set; }

    public int HiddenDependencies { get; set; }

    public int PetEntities { get; set; }

    public int ExcludedEntities { get; set; }

    public int Errors { get; set; }

    public int Warnings { get; set; }

    public int Waivers { get; set; }

    public int UnsupportedExpressions { get; set; }

    public int LegacyMappings { get; set; }

    public int ResolvedLegacyMappings { get; set; }

    public int IntentionallyUnmappedLegacyMappings { get; set; }

    public int UnresolvedLegacyMappings { get; set; }

    public int NotApplicableLegacyMappings { get; set; }

    public int AddressableLegacyMappings { get; set; }

    public int PlannerSyntheticLegacyMappings { get; set; }

    public int CompatibilityOnlyRecords { get; set; }

    public BuildCounters Snapshot() => (BuildCounters)MemberwiseClone();
}

public sealed class BuildDiagnostic
{
    public DiagnosticSeverity Severity { get; set; }

    public required string Code { get; init; }

    public required string Message { get; init; }

    public ProviderId Provider { get; init; }

    public string RecordKey { get; set; } = string.Empty;

    public string SourcePath { get; set; } = string.Empty;

    public string SourceField { get; set; } = string.Empty;

    public string RuleId { get; init; } = string.Empty;

    public string ExpectedSourceHash { get; init; } = string.Empty;

    public string ActualSourceHash { get; init; } = string.Empty;

    public string ContentCategory { get; set; } = string.Empty;

    public string DependencyPath { get; set; } = string.Empty;

    public bool PlayableReachable { get; set; }

    public bool Waived { get; set; }

    public string WaiverReason { get; set; } = string.Empty;

    public string SuggestedResolution { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string GroupKey { get; set; } = string.Empty;

    public string Fingerprint { get; set; } = string.Empty;

    public DiagnosticImpactKind Impact { get; set; }
}

public enum DiagnosticImpactKind
{
    UnresolvedSourceAssociation = 0,
    PlayableCalculation = 1,
    PlayablePresentation = 2,
    HiddenDependency = 3,
    OutsideRetainedScope = 4
}

public static class BuildDiagnosticIdentity
{
    public static void Normalize(BuildDiagnostic diagnostic)
    {
        diagnostic.Title = string.IsNullOrWhiteSpace(diagnostic.Title)
            ? CreateTitle(diagnostic)
            : diagnostic.Title.Trim();
        diagnostic.GroupKey = string.IsNullOrWhiteSpace(diagnostic.GroupKey)
            ? diagnostic.Code.Trim()
            : diagnostic.GroupKey.Trim();
        diagnostic.Fingerprint = CreateFingerprint(diagnostic);
    }

    public static string CreateFingerprint(BuildDiagnostic diagnostic)
    {
        var identity = string.Join('\u001f',
            diagnostic.Provider,
            diagnostic.Severity,
            NormalizeText(diagnostic.Code),
            NormalizeText(diagnostic.RecordKey),
            NormalizeText(diagnostic.SourcePath),
            NormalizeText(diagnostic.SourceField),
            NormalizeText(diagnostic.Message));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    }

    private static string CreateTitle(BuildDiagnostic diagnostic)
    {
        var message = diagnostic.Message.Trim();
        if (message.Length == 0) return diagnostic.Code;
        var boundary = message.IndexOfAny(['.', '\r', '\n']);
        var title = boundary > 0 ? message[..boundary] : message;
        return title.Length <= 120 ? title : $"{title[..117]}...";
    }

    private static string NormalizeText(string value) =>
        string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

public sealed class BuilderEvent
{
    public int ProtocolVersion { get; init; } = 1;

    public BuilderEventType Type { get; init; }

    public required string RunId { get; init; }

    public string CorrelationId { get; init; } = string.Empty;

    public ProviderId Provider { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    public BuilderStage? Stage { get; init; }

    public double? Progress { get; init; }

    public string Message { get; init; } = string.Empty;

    public BuildCounters? Counters { get; init; }

    public BuildDiagnostic? Diagnostic { get; init; }

    public IReadOnlyList<RecordDifference>? Differences { get; init; }
}

public enum RecordDifferenceKind
{
    Added = 0,
    Changed = 1,
    Removed = 2,
    Unchanged = 3
}

public sealed record RecordDifference(string Key, RecordKind RecordKind, RecordDifferenceKind Difference, string Summary);

public interface IDatabaseBuildEngine
{
    Task<BuildResult> BuildAsync(
        BuildRequest request,
        IProgress<BuilderEvent>? progress = null,
        CancellationToken cancellationToken = default);
}
