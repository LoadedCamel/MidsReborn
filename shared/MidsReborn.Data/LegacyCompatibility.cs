using ProtoBuf;
using System.Security.Cryptography;
using System.Text;

namespace MidsReborn.Data;

public enum LegacyRecordKind
{
    Unknown = 0,
    Power = 1,
    Enhancement = 2,
    EnhancementSet = 3
}

public enum LegacyResolutionStatus
{
    Unresolved = 0,
    Resolved = 1,
    IntentionallyUnmapped = 2,
    NotApplicable = 3
}

public enum LegacyCompatibilityApplicability
{
    Unknown = 0,
    BuildSerialized = 1,
    PlannerSynthetic = 2,
    DependencyOnlyNotSerialized = 3,
    BuildReferenceTranslation = 4
}

public enum LegacyResolutionMethod
{
    None = 0,
    ReviewedOverride = 1,
    ExactStableKey = 2,
    ExactLegacyFullName = 3,
    ReviewedProviderAlias = 4,
    ExactCanonicalIdentity = 5,
    PlannerIrrelevantOmission = 6,
    ProviderBuildTranslation = 7,
    ExactSourceIdentityOutsidePlannerScope = 8,
    HistoricalEpochLookup = 9
}

[ProtoContract]
public sealed class LegacyCompatibilityEntry
{
    [ProtoMember(1)] public LegacyRecordKind Kind { get; set; }
    [ProtoMember(2)] public int? StaticIndex { get; set; }
    [ProtoMember(3)] public string LegacyName { get; set; } = string.Empty;
    [ProtoMember(4)] public string LegacyFullName { get; set; } = string.Empty;
    [ProtoMember(5)] public LegacyResolutionStatus Status { get; set; }
    [ProtoMember(6)] public string TargetDataKey { get; set; } = string.Empty;
    [ProtoMember(7)] public string Reason { get; set; } = string.Empty;
    [ProtoMember(8)] public PackageProvenance Provenance { get; set; } = new();
    [ProtoMember(9)] public int SourceLine { get; set; }
    [ProtoMember(10)] public string OriginalTarget { get; set; } = string.Empty;
    [ProtoMember(11)] public LegacyResolutionMethod ResolutionMethod { get; set; }
    [ProtoMember(12)] public LegacyCompatibilityApplicability Applicability { get; set; }
    [ProtoMember(13)] public string ApplicabilityEvidence { get; set; } = string.Empty;

    public string Identity => $"{Kind}|{StaticIndex?.ToString() ?? string.Empty}|{LegacyName}|{LegacyFullName}";
}

[ProtoContract]
public sealed class LegacyCompatibilitySection
{
    [ProtoMember(1)] public List<LegacyCompatibilityEntry> Entries { get; set; } = [];
    // Member 2 remains readable for early schema-5 development packages and unit
    // fixtures. Production builder output uses the compact gzip payload below so
    // normal package loading does not allocate every historical identity.
    [ProtoMember(2)] public List<HistoricalDatabaseEpoch> HistoricalEpochs { get; set; } = [];
    [ProtoMember(3)] public byte[] HistoricalEpochBundleGzip { get; set; } = [];
    // Scoped rules are resolved with historical source evidence at build load time;
    // they must never be flattened into the unversioned Entries lookup.
    [ProtoMember(4)] public ScopedBuildTranslationSection ScopedTranslations { get; set; } = new();

    [ProtoIgnore] private HistoricalEpochBundleData? _decodedHistoricalBundle;

    public HistoricalEpochBundleData GetHistoricalEpochBundle()
    {
        if (HistoricalEpochBundleGzip.Length > 0)
            return _decodedHistoricalBundle ??= HistoricalEpochBundleCodec.DecodeGzip(HistoricalEpochBundleGzip);
        return new HistoricalEpochBundleData(ProviderId.Unknown, HistoricalEpochs);
    }

    public IReadOnlyList<HistoricalDatabaseEpoch> GetHistoricalEpochs() => GetHistoricalEpochBundle().Epochs;

