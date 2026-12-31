using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core;
using MidsReborn.Data;
using System.Collections.ObjectModel;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed class DatabaseSession
{
    private ProviderManifest _manifest = new();

    public required ProviderManifest Manifest
    {
        get => PackageContractCopy.Clone(_manifest);
        init => _manifest = PackageContractCopy.Clone(value);
    }

    private ProviderProgressionSection _progression = new();

    public ProviderProgressionSection Progression
    {
        get => PackageContractCopy.Clone(_progression);
        init => _progression = PackageContractCopy.Clone(value);
    }

    private ProviderRuntimeParametersSection _runtimeParameters = new();

    public ProviderRuntimeParametersSection RuntimeParameters
    {
        get => PackageContractCopy.Clone(_runtimeParameters);
        init => _runtimeParameters = PackageContractCopy.Clone(value);
    }

    internal ProviderRuntimeParametersSection RuntimeParameterContract => _runtimeParameters;

    private PlannerStateSection _plannerStateContract = new();

    // Session contracts are editable package DTOs. Never publish the instance
    // used to initialize an active session or a view handed to the editor.
    public PlannerStateSection PlannerStateContract
    {
        get => PackageContractCopy.Clone(_plannerStateContract);
        init => _plannerStateContract = PackageContractCopy.Clone(value);
    }

    private PlannerInputCatalogSection _plannerInputContracts = new();

    public PlannerInputCatalogSection PlannerInputContracts
    {
        get => PackageContractCopy.Clone(_plannerInputContracts);
        init => _plannerInputContracts = PackageContractCopy.Clone(value);
    }

    private EnhancementCatalogSection _enhancementCatalog = new();

    public EnhancementCatalogSection EnhancementCatalog
    {
        get => PackageContractCopy.Clone(_enhancementCatalog);
        init => _enhancementCatalog = PackageContractCopy.Clone(value);
    }

    internal EnhancementCatalogSection RuntimeEnhancementCatalog => _enhancementCatalog;

    private LegacyCompatibilitySection _legacyCompatibility = new();

    public LegacyCompatibilitySection LegacyCompatibility
    {
        get => PackageContractCopy.Clone(_legacyCompatibility);
        init => _legacyCompatibility = PackageContractCopy.Clone(value);
    }

    internal LegacyCompatibilitySection RuntimeLegacyCompatibility => _legacyCompatibility;

    private IReadOnlyList<ProviderAlias> _aliases = [];

    public IReadOnlyList<ProviderAlias> Aliases
    {
        get => CopyAliases(_aliases);
        init => _aliases = CopyAliases(value);
    }

    internal IReadOnlyList<ProviderAlias> RuntimeAliases => _aliases;

    private IReadOnlyList<PowerProjection> _projections = [];

    public IReadOnlyList<PowerProjection> Projections
    {
        get => CopyProjections(_projections);
        init => _projections = CopyProjections(value);
    }

    private LocalDatabaseEditSection _localEdits = new();

    public LocalDatabaseEditSection LocalEdits
    {
        get => PackageContractCopy.Clone(_localEdits);
        init => _localEdits = PackageContractCopy.Clone(value);
    }

    public required Database RuntimeDatabase { get; init; }

    private ServerData _runtimeServerData = new();

    public ServerData RuntimeServerData
    {
        get => LocalDatabaseSnapshotCodec.CloneServerData(_runtimeServerData);
        init => _runtimeServerData = LocalDatabaseSnapshotCodec.CloneServerData(value);
    }

    internal ServerData RuntimeServerDataForEvaluation => _runtimeServerData;

    private StaticPlannerProfile _staticPlannerProfile = StaticPlannerProfile.CreateMidsDefault();

    public StaticPlannerProfile StaticPlannerProfile
    {
        get => PackageContractCopy.Clone(_staticPlannerProfile);
        init => _staticPlannerProfile = PackageContractCopy.Clone(value);
    }

    internal StaticPlannerProfile RuntimeStaticPlannerProfile => _staticPlannerProfile;

    public RuntimeProjectionCatalog RuntimeProjections { get; init; } = RuntimeProjectionCatalog.Empty;

    public RuntimePlannerStateCatalog RuntimePlannerState { get; init; } = RuntimePlannerStateCatalog.Empty;

    private IReadOnlyList<PackageDiagnostic> _runtimeDiagnostics = [];

    public IReadOnlyList<PackageDiagnostic> RuntimeDiagnostics
    {
        get => CopyDiagnostics(_runtimeDiagnostics);
        init => _runtimeDiagnostics = CopyDiagnostics(value);
    }

    public string RuntimeFingerprint { get; init; } = string.Empty;

    public required string PackagePath { get; init; }

    /// <summary>SHA-256 of the package loaded into this session.</summary>
    public string PackageHash { get; init; } = string.Empty;

    public DatabaseTrustKind TrustKind { get; init; }

    public DatabaseTrustEvaluation TrustEvaluation { get; init; } = DatabaseTrustEvaluation.Unknown;

    public ProviderId Provider => _manifest.Provider;

    public DatabaseIdentity? ResolvedIdentity { get; init; }

    public DatabaseIdentity Identity => ResolvedIdentity ?? DatabaseIdentity.FromManifest(_manifest);

    public string DatabaseId => Identity.DatabaseId;

    public string DisplayName => Identity.DisplayName;

    public string Version => _manifest.PackageVersion;

    private IReadOnlyDictionary<string, PackageRecord> _records =
        new ReadOnlyDictionary<string, PackageRecord>(new Dictionary<string, PackageRecord>(DataKeyComparer.Instance));

    public IReadOnlyDictionary<string, PackageRecord> Records
    {
        get => CopyRecords(_records);
        init => _records = CopyRecords(value);
    }

    internal IReadOnlyDictionary<string, PackageRecord> RuntimeRecords => _records;

    private IReadOnlyDictionary<RecordKind, IReadOnlyDictionary<string, string>> _runtimeNamesByKind =
        new ReadOnlyDictionary<RecordKind, IReadOnlyDictionary<string, string>>(
            new Dictionary<RecordKind, IReadOnlyDictionary<string, string>>());

    public IReadOnlyDictionary<RecordKind, IReadOnlyDictionary<string, string>> RuntimeNamesByKind
    {
        get => _runtimeNamesByKind;
        init => _runtimeNamesByKind = new ReadOnlyDictionary<RecordKind, IReadOnlyDictionary<string, string>>(
            value.ToDictionary(pair => pair.Key, pair => (IReadOnlyDictionary<string, string>)
                new ReadOnlyDictionary<string, string>(
                    new Dictionary<string, string>(pair.Value, DataKeyComparer.Instance))));
    }

    public IReadOnlyDictionary<string, string> RuntimePowerNamesByKey => RuntimeNames(RecordKind.Power);

    public IReadOnlyDictionary<string, string> RuntimePowersetNamesByKey => RuntimeNames(RecordKind.Powerset);

    public IReadOnlyDictionary<string, string> RuntimeArchetypeNamesByKey => RuntimeNames(RecordKind.Archetype);

    public IReadOnlyDictionary<string, string> RuntimeNames(RecordKind kind) =>
        _runtimeNamesByKind.TryGetValue(kind, out var names)
            ? names
            : EmptyRuntimeNames;

    private static IReadOnlyDictionary<string, string> EmptyRuntimeNames { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(DataKeyComparer.Instance));

    private static IReadOnlyDictionary<string, PackageRecord> CopyRecords(
        IReadOnlyDictionary<string, PackageRecord> source)
    {
        var copied = PackageContractCopy.Clone(new PackageRecordSection
        {
            Records = source.Values.ToList()
        }).Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        return new ReadOnlyDictionary<string, PackageRecord>(copied);
    }

    private static IReadOnlyList<ProviderAlias> CopyAliases(IEnumerable<ProviderAlias> source) =>
        Array.AsReadOnly(PackageContractCopy.Clone(new PackagePresentationSection
        {
            Aliases = source.ToList()
        }).Aliases.ToArray());

    private static IReadOnlyList<PowerProjection> CopyProjections(IEnumerable<PowerProjection> source) =>
        Array.AsReadOnly(PackageContractCopy.Clone(new PackagePresentationSection
        {
            Projections = source.ToList()
        }).Projections.ToArray());

    private static IReadOnlyList<PackageDiagnostic> CopyDiagnostics(IEnumerable<PackageDiagnostic> source) =>
        Array.AsReadOnly(source.Select(diagnostic => new PackageDiagnostic
        {
            Severity = diagnostic.Severity,
            Code = diagnostic.Code,
            Message = diagnostic.Message,
            RecordKey = diagnostic.RecordKey,
            SourcePath = diagnostic.SourcePath,
            SourceField = diagnostic.SourceField
        }).ToArray());

    /// <summary>
    /// Creates a short-lived package-shaped view for legacy editor codecs. The active
    /// session never owns the returned object or canonical provider effect trees.
    /// </summary>
    public ProviderPackage CreateRuntimePackageView()
    {
        var records = _records.Values.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        foreach (var kind in _runtimeNamesByKind)
        foreach (var identity in kind.Value)
        {
            if (records.ContainsKey(identity.Key)) continue;
            records.Add(identity.Key, new PackageRecord
            {
                Key = identity.Key,
                Kind = kind.Key,
                InternalName = identity.Value,
                DisplayName = identity.Value,
                Visibility = RecordVisibility.Selectable,
                Reachable = true
            });
        }

        // The editor owns this complete package-shaped copy. Editing any of its
        // contracts must not change the active runtime session.
        return ProviderPackageCloner.Clone(new ProviderPackage
        {
            Manifest = _manifest,
            Progression = _progression,
            RuntimeParameters = _runtimeParameters,
            StaticPlannerProfile = _staticPlannerProfile,
            PlannerState = _plannerStateContract,
            PlannerInputs = _plannerInputContracts,
            EnhancementCatalog = _enhancementCatalog,
            Records = records.Values.ToList(),
            Projections = _projections.ToList(),
            Aliases = _aliases.ToList(),
            LegacyCompatibility = _legacyCompatibility,
            LocalEdits = _localEdits
        });
    }
}

