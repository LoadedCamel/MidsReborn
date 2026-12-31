using System.Text.Json;
using System.Text.Json.Serialization;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal static class DashboardProtocol
{
    public const int Version = 6;

    public static JsonSerializerOptions JsonOptions { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

internal sealed class DashboardEnvelope
{
    public int ProtocolVersion { get; init; } = DashboardProtocol.Version;

    public required string Type { get; init; }

    public string RequestId { get; init; } = string.Empty;

    public string RunId { get; init; } = string.Empty;

    public string SessionId { get; init; } = string.Empty;

    public ProviderId? Provider { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    public object? Payload { get; init; }
}

internal sealed class DashboardCommand
{
    public int ProtocolVersion { get; set; }

    public string Type { get; set; } = string.Empty;

    public string RequestId { get; set; } = string.Empty;

    public JsonElement Payload { get; set; }
}

internal enum DashboardOperationKind
{
    Build = 0,
    StructuralCheck = 1,
    RuntimeVerification = 2,
    Signing = 3,
    Launch = 4
}

internal enum DashboardOperationStatus
{
    Running = 0,
    Cancelling = 1,
    Succeeded = 2,
    Failed = 3,
    Cancelled = 4
}

internal enum DashboardProgressMode
{
    None = 0,
    Indeterminate = 1,
    Determinate = 2
}

internal sealed record DashboardOperationState
{
    public required string OperationId { get; init; }
    public required string RequestId { get; init; }
    public required DashboardOperationKind Kind { get; init; }
    public required DashboardOperationStatus Status { get; init; }
    public required string Title { get; init; }
    public required string Stage { get; init; }
    public string Detail { get; init; } = string.Empty;
    public IReadOnlyList<ProviderId> Providers { get; init; } = [];
    public ProviderId? CurrentProvider { get; init; }
    public int ProviderIndex { get; init; }
    public DashboardProgressMode ProgressMode { get; init; }
    public double? Progress { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
    public bool CanCancel { get; init; }
}

internal class WorkspaceRequest
{
    public BuilderWorkspaceMode WorkspaceMode { get; set; }

    public string MidsProjectPath { get; set; } = string.Empty;

    public string MidsExecutablePath { get; set; } = string.Empty;

    public string SessionId { get; set; } = string.Empty;

    public string ParentSessionId { get; set; } = string.Empty;

    public string Trigger { get; set; } = "Manual";

    public string SourceRoot { get; set; } = string.Empty;

    public string OutputDirectory { get; set; } = string.Empty;

    public string RulesDirectory { get; set; } = string.Empty;

    public string CatalogDirectory { get; set; } = string.Empty;

    public string MetadataDirectory { get; set; } = string.Empty;

    public string ConfigurationOrigin { get; set; } = string.Empty;

    public List<ProviderId> Providers { get; set; } = [];

    public bool SeedHomecomingFrom38 { get; set; }
}

internal sealed class ReleaseBuildRequest : WorkspaceRequest
{
    public DatabaseBuildOperation Operation { get; set; } = DatabaseBuildOperation.SignCurrent;
}

internal sealed class BrowsePathRequest
{
    public string Field { get; set; } = string.Empty;

    public string CurrentPath { get; set; } = string.Empty;
}

internal sealed class WorkspaceValidationResult
{
    public bool IsValid { get; set; }
    public Dictionary<string, WorkspaceFieldValidation> Fields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class WorkspaceFieldValidation
{
    public string Status { get; set; } = "Invalid";
    public string Message { get; set; } = string.Empty;
    public bool Blocking { get; set; } = true;
}

internal sealed class ProviderDatabaseIdentityRequest
{
    public ProviderId Provider { get; set; }
    public string MetadataDirectory { get; set; } = string.Empty;
    public int Issue { get; set; }
    public ProviderContentUnit ContentUnit { get; set; }
    public int ContentUnitNumber { get; set; }
    public string ExpectedVersion { get; set; } = string.Empty;
    public string ExpectedDate { get; set; } = string.Empty;
}

internal sealed class ProviderDatabaseIdentityState
{
    public ProviderId Provider { get; set; }
    public int Issue { get; set; }
    public ProviderContentUnit? ContentUnit { get; set; }
    public int ContentUnitNumber { get; set; }
    public string DatabaseVersion { get; set; } = string.Empty;
    public string DatabaseDate { get; set; } = string.Empty;
    public string ProposedVersion { get; set; } = string.Empty;
    public string ProposedDate { get; set; } = string.Empty;
    public bool IsComplete { get; set; }
    public string ValidationMessage { get; set; } = string.Empty;
}

internal sealed class DiagnosticsRequest
{
    public List<string> RunIds { get; set; } = [];

    public ProviderId? Provider { get; set; }

    public List<DiagnosticSeverity> Severities { get; set; } = [];

    public string Code { get; set; } = string.Empty;

    public string ContentCategory { get; set; } = string.Empty;

    public string RecordType { get; set; } = string.Empty;

    public bool? PlayableReachable { get; set; }

    public string Search { get; set; } = string.Empty;

    public bool? Waived { get; set; }

    public bool OnlyNew { get; set; }

    public bool Grouped { get; set; } = true;

    public string GroupId { get; set; } = string.Empty;

    public int Offset { get; set; }

    public int Limit { get; set; } = 200;
}

internal sealed class CatalogCoverageRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId? Provider { get; set; }
    public string GroupKey { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public CatalogCoverageState? State { get; set; }
    public bool? ReleaseBlocking { get; set; }
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}

internal sealed class ImportedPowerRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId? Provider { get; set; }
    public string SourceCategory { get; set; } = string.Empty;
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 500;
}

internal sealed class CatalogDecisionRequest
{
    public string RunId { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public string HistoricalTargetKey { get; set; } = string.Empty;
    public string GroupKey { get; set; } = string.Empty;
    public bool ItemOverride { get; set; }
    public CatalogDisposition Disposition { get; set; }
    public PlannerSurface Surface { get; set; }
    public CatalogAudience Audience { get; set; } = CatalogAudience.All;
    public string DisplayGroup { get; set; } = string.Empty;
    public int Order { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<CatalogEvidence> Evidence { get; set; } = [];
}

internal sealed class CatalogDecisionBatchRequest
{
    public string RunId { get; set; } = string.Empty;
    public string GroupKey { get; set; } = string.Empty;
    public List<CatalogDecisionRequest> Decisions { get; set; } = [];
}

internal sealed class CatalogAuditRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId? Provider { get; set; }
    public CatalogAuditStatus? Status { get; set; }
    public CatalogDisposition? Disposition { get; set; }
    public bool? FamilyPolicy { get; set; }
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}

internal sealed class LegacyCompatibilityRequest
{
    public string RunId { get; set; } = string.Empty;
    public LegacyResolutionStatus? Status { get; set; }
    public LegacyRecordKind? Kind { get; set; }
    public LegacyResolutionMethod? Method { get; set; }
    public LegacyCompatibilityApplicability? Applicability { get; set; }
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}

internal sealed class RunSelectionRequest
{
    public List<string> RunIds { get; set; } = [];
}

internal sealed class SessionRequest
{
    public string SessionId { get; set; } = string.Empty;
}

internal sealed class DiagnosticDetailRequest
{
    public string RunId { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
}

internal sealed class DifferenceRequest
{
    public List<string> RunIds { get; set; } = [];
    public ProviderId? Provider { get; set; }
    public RecordDifferenceKind? Difference { get; set; }
    // Keep UI filter text out of enum deserialization. Empty/"All" means no
    // filter; recognized enum names are parsed by the host after deserialization.
    public string RecordKind { get; set; } = string.Empty;
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}

internal sealed class RuleAuditRequest
{
    public List<string> RunIds { get; set; } = [];
    public ProviderId? Provider { get; set; }
    public RuleAuditKind? Kind { get; set; }
    public RuleAuditStatus? Status { get; set; }
    public bool? TemporaryFallback { get; set; }
    public string Search { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}

internal sealed class LocalDatabaseInstallRequest
{
    public string RunId { get; set; } = string.Empty;
    public ProviderId Provider { get; set; }
}

internal sealed class DashboardCommandError
{
    public string Code { get; init; } = string.Empty;
    public string CommandType { get; init; } = string.Empty;
    public string RequestId { get; init; } = string.Empty;
    public string UserMessage { get; init; } = string.Empty;
    public string TechnicalMessage { get; init; } = string.Empty;
    public string LogPath { get; init; } = string.Empty;
}
