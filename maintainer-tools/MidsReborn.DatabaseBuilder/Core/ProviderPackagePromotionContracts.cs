using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public enum DatabaseBuildOperation
{
    BuildUnsigned = 0,
    SignCurrent = 1,
    BuildAndSign = 2
}

public sealed record DatabaseSectionFingerprint(
    string Name,
    string EntryPath,
    string Sha256,
    int RecordCount,
    long UncompressedLength);

public sealed record DatabaseContentFingerprint(
    IReadOnlyList<DatabaseSectionFingerprint> Sections,
    string RuntimeFingerprint)
{
    public static DatabaseContentFingerprint From(
        ProviderManifest manifest,
        string runtimeFingerprint = "") => new(
        manifest.Sections
            .OrderBy(section => section.EntryPath, StringComparer.Ordinal)
            .Select(section => new DatabaseSectionFingerprint(
                section.Name,
                section.EntryPath,
                section.Sha256.ToLowerInvariant(),
                section.RecordCount,
                section.UncompressedLength))
            .ToArray(),
        runtimeFingerprint.ToLowerInvariant());

    public bool HasSameContent(DatabaseContentFingerprint other) =>
        Sections.SequenceEqual(other.Sections);
}

public sealed record ReleaseArtifactDescriptor(
    ProviderId Provider,
    string Version,
    string CanonicalPath,
    string ArchiveSha256,
    string RuntimeFingerprint);

public sealed record ProviderPackagePromotionRequest(
    ProviderId Provider,
    string OutputDirectory,
    string SourceDirectory,
    string RulesDirectory,
    string CatalogDirectory,
    string MetadataDirectory);