public sealed record DatabaseBuildSnapshot(
    ProviderId Provider,
    string ArchetypeKey,
    IReadOnlyList<string> PowersetKeys,
    IReadOnlyList<string> PowerKeys,
    IReadOnlyList<string> EnhancementKeys,
    int PurchasedSlotsUsed,
    IReadOnlyList<DatabasePowerSlotSnapshot> PowerSlots)
{
    /// <summary>
    /// Stable identities selected under a parent power.  They are tracked separately so a
    /// provider switch cannot report the parent as compatible while silently losing its
    /// selected form/payload powers.
    /// </summary>
    public IReadOnlyList<string> SubPowerKeys { get; init; } = [];
}

public sealed record DatabasePowerSlotSnapshot(
    string PowerKey,
    int AutoBaseSlots,
    int PurchasedSlots,
    int FixedSlots);

public sealed record PreparedDatabaseSwitch(
    DatabaseSession PreviousSession,
    DatabaseSession CandidateSession,
    DatabaseBuildSnapshot SourceBuild,
    DatabaseSwitchPreview Preview) : IDisposable
{
    public AssetSession? PreviousAssets { get; init; }

    public AssetSession? CandidateAssets { get; init; }

    public DatabaseConfigurationSnapshot? PreviousConfiguration { get; init; }

    internal IDisposable? OperationLease;

    internal bool Committed { get; set; }

    public void Dispose()
    {
        if (!Committed) CandidateAssets?.Dispose();
        Interlocked.Exchange(ref OperationLease, null)?.Dispose();
    }
}

