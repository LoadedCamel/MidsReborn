using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

/// <summary>
/// Promotes the exact current canonical provider package to verified-official
/// identity. Content is never rebuilt here: only release identity is changed.
/// </summary>
public sealed class ProviderPackagePromotionService
{
    private readonly ProviderPackageReader _reader;
    private readonly ProviderPackageWriter _writer;
    private readonly Func<BuildRequest, CancellationToken, Task<string>> _inputDigestEvaluator;

    public ProviderPackagePromotionService(
        ProviderPackageReader? reader = null,
        ProviderPackageWriter? writer = null,
        Func<BuildRequest, CancellationToken, Task<string>>? inputDigestEvaluator = null)
    {
        _reader = reader ?? new ProviderPackageReader();
        _writer = writer ?? new ProviderPackageWriter();
        _inputDigestEvaluator = inputDigestEvaluator ?? ProviderBuildInputDigest.EvaluateAsync;
    }

    public async Task<ReleaseArtifactDescriptor> PromoteAsync(
        ProviderPackagePromotionRequest request,
        IProviderPackageRuntimeVerifier runtimeVerifier,
        OfficialPackageReleaseHistory releaseHistory,
        CancellationToken cancellationToken = default)
        => await PromoteAsync(request, runtimeVerifier, releaseHistory, null, cancellationToken).ConfigureAwait(false);

    internal async Task<ReleaseArtifactDescriptor> PromoteAsync(
        ProviderPackagePromotionRequest request,
        IProviderPackageRuntimeVerifier runtimeVerifier,
        OfficialPackageReleaseHistory releaseHistory,
        Func<ProviderPackagePromotionProgress, Task>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(runtimeVerifier);
        ArgumentNullException.ThrowIfNull(releaseHistory);
        if (request.Provider == ProviderId.Unknown)
            throw new ArgumentOutOfRangeException(nameof(request), "An official provider is required.");

        var canonicalPath = ProviderStorageLayout.GetPackagePath(request.OutputDirectory, request.Provider);
        if (!File.Exists(canonicalPath))
            throw new FileNotFoundException(
                $"The canonical {request.Provider} database has not been built.", canonicalPath);

        await ReportAsync(progress, "Reading canonical package", "Reading the current provider database and manifest.", DashboardProgressMode.Determinate, .08).ConfigureAwait(false);
        var package = await _reader.ReadAsync(canonicalPath, cancellationToken).ConfigureAwait(false);
        ValidateCurrentPackage(package, request.Provider);
        var inputRequest = new BuildRequest
        {
            Provider = request.Provider,
            SourceDirectory = request.SourceDirectory,
            OutputPath = canonicalPath,
            RulesDirectory = request.RulesDirectory,
            CatalogDirectory = request.CatalogDirectory,
            MetadataDirectory = request.MetadataDirectory,
        };
        await ReportAsync(progress, "Validating package freshness", "Comparing the canonical database with current rules, catalogs, metadata, and source inputs.", DashboardProgressMode.Indeterminate).ConfigureAwait(false);
        var currentInputDigest = await _inputDigestEvaluator(inputRequest, cancellationToken)
            .ConfigureAwait(false);
        if (!package.Manifest.InputDigestSha256.Equals(currentInputDigest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"The canonical {request.Provider} database is stale relative to the current Builder inputs. Build Database before preparing a release.");
        }
        await ReportAsync(progress, "Verifying database in Mids", "Strictly compiling the exact package before release preparation.", DashboardProgressMode.Indeterminate).ConfigureAwait(false);
        var unsignedRuntime = await runtimeVerifier.VerifyAsync(canonicalPath, cancellationToken).ConfigureAwait(false);
        RequireValidRuntime(unsignedRuntime, "The current canonical database failed strict Mids runtime validation");
        var before = DatabaseContentFingerprint.From(package.Manifest, unsignedRuntime.RuntimeFingerprint);
        releaseHistory.EnsureVersionCanBePromoted(
            request.Provider,
            package.Manifest.PackageVersion,
            before);

        await ReportAsync(progress, "Preparing official identity", "Applying MRB official identity without changing database content.", DashboardProgressMode.Determinate, .42).ConfigureAwait(false);
        var candidate = ProviderPackageCloner.Clone(package);
        candidate.Manifest.DevelopmentPackage = false;
        candidate.Manifest.LocalDatabase = new LocalDatabaseMetadata
        {
            DatabaseId = $"official:{request.Provider.ToString().ToLowerInvariant()}",
            DisplayName = ProviderStorageLayout.GetProviderFolderName(request.Provider),
            BaseProvider = request.Provider
        };

        var strict = ProviderPackageValidator.Validate(candidate, PackageValidationOptions.ReleaseCandidate);
        if (!strict.IsValid)
        {
            throw new InvalidDataException(
                "The current database is not release-ready: " + string.Join("; ",
                    strict.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error).Select(item => item.Message)));
        }

