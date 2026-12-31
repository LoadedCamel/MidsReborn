using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

public enum ProviderPackageSigningStatus
{
    Ready,
    Missing,
    Stale,
    Invalid
}

public sealed record ProviderPackageSigningState(
    ProviderId Provider,
    string CanonicalPath,
    ProviderPackageSigningStatus Status,
    bool CanPromote,
    bool CanTest,
    bool IsRelease,
    string PackageVersion,
    long PackageSize,
    string Message);

/// <summary>
/// Performs the inexpensive/package-local release checks plus the exact input
/// digest comparison used by promotion. The dashboard uses this to prevent a
/// stale canonical package from reaching release promotion.
/// </summary>
public sealed class ProviderPackageSigningStateService
{
    private readonly ProviderPackageReader _reader;
    private readonly Func<BuildRequest, CancellationToken, Task<string>> _inputDigestEvaluator;

    public ProviderPackageSigningStateService(
        ProviderPackageReader? reader = null,
        Func<BuildRequest, CancellationToken, Task<string>>? inputDigestEvaluator = null)
    {
        _reader = reader ?? new ProviderPackageReader();
        _inputDigestEvaluator = inputDigestEvaluator ?? ProviderBuildInputDigest.EvaluateAsync;
    }

    public async Task<ProviderPackageSigningState> EvaluateAsync(
        ProviderPackagePromotionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var canonicalPath = ProviderStorageLayout.GetPackagePath(request.OutputDirectory, request.Provider);
        if (!File.Exists(canonicalPath))
        {
            return new ProviderPackageSigningState(
                request.Provider,
                canonicalPath,
                ProviderPackageSigningStatus.Missing,
                false,
                false,
                false,
                string.Empty,
                0,
                $"Build the current {request.Provider} database before preparing a release.");
        }

        try
        {
            var package = await _reader.ReadAsync(canonicalPath, cancellationToken).ConfigureAwait(false);
            if (package.Manifest.Provider != request.Provider)
            {
                return State(ProviderPackageSigningStatus.Invalid, false, false, false,
                    $"The canonical package identifies {package.Manifest.Provider}, not {request.Provider}.");
            }

            if (package.Manifest.LocalDatabase.IsCustom || package.Manifest.LocalDatabase.LocallyModified)
            {
                return State(ProviderPackageSigningStatus.Invalid, false, false, false,
                    "A custom or locally edited database cannot be promoted as an official provider package.");
            }

            if (package.Assets.Count != 0 || package.Manifest.Sections.Any(section =>
                    section.EntryPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)))
            {
                return State(ProviderPackageSigningStatus.Stale, false, false, IsRelease(package),
                    "The canonical database still contains embedded images. Rebuild it with the current data-only Database Builder before release preparation.");
            }

            var structural = ProviderPackageValidator.Validate(
                package,
                package.Manifest.DevelopmentPackage
                    ? PackageValidationOptions.Development
                    : PackageValidationOptions.RuntimeLoad);
            if (!structural.IsValid)
            {
                return State(ProviderPackageSigningStatus.Invalid, false, false, false,
                    "The canonical database is structurally invalid: " + JoinErrors(structural));
            }

            var inputRequest = new BuildRequest
            {
                Provider = request.Provider,
                SourceDirectory = request.SourceDirectory,
                OutputPath = canonicalPath,
                RulesDirectory = request.RulesDirectory,
                CatalogDirectory = request.CatalogDirectory,
                MetadataDirectory = request.MetadataDirectory,
            };
            var currentInputDigest = await _inputDigestEvaluator(inputRequest, cancellationToken).ConfigureAwait(false);
            if (!package.Manifest.InputDigestSha256.Equals(currentInputDigest, StringComparison.OrdinalIgnoreCase))
            {
                return State(ProviderPackageSigningStatus.Stale, false, true, IsRelease(package),
                    $"The canonical {request.Provider} database is stale relative to the current Builder inputs. Build Database before preparing a release.");
            }

            var promotedCandidate = ProviderPackageCloner.Clone(package);
            promotedCandidate.Manifest.DevelopmentPackage = false;
            promotedCandidate.Manifest.LocalDatabase = new LocalDatabaseMetadata
            {
                DatabaseId = $"official:{request.Provider.ToString().ToLowerInvariant()}",
                DisplayName = ProviderStorageLayout.GetProviderFolderName(request.Provider),
                BaseProvider = request.Provider
            };
            var releaseCandidate = ProviderPackageValidator.Validate(
                promotedCandidate,
                PackageValidationOptions.ReleaseCandidate);
            if (!releaseCandidate.IsValid)
            {
                return State(ProviderPackageSigningStatus.Invalid, false, true, IsRelease(package),
                    "The canonical database is not release-ready: " + JoinErrors(releaseCandidate));
            }

            return State(ProviderPackageSigningStatus.Ready, true, true, IsRelease(package),
                package.Manifest.DevelopmentPackage
                    ? "The development database matches the current Builder inputs and is ready for release preparation."
                    : "The release database matches the current Builder inputs and may be verified or prepared again.");

            ProviderPackageSigningState State(
                ProviderPackageSigningStatus status,
                bool canPromote,
                bool canTest,
                bool isRelease,
                string message) => new(
                    request.Provider,
                    canonicalPath,
                    status,
                    canPromote,
                    canTest,
                    isRelease,
                    package.Manifest.PackageVersion,
                    new FileInfo(canonicalPath).Length,
                    message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new ProviderPackageSigningState(
                request.Provider,
                canonicalPath,
                ProviderPackageSigningStatus.Invalid,
                false,
                false,
                false,
                string.Empty,
                0,
                $"The canonical database could not be validated: {exception.Message}");
        }
    }

    private static bool IsRelease(ProviderPackage package) => !package.Manifest.DevelopmentPackage;

    private static string JoinErrors(PackageValidationResult validation) =>
        string.Join("; ", validation.Diagnostics
            .Where(item => item.Severity == DiagnosticSeverity.Error)
            .Select(item => item.Message));
}