public sealed record DatabaseConfigurationSnapshot(
    string? ActiveDatabaseId,
    string? DataPath,
    string? SavePath);

public sealed record DatabaseMappingItem(
    string SourceKey,
    string? TargetKey,
    DatabaseMappingDisposition Disposition,
    string Explanation);

public enum DatabaseMappingDisposition
{
    Exact = 0,
    ExplicitAlias = 1,
    Missing = 2
}

public sealed class DatabaseSwitchPreview
{
    public required DatabaseSession Candidate { get; init; }

    public required DatabaseBuildSnapshot SourceBuild { get; init; }

    public List<DatabaseMappingItem> Archetypes { get; } = [];

    public List<DatabaseMappingItem> Powersets { get; } = [];

    public List<DatabaseMappingItem> Powers { get; } = [];

    public List<DatabaseMappingItem> SubPowers { get; } = [];

    public List<DatabaseMappingItem> Enhancements { get; } = [];

    public IEnumerable<DatabaseMappingItem> AllItems => Archetypes
        .Concat(Powersets)
        .Concat(Powers)
        .Concat(SubPowers)
        .Concat(Enhancements);

    public int ExactCount => AllItems.Count(item => item.Disposition == DatabaseMappingDisposition.Exact);

    public int AliasCount => AllItems.Count(item => item.Disposition == DatabaseMappingDisposition.ExplicitAlias);

    public int MissingCount => AllItems.Count(item => item.Disposition == DatabaseMappingDisposition.Missing);

    public int SourcePurchasedSlotsUsed => SourceBuild.PurchasedSlotsUsed;

    public int PurchasedSlotsConvertedToFixed { get; internal set; }

    public int FixedSlotsConvertedToPurchased { get; internal set; }

    public int FixedSlotsAdded { get; internal set; }

    public int TargetPurchasedSlotBudget { get; internal set; }

    public int ProjectedPurchasedSlotsUsed =>
        Math.Max(0, SourcePurchasedSlotsUsed - PurchasedSlotsConvertedToFixed + FixedSlotsConvertedToPurchased);

    public int PurchasedSlotShortage => Math.Max(0, ProjectedPurchasedSlotsUsed - TargetPurchasedSlotBudget);

    public bool CanPreserveSlotLayout => PurchasedSlotShortage == 0;

    public bool CanTransferCoreBuild => Archetypes.All(item => item.Disposition != DatabaseMappingDisposition.Missing) &&
                                        Powersets.Take(2).All(item => item.Disposition != DatabaseMappingDisposition.Missing);
}
