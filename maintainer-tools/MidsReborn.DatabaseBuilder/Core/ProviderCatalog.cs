using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MidsReborn.Data;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Core;

public enum CatalogReviewStatus
{
    Draft = 0,
    Complete = 1
}

public enum CatalogDisposition
{
    None = 0,
    Selectable = 1,
    DisplayOnly = 2,
    Unsupported = 3,
    IntentionallyExcluded = 4,
    DependencyOnly = 5
}

public enum CatalogAudience
{
    All = 0,
    HeroSide = 1,
    VillainSide = 2
}

public enum CatalogEvidenceKind
{
    Unknown = 0,
    ServerSource = 1,
    OfficialProviderDocumentation = 2,
    RecordedLiveVerification = 3,
    HistoricalMhd = 4,
    OldMxd = 5,
    OmniClient = 6,
    MaintainerAnalysis = 7
}

public enum CatalogCoverageState
{
    CatalogedSelectable = 0,
    CatalogedDisplayOnly = 1,
    CatalogedUnsupported = 2,
    ReviewedExcluded = 3,
    HiddenDependency = 4,
    ClassifiedInternal = 5,
    OutsidePlayerScope = 6,
    CatalogOrphan = 7,
    UnresolvedCandidate = 8,
    AutomaticallyPlayable = 9,
    DisabledProviderContent = 10,
    PlannerIrrelevant = 11,
    HistoricalSelectable = 12,
    DiscoveredProviderCandidate = 13,
    LegacyCompatibilityOnly = 14
}

public enum CatalogClassificationReason
{
    None = 0,
    PlayablePlacement = 1,
    CatalogSelection = 2,
    CatalogFamilyPolicy = 3,
    MechanicalDependency = 4,
    DisabledIncarnateBranch = 5,
    IncarnateStructural = 6,
    PlannerIrrelevantReward = 7,
    TestOrDevelopmentRecord = 8,
    Placeholder = 9,
    OutsidePlayerScope = 10,
    UnresolvedPlayerCandidate = 11,
    CatalogOrphan = 12,
    PlannerIrrelevantCostume = 13,
    HistoricalPickerPlacement = 14,
    NotHistoricallySurfaced = 15,
    NewSinceCoverageBaseline = 16,
    LegacyCompatibility = 17
}

public enum IncarnateBranchDisposition
{
    Unspecified = 0,
    Enabled = 1,
    Disabled = 2,
    Structural = 3
}

public sealed class ProviderCatalog
{
    public const int CurrentSchemaVersion = 3;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public ProviderId Provider { get; init; }
    public int CatalogRevision { get; init; }
    public CatalogReview Review { get; init; } = new();
    public IReadOnlyList<ProviderCatalogEntry> Entries { get; init; } = [];
    public IReadOnlyList<ProviderCatalogFamily> Families { get; init; } = [];
    public ProviderIncarnateBranchPolicy IncarnateBranches { get; init; } = new();
    public ProviderAutomaticRoots AutomaticRoots { get; init; } = new();
    public CatalogCoverageBaseline CoverageBaseline { get; init; } = new();
    public string SourcePath { get; init; } = string.Empty;
    public string Digest { get; init; } = string.Empty;

    public bool TryGetEntry(string key, out ProviderCatalogEntry entry)
    {
        entry = Entries.FirstOrDefault(candidate => DataKeyComparer.Instance.Equals(candidate.TargetKey, key))!;
        return entry is not null;
    }

    public ProviderCatalogFamily? FindFamily(string powersetKey) => Families.FirstOrDefault(
        family => DataKeyComparer.Instance.Equals(family.PowersetKey, powersetKey));

    public IncarnateBranchDisposition GetIncarnateBranchDisposition(string powersetKey) =>
        IncarnateBranches.All.FirstOrDefault(branch =>
            DataKeyComparer.Instance.Equals(branch.PowersetKey, powersetKey))?.Disposition ??
        IncarnateBranchDisposition.Unspecified;

    public static ProviderCatalog Load(string? directory, ProviderId provider)
    {
        if (provider == ProviderId.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(provider), "A provider catalog cannot be loaded for Unknown.");
        }

