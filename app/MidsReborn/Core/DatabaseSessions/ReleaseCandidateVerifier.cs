using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Checks an existing development archive against release requirements without
/// changing its bytes or installing it.
/// </summary>
public static class ReleaseCandidateVerifier
{
    public static ProviderPackage Prepare(ProviderPackage source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.Manifest.DevelopmentPackage)
            throw new InvalidDataException("The release candidate gate requires a development package archive.");

        var candidate = ProviderPackageCloner.Clone(source);
        candidate.Manifest.DevelopmentPackage = false;
        candidate.Manifest.PublicKeyId = string.Empty;
        candidate.Manifest.SignatureAlgorithm = string.Empty;
        candidate.Manifest.Signature = [];
        return candidate;
    }

    public static PackageValidationResult ValidateStructure(ProviderPackage candidate) =>
        ProviderPackageValidator.Validate(candidate,
            PackageValidationOptions.ReleaseCandidate with { RequireManifestInventory = true });

    public static RuntimeCompilationResult ValidateEmbeddedRuntime(ProviderPackage candidate,
        CancellationToken cancellationToken = default) =>
        new ProviderPackageRuntimeCompiler().CompileEmbeddedSnapshot(candidate, candidate.Runtime,
            RuntimeCompilationOptions.RuntimeLoad, cancellationToken);
}
