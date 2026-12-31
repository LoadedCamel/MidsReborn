namespace MidsReborn.Data;

public sealed class ProviderPackage
{
    public ProviderManifest Manifest { get; set; } = new();

    public ProviderProgressionSection Progression { get; set; } = new();

    public ProviderRuntimeParametersSection RuntimeParameters { get; set; } = new();

    public StaticPlannerProfile StaticPlannerProfile { get; set; } = StaticPlannerProfile.CreateMidsDefault();

    public PlannerStateSection PlannerState { get; set; } = new();

    public PlannerInputCatalogSection PlannerInputs { get; set; } = new();

    public EnhancementCatalogSection EnhancementCatalog { get; set; } = new();

    public List<PackageRecord> Records { get; set; } = [];

    public List<PowerProjection> Projections { get; set; } = [];

    public List<ProviderAlias> Aliases { get; set; } = [];

    public LegacyCompatibilitySection LegacyCompatibility { get; set; } = new();

    public LocalDatabaseEditSection LocalEdits { get; set; } = new();

    public ProviderRuntimeSection Runtime { get; set; } = new();

    public List<PackageAsset> Assets { get; set; } = [];

    public List<PackageDiagnostic> Diagnostics { get; set; } = [];

    public IReadOnlyDictionary<string, PackageRecord> CreateRecordIndex()
    {
        return Records.ToDictionary(r => r.Key, DataKeyComparer.Instance);
    }
}

public sealed class PackageAsset
{
    public string Path { get; set; } = string.Empty;

    public byte[] Content { get; set; } = [];
}

public sealed class PackageValidationResult
{
    public List<PackageDiagnostic> Diagnostics { get; } = [];

    public bool IsValid => Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error);
}

public enum PackageValidationProfile
{
    Development = 0,
    Release = 1
}

public sealed record PackageValidationOptions
{
    public PackageValidationProfile Profile { get; init; } = PackageValidationProfile.Development;

    /// <summary>
    /// Requires the manifest to describe the package sections. This is enabled when reading an
    /// archive and disabled while validating the in-memory package before its sections are built.
    /// </summary>
    public bool RequireManifestInventory { get; init; }

    public static PackageValidationOptions Development { get; } = new();

    /// <summary>A fully validated package ready to cross the release/install boundary.</summary>
    public static PackageValidationOptions Release { get; } = new()
    {
        Profile = PackageValidationProfile.Release
    };

    public static PackageValidationOptions ReleaseCandidate => Release;

    public static PackageValidationOptions RuntimeLoad => Release;
}

public sealed record PackageWriteResult(
    string Path,
    string Sha256,
    long Length,
    ProviderManifest Manifest)
{
    /// <summary>
    /// Present only when the serialized archive passed strict compilation by
    /// the consuming Mids runtime. Development packages intentionally leave
    /// this unset and are therefore structure-validated but not runtime-verified.
    /// </summary>
    public PackageRuntimeVerificationResult? RuntimeVerification { get; init; }
}