    public void Canonicalize()
    {
        ScopedTranslations.Canonicalize();
        foreach (var entry in Entries.Where(entry => !string.IsNullOrWhiteSpace(entry.TargetDataKey)))
            entry.TargetDataKey = DataKey.Parse(entry.TargetDataKey).Value;

        Entries = Entries
            .OrderBy(entry => entry.Kind)
            .ThenBy(entry => entry.StaticIndex ?? int.MaxValue)
            .ThenBy(entry => entry.LegacyFullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.LegacyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (HistoricalEpochs.Count > 0)
        {
            foreach (var epoch in HistoricalEpochs)
                epoch.Canonicalize();
            HistoricalEpochs = HistoricalEpochs
                .OrderBy(epoch => epoch.SortVersion, HistoricalVersionStringComparer.Instance)
                .ThenBy(epoch => epoch.EpochId, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}

[ProtoContract]
public sealed class ScopedBuildTranslationSection
{
    public const int CurrentContractVersion = 1;
    [ProtoMember(1)] public int ContractVersion { get; set; } = CurrentContractVersion;
    [ProtoMember(2)] public List<ScopedBuildTranslation> Rules { get; set; } = [];

    public void Canonicalize()
    {
        foreach (var rule in Rules)
            rule.CoveredSources = rule.CoveredSources
                .OrderBy(source => source.SourceId, StringComparer.OrdinalIgnoreCase).ToList();
        Rules = Rules
            .OrderBy(rule => rule.SourceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(rule => rule.Kind)
            .ThenBy(rule => rule.ReferenceType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(rule => rule.StaticIndex ?? int.MaxValue)
            .ThenBy(rule => rule.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .ThenBy(rule => rule.LegacyDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

[ProtoContract]
public sealed class ScopedBuildTranslation
{
    [ProtoMember(1)] public string RuleId { get; set; } = string.Empty;
    [ProtoMember(2)] public string SourceId { get; set; } = string.Empty;
    [ProtoMember(3)] public string SourceHash { get; set; } = string.Empty;
    [ProtoMember(4)] public string DatabaseVersion { get; set; } = string.Empty;
    [ProtoMember(5)] public LegacyRecordKind Kind { get; set; }
    [ProtoMember(6)] public string ReferenceType { get; set; } = string.Empty;
    [ProtoMember(7)] public int? StaticIndex { get; set; }
    [ProtoMember(8)] public string LegacyUid { get; set; } = string.Empty;
    [ProtoMember(9)] public string LegacyDisplayName { get; set; } = string.Empty;
    [ProtoMember(10)] public string SavedContext { get; set; } = string.Empty;
    [ProtoMember(11)] public string TargetDataKey { get; set; } = string.Empty;
    [ProtoMember(12)] public bool IntentionallyRetired { get; set; }
    [ProtoMember(13)] public string Evidence { get; set; } = string.Empty;
    [ProtoMember(14)] public string Reason { get; set; } = string.Empty;
    [ProtoMember(15)] public string TargetIdentityHash { get; set; } = string.Empty;
    [ProtoMember(16)] public List<ScopedBuildTranslationSource> CoveredSources { get; set; } = [];
    [ProtoMember(17)] public string SavedReference { get; set; } = string.Empty;

    public static string ComputeTargetIdentityHash(PackageRecord record) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{record.Kind}\n{record.Key}\n{record.InternalName}\n{record.DisplayName}"))).ToLowerInvariant();
}

[ProtoContract]
public sealed class ScopedBuildTranslationSource
{
    [ProtoMember(1)] public string SourceId { get; set; } = string.Empty;
    [ProtoMember(2)] public string SourceHash { get; set; } = string.Empty;
    [ProtoMember(3)] public string DatabaseVersion { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class HistoricalDatabaseEpoch
{
    [ProtoMember(1)] public string EpochId { get; set; } = string.Empty;
    [ProtoMember(2)] public string SortVersion { get; set; } = string.Empty;
    [ProtoMember(3)] public List<string> BuildVersions { get; set; } = [];
    [ProtoMember(4)] public bool CoversEarlierVersions { get; set; }
    [ProtoMember(5)] public string PowerLayoutDigest { get; set; } = string.Empty;
    [ProtoMember(6)] public string EnhancementLayoutDigest { get; set; } = string.Empty;
    [ProtoMember(7)] public List<HistoricalIndexIdentity> Powers { get; set; } = [];
    [ProtoMember(8)] public List<HistoricalIndexIdentity> Enhancements { get; set; } = [];
    [ProtoMember(9)] public List<HistoricalEpochEvidence> Evidence { get; set; } = [];

    public void Canonicalize()
    {
        BuildVersions = BuildVersions
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(HistoricalVersion.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, HistoricalVersionStringComparer.Instance)
            .ToList();
        Powers = CanonicalizeEntries(Powers);
        Enhancements = CanonicalizeEntries(Enhancements);
        Evidence = Evidence
            .OrderBy(item => item.BuildVersion, HistoricalVersionStringComparer.Instance)
            .ThenBy(item => item.SourceRevision, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<HistoricalIndexIdentity> CanonicalizeEntries(IEnumerable<HistoricalIndexIdentity> entries) =>
        entries.GroupBy(entry => $"{entry.StaticIndex}|{entry.LegacyUid}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(entry => entry.StaticIndex)
            .ThenBy(entry => entry.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

[ProtoContract]
public sealed class HistoricalIndexIdentity
{
    [ProtoMember(1)] public int StaticIndex { get; set; }
    [ProtoMember(2)] public string LegacyUid { get; set; } = string.Empty;
    [ProtoMember(3)] public string DisplayName { get; set; } = string.Empty;
}

[ProtoContract]
public sealed class HistoricalEpochEvidence
{
    [ProtoMember(1)] public string BuildVersion { get; set; } = string.Empty;
    [ProtoMember(2)] public string SourceRevision { get; set; } = string.Empty;
    [ProtoMember(3)] public string I12Sha256 { get; set; } = string.Empty;
    [ProtoMember(4)] public string EnhDbSha256 { get; set; } = string.Empty;
}

public static class HistoricalVersion
{
    public static string Normalize(string value)
    {
        if (!TryParse(value, out var version)) return value.Trim();
        return $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}.{Math.Max(0, version.Revision)}";
    }

    public static bool TryParse(string? value, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(value)) return false;
        var numeric = new string(value.Trim().TakeWhile(character => char.IsDigit(character) || character == '.').ToArray()).TrimEnd('.');
        var parts = numeric.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 4 || parts.Any(part => !int.TryParse(part, out _))) return false;
        var numbers = parts.Select(int.Parse).Concat(Enumerable.Repeat(0, 4)).Take(4).ToArray();
        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}

public sealed class HistoricalVersionStringComparer : IComparer<string>
{
    public static HistoricalVersionStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        var xParsed = HistoricalVersion.TryParse(x, out var xVersion);
        var yParsed = HistoricalVersion.TryParse(y, out var yVersion);
        if (xParsed && yParsed) return xVersion.CompareTo(yVersion);
        if (xParsed) return -1;
        if (yParsed) return 1;
        return StringComparer.OrdinalIgnoreCase.Compare(x, y);
    }
}
