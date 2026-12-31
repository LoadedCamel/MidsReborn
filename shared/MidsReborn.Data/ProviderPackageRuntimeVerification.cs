namespace MidsReborn.Data;

/// <summary>
/// Verifies that a fully serialized provider package can be compiled by the
/// Mids runtime that will consume it. The writer invokes this hook against its
/// temporary archive before the destination is replaced.
/// </summary>
public interface IProviderPackageRuntimeVerifier
{
    Task<ProviderRuntimeSection?> CompileSnapshotAsync(
        string packagePath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ProviderRuntimeSection?>(null);

    Task<PackageRuntimeVerificationResult> VerifyAsync(
        string packagePath,
        CancellationToken cancellationToken = default);
}

public sealed record PackageRuntimeVerificationResult
{
    public required bool IsValid { get; init; }

    public string RuntimeFingerprint { get; init; } = string.Empty;

    public IReadOnlyList<PackageDiagnostic> Diagnostics { get; init; } = [];

    public static PackageRuntimeVerificationResult Valid(string runtimeFingerprint = "") => new()
    {
        IsValid = true,
        RuntimeFingerprint = runtimeFingerprint
    };

    public static PackageRuntimeVerificationResult Invalid(params PackageDiagnostic[] diagnostics) => new()
    {
        IsValid = false,
        Diagnostics = diagnostics
    };
}