        var providerDirectory = Path.GetDirectoryName(canonicalPath)!;
        Directory.CreateDirectory(providerDirectory);
        var promotedPath = Path.Combine(
            providerDirectory,
            $".{Path.GetFileName(canonicalPath)}.{Guid.NewGuid():N}.promotion");
        var rollbackPath = Path.Combine(
            providerDirectory,
            $".{Path.GetFileName(canonicalPath)}.{Guid.NewGuid():N}.rollback");
        var promoted = false;
        try
        {
            await ReportAsync(progress, "Preparing and verifying staged package", "Writing the release candidate and strictly compiling it in Mids.", DashboardProgressMode.Indeterminate).ConfigureAwait(false);
            var write = await _writer.PromoteIdentityAtomicAsync(
                canonicalPath,
                promotedPath,
                candidate.Manifest,
                runtimeVerifier,
                cancellationToken).ConfigureAwait(false);
            await ReportAsync(progress, "Verifying release archive", "Checking the staged archive and compiled runtime.", DashboardProgressMode.Determinate, .72).ConfigureAwait(false);
            var releasePackage = await _reader.ReadAsync(promotedPath, cancellationToken).ConfigureAwait(false);

            var signedRuntime = write.RuntimeVerification ??
                throw new InvalidDataException("The release database has no strict runtime-verification result.");
            RequireValidRuntime(signedRuntime, "The release database failed strict Mids runtime validation");
            await ReportAsync(progress, "Validating release runtime fingerprint", "Confirming promotion did not change database sections or compiled behavior.", DashboardProgressMode.Determinate, .84).ConfigureAwait(false);
            var after = DatabaseContentFingerprint.From(releasePackage.Manifest, signedRuntime.RuntimeFingerprint);
            if (!before.HasSameContent(after))
                throw new InvalidDataException("Promotion changed one or more database section hashes; the canonical package was not replaced.");
            if (!before.RuntimeFingerprint.Equals(after.RuntimeFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Promotion changed the compiled runtime fingerprint; the canonical package was not replaced.");

            await ReportAsync(progress, "Promoting release package", "Atomically replacing the canonical provider package and preserving rollback data.", DashboardProgressMode.Determinate, .92, canCancel: false).ConfigureAwait(false);
            File.Replace(promotedPath, canonicalPath, rollbackPath, ignoreMetadataErrors: true);
            promoted = true;
            var descriptor = new ReleaseArtifactDescriptor(
                request.Provider,
                releasePackage.Manifest.PackageVersion,
                canonicalPath,
                write.Sha256,
                after.RuntimeFingerprint);
            try
            {
                await ReportAsync(progress, "Recording release history", "Recording the exact release archive hash and runtime fingerprint.", DashboardProgressMode.Determinate, .97, canCancel: false).ConfigureAwait(false);
                await releaseHistory.RecordAsync(descriptor, after, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                File.Move(rollbackPath, canonicalPath, overwrite: true);
                promoted = false;
                throw;
            }

            File.Delete(rollbackPath);
            return descriptor;
        }
        finally
        {
            if (File.Exists(promotedPath)) File.Delete(promotedPath);
            if (!promoted && File.Exists(rollbackPath) && File.Exists(canonicalPath)) File.Delete(rollbackPath);
        }
    }

    private static void ValidateCurrentPackage(ProviderPackage package, ProviderId provider)
    {
        if (package.Manifest.Provider != provider)
            throw new InvalidDataException($"The canonical package identifies {package.Manifest.Provider}, not {provider}.");
        if (package.Manifest.LocalDatabase.IsCustom || package.Manifest.LocalDatabase.LocallyModified)
            throw new InvalidDataException("A custom or locally edited database cannot be promoted as an official provider package.");
        if (package.Assets.Count != 0 || package.Manifest.Sections.Any(section =>
                section.EntryPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(
                "The canonical database still contains embedded images. Rebuild it with the current data-only Database Builder before release preparation.");
        var validation = ProviderPackageValidator.Validate(
            package,
            package.Manifest.DevelopmentPackage
                ? PackageValidationOptions.Development
                : PackageValidationOptions.RuntimeLoad);
        if (!validation.IsValid)
            throw new InvalidDataException("The current database is structurally invalid: " + string.Join("; ",
                validation.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error).Select(item => item.Message)));
    }

    private static void RequireValidRuntime(PackageRuntimeVerificationResult result, string prefix)
    {
        if (result.IsValid && result.Diagnostics.All(item => item.Severity != DiagnosticSeverity.Error) &&
            result.RuntimeFingerprint.Length == 64)
        {
            return;
        }

        var details = result.Diagnostics.Count == 0
            ? "No runtime details were returned."
            : string.Join("; ", result.Diagnostics.Select(item => $"{item.Code}: {item.Message}"));
        throw new InvalidDataException($"{prefix}: {details}");
    }

    private static Task ReportAsync(
        Func<ProviderPackagePromotionProgress, Task>? progress,
        string stage,
        string detail,
        DashboardProgressMode mode,
        double? fraction = null,
        bool canCancel = true) =>
        progress?.Invoke(new ProviderPackagePromotionProgress(stage, detail, mode, fraction, canCancel)) ?? Task.CompletedTask;

}

internal sealed record ProviderPackagePromotionProgress(
    string Stage,
    string Detail,
    DashboardProgressMode ProgressMode,
    double? Progress = null,
    bool CanCancel = true);

public sealed class OfficialPackageReleaseHistory
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
    private readonly string _path;
    private readonly OfficialPackageReleaseHistoryDocument _document;

    private OfficialPackageReleaseHistory(string path, OfficialPackageReleaseHistoryDocument document)
    {
        _path = path;
        _document = document;
    }

    public static OfficialPackageReleaseHistory Load(string metadataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metadataDirectory);
        var path = Path.Combine(Path.GetFullPath(metadataDirectory), "official-package-release-history.json");
        if (!File.Exists(path))
            return new OfficialPackageReleaseHistory(path, new OfficialPackageReleaseHistoryDocument());
        try
        {
            var document = JsonSerializer.Deserialize<OfficialPackageReleaseHistoryDocument>(
                               File.ReadAllText(path), JsonOptions) ??
                           throw new InvalidDataException("The official package release history is empty.");
            if (document.Schema != SchemaVersion)
                throw new InvalidDataException($"Official package release history schema {document.Schema} is not supported.");
            return new OfficialPackageReleaseHistory(path, document);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The official package release history is invalid JSON.", exception);
        }
    }

    public void EnsureVersionCanBePromoted(
        ProviderId provider,
        string version,
        DatabaseContentFingerprint content)
    {
        if (!Version.TryParse(version, out var candidate))
            throw new InvalidDataException($"Database version '{version}' is not valid for an official release.");
        var latest = _document.Releases
            .Where(item => item.Provider == provider && Version.TryParse(item.Version, out _))
            .OrderByDescending(item => Version.Parse(item.Version))
            .FirstOrDefault();
        if (latest is null) return;
        var previous = Version.Parse(latest.Version);
        if (candidate > previous) return;
        if (candidate == previous &&
            latest.Content.Sections.SequenceEqual(content.Sections))
        {
            return;
        }

        throw new InvalidDataException(
            $"Official {provider} version {latest.Version} was already recorded. Prepare a newer database version before releasing different content.");
    }

    public async Task RecordAsync(
        ReleaseArtifactDescriptor descriptor,
        DatabaseContentFingerprint content,
        CancellationToken cancellationToken = default)
    {
        _document.Releases.RemoveAll(item =>
            item.Provider == descriptor.Provider && item.Version.Equals(descriptor.Version, StringComparison.OrdinalIgnoreCase));
        _document.Releases.Add(new OfficialPackageReleaseRecord
        {
            Provider = descriptor.Provider,
            Version = descriptor.Version,
            ArchiveSha256 = descriptor.ArchiveSha256,
            RuntimeFingerprint = descriptor.RuntimeFingerprint,
            CanonicalPath = descriptor.CanonicalPath,
            PreparedAtUtc = DateTimeOffset.UtcNow,
            Content = content
        });
        _document.Releases = _document.Releases
            .OrderBy(item => item.Provider)
            .ThenBy(item => Version.Parse(item.Version))
            .ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(
                temporary,
                JsonSerializer.Serialize(_document, JsonOptions),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private sealed class OfficialPackageReleaseHistoryDocument
    {
        public int Schema { get; set; } = SchemaVersion;
        public List<OfficialPackageReleaseRecord> Releases { get; set; } = [];
    }

    private sealed class OfficialPackageReleaseRecord
    {
        public ProviderId Provider { get; set; }
        public string Version { get; set; } = string.Empty;
        public string ArchiveSha256 { get; set; } = string.Empty;
        public string RuntimeFingerprint { get; set; } = string.Empty;
        public string CanonicalPath { get; set; } = string.Empty;
        public DateTimeOffset PreparedAtUtc { get; set; }
        public DatabaseContentFingerprint Content { get; set; } = new([], string.Empty);
    }
}
