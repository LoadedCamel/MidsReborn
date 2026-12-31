namespace MidsReborn.Data;

/// <summary>
/// Read-only identity and payload evidence for reviewing an old custom database.
/// It cannot be used as a runtime catalog or converted into a current package.
/// </summary>
public sealed record ProviderPackageReviewRecord(
    RecordKind Kind,
    string Key,
    string SourceHash,
    string RuntimeFingerprint,
    bool LocalAddition)
{
    public IReadOnlyList<string> SourceReferences { get; init; } = [];
}

public sealed record ProviderPackageReviewSnapshot(
    ProviderManifest Manifest,
    IReadOnlyDictionary<string, ProviderPackageReviewRecord> Records);
