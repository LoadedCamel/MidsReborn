using System.Diagnostics;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.DatabaseBuilder.Core.DomainCompilation;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class MidsProviderPackageRuntimeVerifier : IProviderPackageRuntimeVerifier
{
    private const int MaximumDiagnosticCharacters = 32 * 1024;
    private readonly string? _midsExecutablePath;
    private readonly string? _previousPackagePath;
    private readonly bool _seedHomecomingFrom38;

    public MidsProviderPackageRuntimeVerifier(
        string? midsExecutablePath,
        string? previousPackagePath = null,
        bool seedHomecomingFrom38 = false)
    {
        _midsExecutablePath = string.IsNullOrWhiteSpace(midsExecutablePath)
            ? null
            : Path.GetFullPath(midsExecutablePath);
        _previousPackagePath = string.IsNullOrWhiteSpace(previousPackagePath)
            ? null
            : Path.GetFullPath(previousPackagePath);
        _seedHomecomingFrom38 = seedHomecomingFrom38;
    }

    public async Task<PackageRuntimeVerificationResult> VerifyAsync(
        string packagePath,
        CancellationToken cancellationToken = default)
    {
        if (_midsExecutablePath is null)
            throw new InvalidOperationException("A Mids executable is required for strict runtime verification.");
        var verification = await VerifyProcessAsync(_midsExecutablePath, packagePath, cancellationToken).ConfigureAwait(false);
        if (verification.Valid)
            return PackageRuntimeVerificationResult.Valid(verification.RuntimeFingerprint);

        return PackageRuntimeVerificationResult.Invalid(new PackageDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = verification.Code,
            Message = verification.Message,
            SourcePath = Path.GetFullPath(packagePath)
        });
    }

    public async Task<ProviderRuntimeSection?> CompileSnapshotAsync(
        string packagePath,
        CancellationToken cancellationToken = default)
    {
        var package = await new ProviderPackageReader().ReadAsync(
            Path.GetFullPath(packagePath), cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2252 // Mids' existing domain assembly opts into preview features.
        var options = package.Manifest.DevelopmentPackage
            ? RuntimeCompilationOptions.Development
            : RuntimeCompilationOptions.RuntimeLoad;
        var validationOptions = options.StrictRelease
            ? PackageValidationOptions.Release
            : PackageValidationOptions.Development;
        var validation = ProviderPackageValidator.Validate(package, validationOptions);
        var diagnostics = validation.Diagnostics.ToList();
        if (!validation.IsValid)
            throw new InvalidDataException(string.Join("; ", diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.Message)));
        if (package.LocalEdits.HasContent)
            throw new InvalidDataException("The official database Builder cannot compile local database edits.");

        cancellationToken.ThrowIfCancellationRequested();
        Mids_Reborn.Core.Base.Data_Classes.Database? previousCatalog = null;
        var previousPowerHighWater = 0;
        var previousEnhancementHighWater = 0;
        var indexOrigin = ProviderRuntimeSection.FreshOmniIndexOrigin;
        if (_previousPackagePath is not null)
        {
            var previousPackage = await new ProviderPackageReader().ReadRuntimeAsync(
                _previousPackagePath, cancellationToken).ConfigureAwait(false);
            if (previousPackage.Manifest.Provider != package.Manifest.Provider ||
                previousPackage.Manifest.LocalDatabase.IsCustom)
                throw new InvalidDataException("The existing database is not an official database for this provider. It cannot be used as the upsert baseline.");
            var oldHomecomingPackage = package.Manifest.Provider == ProviderId.Homecoming &&
                string.IsNullOrWhiteSpace(previousPackage.Runtime.IndexOrigin);
            if (oldHomecomingPackage && !_seedHomecomingFrom38)
                throw new InvalidDataException(
                    "The existing Homecoming database predates the 3.8 seed. Choose the one-time 3.8 seed option before replacing it; Builder will not reuse its old indexes silently.");
            if (!oldHomecomingPackage)
            {
                if (_seedHomecomingFrom38 && package.Manifest.Provider == ProviderId.Homecoming &&
                    previousPackage.Runtime.IndexOrigin != ProviderRuntimeSection.Homecoming38IndexOrigin)
                    throw new InvalidDataException(
                        "This Homecoming database already has an index origin. Back it up and start a new database before changing its index seed.");
                var previousSession = await DatabaseSessionManager.Instance.LoadCandidateAsync(
                    _previousPackagePath, cancellationToken).ConfigureAwait(false);
                previousCatalog = previousSession.RuntimeDatabase;
                previousPowerHighWater = previousPackage.Runtime.PowerStaticIndexHighWater;
                previousEnhancementHighWater = previousPackage.Runtime.EnhancementStaticIndexHighWater;
                indexOrigin = string.IsNullOrWhiteSpace(previousPackage.Runtime.IndexOrigin)
                    ? ProviderRuntimeSection.FreshOmniIndexOrigin
                    : previousPackage.Runtime.IndexOrigin;
            }
        }
        if (previousCatalog is null && _seedHomecomingFrom38 && package.Manifest.Provider == ProviderId.Homecoming)
            indexOrigin = ProviderRuntimeSection.Homecoming38IndexOrigin;
        var compiler = new ProviderDomainCompiler();
        var database = compiler.CompileValidatedPackage(
            package, options.StrictRelease, cancellationToken,
            previousCatalog, previousPowerHighWater, previousEnhancementHighWater,
            _seedHomecomingFrom38);
        var serverData = ProviderServerDataCompiler.Compile(package, options.StrictRelease);
        LocalDatabaseSnapshotCodec.CanonicalizeRuntimeLinkOrder(package, database);
        ProviderDomainCompiler.CompilePackagePlannerState(database, package);
        ProviderPackageRuntimeCompiler.AttachPowerContracts(package, database);
        ProviderDomainCompiler.ApplyPackagePowerProjections(database, package);
        ProviderDomainCompiler.EnsurePackageClassTableShells(database);
        var compiled = ProviderPackageRuntimeCompiler.FinalizeCatalog(
            package, database, serverData, diagnostics, options, string.Empty, auditCoverage: true);
        if (!compiled.IsValid)
            throw new InvalidDataException("The provider package did not compile into a valid Mids database.");

        var snapshot = LocalDatabaseSnapshotCodec.Capture(
            package, compiled.Database, compiled.ServerData);
        var runtime = ProviderPackageRuntimeCompiler.CreateRuntimeSection(package, compiled, snapshot);
        runtime.PowerStaticIndexHighWater = compiler.PowerStaticIndexHighWater;
        runtime.EnhancementStaticIndexHighWater = compiler.EnhancementStaticIndexHighWater;
        runtime.IndexOrigin = indexOrigin;
        package.Records = runtime.MetadataRecords;
        package.Runtime = runtime;
        var hydrated = new ProviderPackageRuntimeCompiler().CompileEmbeddedSnapshot(
            package, runtime, options, cancellationToken, verifyFingerprint: false);
        if (hydrated.RuntimeFingerprint.Equals(compiled.RuntimeFingerprint, StringComparison.OrdinalIgnoreCase))
            return runtime;

        var canonicalLines = ProviderPackageRuntimeCompiler.CreateFingerprintReceipt(
            package, compiled.Database, compiled.StaticPlannerProfile, compiled.Projections).Split('\n');
        var hydratedLines = ProviderPackageRuntimeCompiler.CreateFingerprintReceipt(
            package, hydrated.Database, hydrated.StaticPlannerProfile, hydrated.Projections).Split('\n');
        var difference = Enumerable.Range(0, Math.Max(canonicalLines.Length, hydratedLines.Length))
            .Select(index => new
            {
                Index = index,
                Canonical = index < canonicalLines.Length ? canonicalLines[index] : "<missing>",
                Hydrated = index < hydratedLines.Length ? hydratedLines[index] : "<missing>"
            })
            .First(item => !item.Canonical.Equals(item.Hydrated, StringComparison.Ordinal));
        throw new InvalidDataException(
            $"The saved Mids database did not round-trip to its source fingerprint " +
            $"({compiled.RuntimeFingerprint} != {hydrated.RuntimeFingerprint}); first difference at line " +
            $"{difference.Index + 1}: source '{difference.Canonical}', saved '{difference.Hydrated}'.");
#pragma warning restore CA2252
    }

    internal static async Task<StrictRuntimeVerification> VerifyProcessAsync(
        string executablePath,
        string packagePath,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        var fullExecutablePath = Path.GetFullPath(executablePath);
        var fullPackagePath = Path.GetFullPath(packagePath);
        if (!File.Exists(fullExecutablePath))
            throw new FileNotFoundException("The Mids runtime verifier executable was not found.", fullExecutablePath);
        if (!File.Exists(fullPackagePath))
            throw new FileNotFoundException("The provider package to verify was not found.", fullPackagePath);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fullExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(fullExecutablePath)!
            }
        };
        process.StartInfo.ArgumentList.Add("verify-provider-package-runtime");
        process.StartInfo.ArgumentList.Add(fullPackagePath);
        if (!process.Start())
            throw new IOException($"Could not start the Mids runtime verifier '{fullExecutablePath}'.");

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryTerminate(process);
            throw;
        }

        var output = await outputTask.ConfigureAwait(false);
        var error = await errorTask.ConfigureAwait(false);
        return ParseProcessResult(process.ExitCode, output, error);
    }

    internal static StrictRuntimeVerification ParseProcessResult(int exitCode, string output, string error)
    {
        output ??= string.Empty;
        error ??= string.Empty;
        const string fingerprintPrefix = "Runtime fingerprint:";
        var fingerprintLine = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line => line.StartsWith(fingerprintPrefix, StringComparison.OrdinalIgnoreCase));
        var fingerprint = fingerprintLine is null ? string.Empty : fingerprintLine[fingerprintPrefix.Length..].Trim();
        if (exitCode == 0 && fingerprint.Length == 64 && fingerprint.All(Uri.IsHexDigit))
            return StrictRuntimeVerification.Success(fingerprint.ToLowerInvariant());

        if (exitCode == 0)
            return StrictRuntimeVerification.Failure(
                "MRBRUNTIMEVERIFY002",
                "The configured Mids executable returned success but did not emit the required 64-character runtime fingerprint.");

        var details = string.Join(Environment.NewLine, new[] { error.Trim(), output.Trim() }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (details.Length > MaximumDiagnosticCharacters)
            details = $"{details[..MaximumDiagnosticCharacters]}...";
        if (string.IsNullOrWhiteSpace(details))
            details = "The Mids verifier returned no diagnostic output.";
        return StrictRuntimeVerification.Failure(
            "MRBRUNTIMEVERIFY001",
            $"Mids runtime verification exited with code {exitCode}: {details}");
    }

    private static void TryTerminate(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // The verifier exited between the state check and termination.
        }
    }
}

internal sealed record StrictRuntimeVerification(
    bool Valid,
    string Code,
    string Message,
    string RuntimeFingerprint)
{
    public static StrictRuntimeVerification Success(string fingerprint) => new(true, string.Empty, string.Empty, fingerprint);

    public static StrictRuntimeVerification Failure(string code, string message) => new(false, code, message, string.Empty);
}