        var path = string.IsNullOrWhiteSpace(directory)
            ? string.Empty
            : Path.Combine(directory, $"{provider.ToString().ToLowerInvariant()}.yaml");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new ProviderCatalog
            {
                Provider = provider,
                CatalogRevision = 1,
                Review = new CatalogReview { Status = CatalogReviewStatus.Draft },
                SourcePath = path,
                Digest = Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant()
            };
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
                .WithDuplicateKeyChecking()
                .Build();
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
            var file = deserializer.Deserialize<ProviderCatalogFile>(reader) ?? new ProviderCatalogFile();
            var baseline = LoadCoverageBaseline(directory!, provider);
            return ValidateAndCreate(file, provider, path, bytes, baseline);
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException($"Provider catalog '{path}' is invalid for {provider}: {ex.Message}", ex);
        }
    }

    private static ProviderCatalog ValidateAndCreate(
        ProviderCatalogFile file,
        ProviderId expectedProvider,
        string path,
        byte[] bytes,
        CatalogCoverageBaseline baseline)
    {
        if (file.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Provider catalog '{path}' uses schema {file.SchemaVersion}; expected {CurrentSchemaVersion}.");
        }

        if (!Enum.TryParse<ProviderId>(file.Provider, true, out var provider) || provider != expectedProvider)
        {
            throw new InvalidDataException($"Provider catalog '{path}' declares '{file.Provider}', expected '{expectedProvider.ToString().ToLowerInvariant()}'.");
        }

        if (file.CatalogRevision <= 0)
        {
            throw new InvalidDataException($"Provider catalog '{path}' requires a positive catalog_revision.");
        }

        var ids = new HashSet<string>(DataKeyComparer.Instance);
        var targets = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var entry in file.Entries)
        {
            ValidateEntry(entry, provider, ids, targets);
        }

        var familyTargets = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var family in file.Families)
        {
            ValidateFamily(family, provider, ids, familyTargets);
        }


        ValidateIncarnateBranches(file.IncarnateBranches, provider);
        ValidateAutomaticRoots(file.AutomaticRoots);

        var historicalResolutionTargets = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var entry in file.Entries.Where(entry => !string.IsNullOrWhiteSpace(entry.HistoricalTargetKey)))
        {
            var historicalKey = DataKey.Parse(entry.HistoricalTargetKey).Value;
            if (!historicalResolutionTargets.Add(historicalKey))
                throw new InvalidDataException($"Historical picker target '{historicalKey}' is resolved by more than one catalog entry.");
            if (entry.Disposition is CatalogDisposition.IntentionallyExcluded or CatalogDisposition.Unsupported)
            {
                if (!DataKeyComparer.Instance.Equals(entry.TargetKey, historicalKey))
                    throw new InvalidDataException($"Historical retirement entry '{entry.Id}' must use the retired historical key as target_key.");
            }
            else if (entry.Disposition is not (CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly) ||
                     DataKeyComparer.Instance.Equals(entry.TargetKey, historicalKey))
            {
                throw new InvalidDataException($"Historical replacement entry '{entry.Id}' must map the old identity to a different selectable or display-only target_key.");
            }
        }

        foreach (var entry in file.Entries)
        {
            var owningPowerset = OwningPowersetKey(entry.TargetKey);
            var branchDisposition = file.IncarnateBranches.GetDisposition(owningPowerset);
            if (branchDisposition is IncarnateBranchDisposition.Disabled or IncarnateBranchDisposition.Structural &&
                entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly)
            {
                throw new InvalidDataException(
                    $"Catalog entry '{entry.Id}' cannot present '{entry.TargetKey}' because its Incarnate branch " +
                    $"'{owningPowerset}' is declared {branchDisposition.ToString().ToLowerInvariant()}.");
            }
        }

        return new ProviderCatalog
        {
            SchemaVersion = file.SchemaVersion,
            Provider = provider,
            CatalogRevision = file.CatalogRevision,
            Review = file.Review,
            Entries = file.Entries.OrderBy(entry => entry.TargetKey, DataKeyComparer.Instance).ToArray(),
            Families = file.Families.OrderBy(family => family.PowersetKey, DataKeyComparer.Instance).ToArray(),
            IncarnateBranches = file.IncarnateBranches.Canonicalize(),
            AutomaticRoots = file.AutomaticRoots.Canonicalize(),
            CoverageBaseline = baseline,
            SourcePath = path,
            Digest = Convert.ToHexString(SHA256.HashData(bytes
                .Concat(baseline.SourceBytes)
                .ToArray())).ToLowerInvariant()
        };
    }

    private static CatalogCoverageBaseline LoadCoverageBaseline(string directory, ProviderId provider)
    {
        var path = Path.Combine(directory, "Baselines", $"{provider.ToString().ToLowerInvariant()}-coverage.json");
        if (!File.Exists(path)) return new CatalogCoverageBaseline { SourcePath = path };
        var bytes = File.ReadAllBytes(path);
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var baseline = JsonSerializer.Deserialize<CatalogCoverageBaseline>(bytes, options) ?? new CatalogCoverageBaseline();
        if (baseline.SchemaVersion != 1 || !baseline.Provider.Equals(provider.ToString().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(baseline.SourceRevision))
        {
            throw new InvalidDataException($"Catalog coverage baseline '{path}' has an invalid schema, provider, or source revision.");
        }
        var keys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var key in baseline.AccountedPowerKeys)
        {
            if (!DataKey.TryParse(key, out var parsed) || !parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) || !keys.Add(parsed.Value))
                throw new InvalidDataException($"Catalog coverage baseline '{path}' contains invalid or duplicate key '{key}'.");
        }
        baseline.AccountedPowerKeys = keys.Order(DataKeyComparer.Instance).ToList();
        baseline.SourcePath = path;
        baseline.SourceBytes = bytes;
        return baseline;
    }

    private static void ValidateIncarnateBranches(ProviderIncarnateBranchPolicy policy, ProviderId provider)
    {
        var targets = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var (branch, disposition) in policy.Enabled.Select(branch => (branch, IncarnateBranchDisposition.Enabled))
                     .Concat(policy.Disabled.Select(branch => (branch, IncarnateBranchDisposition.Disabled)))
                     .Concat(policy.Structural.Select(branch => (branch, IncarnateBranchDisposition.Structural))))
        {
            branch.Disposition = disposition;
            if (!DataKey.TryParse(branch.PowersetKey, out var target) ||
                !target.Kind.Equals("powerset", StringComparison.OrdinalIgnoreCase) ||
                !target.Identity.StartsWith("Incarnate.", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Incarnate branch '{branch.PowersetKey}' in {provider} must be an exact powerset:Incarnate.* key.");
            }
            if (!targets.Add(target.Value))
                throw new InvalidDataException($"Incarnate branch '{branch.PowersetKey}' is declared more than once.");
            if (string.IsNullOrWhiteSpace(branch.Reason) || branch.Evidence.Count == 0)
            {
                throw new InvalidDataException(
                    $"Incarnate branch '{branch.PowersetKey}' requires a disposition, reason, and evidence.");
            }
            ValidateEvidence(branch.PowersetKey, branch.Evidence);
        }
    }

    private static void ValidateAutomaticRoots(ProviderAutomaticRoots roots)
    {
        var seen = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var key in roots.PoolPowersets)
        {
            if (!DataKey.TryParse(key, out var parsed) ||
                !parsed.Kind.Equals("powerset", StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(parsed.Value))
                throw new InvalidDataException($"Automatic pool root '{key}' must be a unique powerset stable key.");
        }

        foreach (var key in roots.InherentPowers)
        {
            if (!DataKey.TryParse(key, out var parsed) ||
                !parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(parsed.Value))
                throw new InvalidDataException($"Automatic Inherent root '{key}' must be a unique power stable key.");
        }
    }

    private static string OwningPowersetKey(string powerKey)
    {
        if (!DataKey.TryParse(powerKey, out var parsed) ||
            !parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        var segments = parsed.Identity.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length < 2 ? string.Empty : new DataKey("powerset", $"{segments[0]}.{segments[1]}").Value;
    }

    private static void ValidateEntry(
        ProviderCatalogEntry entry,
        ProviderId provider,
        ISet<string> ids,
        ISet<string> targets)
    {
        if (!DataKey.TryParse(entry.Id, out var id) || !id.Kind.Equals("catalog", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog entry ID '{entry.Id}' must be a catalog stable key.");
        }
        if (!id.Identity.StartsWith($"{provider.ToString().ToLowerInvariant()}:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' does not belong to {provider}.");
        }
        if (!ids.Add(id.Value)) throw new InvalidDataException($"Duplicate catalog ID '{entry.Id}'.");
        if (!DataKey.TryParse(entry.TargetKey, out var target) || !target.Kind.Equals("power", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog target '{entry.TargetKey}' must be an exact power stable key.");
        }
        if (!targets.Add(target.Value)) throw new InvalidDataException($"Multiple catalog entries target '{entry.TargetKey}'.");
        if (entry.Disposition == CatalogDisposition.None)
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' has invalid disposition '{entry.Disposition}'.");
        }
        if (!string.IsNullOrWhiteSpace(entry.ExpectedSourceHash) &&
            (entry.ExpectedSourceHash.Length != 64 ||
             entry.ExpectedSourceHash.Any(character => !Uri.IsHexDigit(character))))
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' requires a 64-character SHA-256 expected_source_hash.");
        }
        if (!string.IsNullOrWhiteSpace(entry.ExpectedHistoricalSourceHash) &&
            (entry.ExpectedHistoricalSourceHash.Length != 64 ||
             entry.ExpectedHistoricalSourceHash.Any(character => !Uri.IsHexDigit(character)) ||
             string.IsNullOrWhiteSpace(entry.HistoricalTargetKey) ||
             string.IsNullOrWhiteSpace(entry.ExpectedSourceHash)))
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' requires a historical target and both source hashes for an exact grant replacement.");
        }
        var presented = entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly;
        if (presented != (entry.Surface != PlannerSurface.Unspecified))
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' must specify a surface exactly when it is selectable or display-only.");
        }
        if (string.IsNullOrWhiteSpace(entry.Reason) || entry.Evidence.Count == 0)
        {
            throw new InvalidDataException($"Catalog entry '{entry.Id}' requires a reason and evidence.");
        }
        ValidateEvidence(entry.Id, entry.Evidence);
    }

    private static void ValidateFamily(
        ProviderCatalogFamily family,
        ProviderId provider,
        ISet<string> ids,
        ISet<string> targets)
    {
        if (!DataKey.TryParse(family.Id, out var id) || !id.Kind.Equals("family", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog family ID '{family.Id}' must be a family stable key.");
        }
        if (!id.Identity.StartsWith($"{provider.ToString().ToLowerInvariant()}:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog family '{family.Id}' does not belong to {provider}.");
        }
        if (!ids.Add(id.Value)) throw new InvalidDataException($"Duplicate catalog ID '{family.Id}'.");
        if (!DataKey.TryParse(family.PowersetKey, out var target) || !target.Kind.Equals("powerset", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Catalog family target '{family.PowersetKey}' must be an exact powerset stable key.");
        }
        if (!targets.Add(target.Value)) throw new InvalidDataException($"Overlapping catalog family policy for '{family.PowersetKey}'.");
        if (family.Disposition is not (CatalogDisposition.DependencyOnly or CatalogDisposition.IntentionallyExcluded))
        {
            throw new InvalidDataException($"Catalog family '{family.Id}' may only be dependency_only or intentionally_excluded.");
        }
        if (family.RetainHiddenMembers && family.Disposition != CatalogDisposition.DependencyOnly)
        {
            throw new InvalidDataException(
                $"Catalog family '{family.Id}' may retain hidden members only when its disposition is dependency_only.");
        }
        if (string.IsNullOrWhiteSpace(family.Reason) || family.Evidence.Count == 0)
        {
            throw new InvalidDataException($"Catalog family '{family.Id}' requires a reason and evidence.");
        }
        ValidateEvidence(family.Id, family.Evidence);
    }

    private static void ValidateEvidence(string owner, IEnumerable<CatalogEvidence> evidence)
    {
        foreach (var item in evidence)
        {
            if (item.Kind == CatalogEvidenceKind.Unknown || !Enum.IsDefined(item.Kind))
            {
                throw new InvalidDataException($"Catalog evidence on '{owner}' requires an explicit supported kind.");
            }
            if (string.IsNullOrWhiteSpace(item.Reference) || string.IsNullOrWhiteSpace(item.Note))
            {
                throw new InvalidDataException($"Catalog evidence on '{owner}' requires reference and note.");
            }
        }
    }
}

public sealed class CatalogReview
{
    public CatalogReviewStatus Status { get; set; } = CatalogReviewStatus.Draft;
    public string ReviewedSourceRevision { get; set; } = string.Empty;
    public string ReviewedBy { get; set; } = string.Empty;
    public string ReviewedAtUtc { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}

public sealed class ProviderCatalogEntry
{
    public string Id { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public string HistoricalTargetKey { get; set; } = string.Empty;
    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string ExpectedHistoricalSourceHash { get; set; } = string.Empty;
    public CatalogDisposition Disposition { get; set; }
    public PlannerSurface Surface { get; set; }
    public CatalogAudience Audience { get; set; } = CatalogAudience.All;
    public string DisplayGroup { get; set; } = string.Empty;
    public int Order { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<CatalogEvidence> Evidence { get; set; } = [];
}

public sealed class ProviderCatalogFamily
{
    public string Id { get; set; } = string.Empty;
    public string PowersetKey { get; set; } = string.Empty;
    public CatalogDisposition Disposition { get; set; }
    public bool RetainHiddenMembers { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<CatalogEvidence> Evidence { get; set; } = [];
}

public sealed class CatalogEvidence
{
    public CatalogEvidenceKind Kind { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Revision { get; set; } = string.Empty;
    public string Locator { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    [YamlIgnore]
    public bool IsAcquisitionAuthoritative => Kind is CatalogEvidenceKind.ServerSource or
        CatalogEvidenceKind.OfficialProviderDocumentation or CatalogEvidenceKind.RecordedLiveVerification;
}

public sealed class ProviderIncarnateBranchPolicy
{
    public List<ProviderIncarnateBranch> Enabled { get; set; } = [];
    public List<ProviderIncarnateBranch> Disabled { get; set; } = [];
    public List<ProviderIncarnateBranch> Structural { get; set; } = [];

    [YamlIgnore]
    public IEnumerable<ProviderIncarnateBranch> All => Enabled.Concat(Disabled).Concat(Structural);

    internal IncarnateBranchDisposition GetDisposition(string powersetKey) =>
        All.FirstOrDefault(branch => DataKeyComparer.Instance.Equals(branch.PowersetKey, powersetKey))?.Disposition ??
        IncarnateBranchDisposition.Unspecified;

    internal ProviderIncarnateBranchPolicy Canonicalize() => new()
    {
        Enabled = Canonicalize(Enabled, IncarnateBranchDisposition.Enabled),
        Disabled = Canonicalize(Disabled, IncarnateBranchDisposition.Disabled),
        Structural = Canonicalize(Structural, IncarnateBranchDisposition.Structural)
    };

    private static List<ProviderIncarnateBranch> Canonicalize(
        IEnumerable<ProviderIncarnateBranch> source,
        IncarnateBranchDisposition disposition) => source
        .Select(branch =>
        {
            branch.Disposition = disposition;
            return branch;
        })
        .OrderBy(branch => branch.PowersetKey, DataKeyComparer.Instance)
        .ToList();
}

public sealed class ProviderAutomaticRoots
{
    public List<string> PoolPowersets { get; set; } = [];
    public List<string> InherentPowers { get; set; } = [];

    internal ProviderAutomaticRoots Canonicalize() => new()
    {
        PoolPowersets = PoolPowersets.Select(key => DataKey.Parse(key).Value)
            .OrderBy(key => key, DataKeyComparer.Instance).ToList(),
        InherentPowers = InherentPowers.Select(key => DataKey.Parse(key).Value)
            .OrderBy(key => key, DataKeyComparer.Instance).ToList()
    };
}

public sealed class ProviderIncarnateBranch
{
    public string PowersetKey { get; set; } = string.Empty;
    [YamlIgnore]
    public IncarnateBranchDisposition Disposition { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<CatalogEvidence> Evidence { get; set; } = [];
}

public sealed class CatalogCoverageBaseline
{
    public int SchemaVersion { get; set; } = 1;
    public string Provider { get; set; } = string.Empty;
    public string SourceRevision { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public List<string> AccountedPowerKeys { get; set; } = [];
    [JsonIgnore] public string SourcePath { get; set; } = string.Empty;
    [JsonIgnore] public byte[] SourceBytes { get; set; } = [];

    public bool Contains(string key) => AccountedPowerKeys.Contains(key, DataKeyComparer.Instance);
}

internal sealed class ProviderCatalogFile
{
    public int SchemaVersion { get; set; } = ProviderCatalog.CurrentSchemaVersion;
    public string Provider { get; set; } = string.Empty;
    public int CatalogRevision { get; set; }
    public CatalogReview Review { get; set; } = new();
    public List<ProviderCatalogEntry> Entries { get; set; } = [];
    public List<ProviderCatalogFamily> Families { get; set; } = [];
    public ProviderIncarnateBranchPolicy IncarnateBranches { get; set; } = new();
    public ProviderAutomaticRoots AutomaticRoots { get; set; } = new();
}
