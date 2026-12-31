using System.Diagnostics;
using System.ComponentModel;
using System.Security.Cryptography;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class LocalDatabaseInstallService
{
    private readonly ILocalRuntimeVerifier _runtimeVerifier;
    private readonly ILocalRuntimeCapabilitiesProvider _runtimeCapabilities;
    private readonly ILocalMidsLauncher _launcher;

    public LocalDatabaseInstallService(
        ILocalRuntimeVerifier? runtimeVerifier = null,
        ILocalRuntimeCapabilitiesProvider? runtimeCapabilities = null,
        ILocalMidsLauncher? launcher = null)
    {
        _runtimeVerifier = runtimeVerifier ?? new LocalRuntimeVerifier();
        _runtimeCapabilities = runtimeCapabilities ?? new ProcessLocalRuntimeCapabilitiesProvider();
        _launcher = launcher ?? new ProcessLocalMidsLauncher();
    }

    public LocalMidsValidation ValidateDirectory(string applicationDirectory)
    {
        if (string.IsNullOrWhiteSpace(applicationDirectory))
            return new LocalMidsValidation(false, "Choose a local Mids application folder.", string.Empty, string.Empty);
        try
        {
            var root = Path.GetFullPath(applicationDirectory);
            var executable = Path.Combine(root, "MidsReborn.exe");
            if (!File.Exists(executable))
                return new LocalMidsValidation(false, "The selected folder does not contain MidsReborn.exe.", root, executable);
            var runtime = _runtimeCapabilities.Query(executable);
            if (!runtime.Valid)
                return new LocalMidsValidation(false, runtime.Message, root, executable);
            if (runtime.SupportedSchema != ProviderManifest.CurrentSchemaVersion)
                return new LocalMidsValidation(false,
                    $"This Mids executable supports database schema {runtime.SupportedSchema}, but the builder requires schema {ProviderManifest.CurrentSchemaVersion}. Rebuild Mids in the matching solution configuration.",
                    root, executable);
            return new LocalMidsValidation(true,
                $"Local Mids application supports database schema {runtime.SupportedSchema}.",
                root, executable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new LocalMidsValidation(false, ex.Message, string.Empty, string.Empty);
        }
    }

    public LocalMidsValidation ValidateExecutable(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return new LocalMidsValidation(false, "Choose the exact MidsReborn.exe used for validation and testing.", string.Empty, string.Empty);
        try
        {
            var exactPath = BuilderWorkspaceResolver.RequireExecutable(executablePath);
            return ValidateDirectory(Path.GetDirectoryName(exactPath)!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new LocalMidsValidation(false, exception.Message, string.Empty, string.Empty);
        }
    }

    internal LocalRuntimeCapabilities QueryRuntimeCapabilities(string executablePath) =>
        _runtimeCapabilities.Query(executablePath);

    public async Task<LocalRuntimeVerification> ValidateRuntimeAsync(
        string sourcePath,
        string expectedHash,
        ProviderId expectedProvider,
        string expectedPackageVersion,
        string executablePath,
        CancellationToken cancellationToken,
        Func<DatabaseMaintenanceProgress, Task>? progress = null)
    {
        await ReportAsync(progress, "Resolving Mids runtime", "Checking the configured Mids executable and supported database schema.", DashboardProgressMode.Determinate, .05).ConfigureAwait(false);
        var local = ValidateExecutable(executablePath);
        if (!local.Valid) throw new InvalidOperationException(local.Message);
        await ReportAsync(progress, "Resolving canonical package", "Locating the exact provider database selected for verification.", DashboardProgressMode.Determinate, .12).ConfigureAwait(false);
        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source)) throw new FileNotFoundException("The generated database output no longer exists.", source);
        await ReportAsync(progress, "Verifying package identity", "Calculating and comparing the canonical package SHA-256.", DashboardProgressMode.Determinate, .25).ConfigureAwait(false);
        var sourceHash = await HashAsync(source, cancellationToken).ConfigureAwait(false);
        if (!sourceHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The generated database changed after the selected build. Build it again before runtime validation.");
        await ReportAsync(progress, "Reading package archive", "Reading the provider manifest and database sections.", DashboardProgressMode.Determinate, .40).ConfigureAwait(false);
        var package = await new ProviderPackageReader().ReadAsync(source, cancellationToken).ConfigureAwait(false);
        if (package.Manifest.Provider != expectedProvider)
            throw new InvalidDataException($"The database is for {package.Manifest.Provider}, not {expectedProvider}.");
        if (!package.Manifest.PackageVersion.Equals(expectedPackageVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"The database version is {package.Manifest.PackageVersion}, not the expected {expectedPackageVersion}.");
        await ReportAsync(progress, "Validating package structure", "Checking schema, hashes, required sections, and provider references.", DashboardProgressMode.Determinate, .55).ConfigureAwait(false);
        var structural = ProviderPackageValidator.Validate(package,
            package.Manifest.DevelopmentPackage ? PackageValidationOptions.Development : PackageValidationOptions.ReleaseCandidate);
        if (!structural.IsValid)
            throw new InvalidDataException("The database failed structural validation: " +
                                           string.Join("; ", structural.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error).Select(item => item.Message)));
        await ReportAsync(progress, "Compiling database content in Mids", "The selected Mids runtime is compiling the exact canonical package.", DashboardProgressMode.Indeterminate).ConfigureAwait(false);
        var verification = await _runtimeVerifier.VerifyAsync(local.ExecutablePath, source, cancellationToken).ConfigureAwait(false);
        await ReportAsync(progress, "Validating runtime fingerprint", "Checking the compiled database fingerprint returned by Mids.", DashboardProgressMode.Determinate, .90).ConfigureAwait(false);
        return verification.Valid
            ? verification
            : verification with { Message = RuntimeRejectionMessage(verification.Message, local.ExecutablePath, package.Manifest.SchemaVersion) };
    }

    public async Task<LocalMidsLaunchResult> LaunchAsync(
        string packagePath,
        string expectedDatabaseHash,
        ProviderId provider,
        string expectedPackageVersion,
        string executablePath,
        CancellationToken cancellationToken,
        Func<DatabaseMaintenanceProgress, Task>? progress = null)
    {
        await ReportAsync(progress, "Resolving Mids runtime", "Checking the configured Mids executable and supported database schema.", DashboardProgressMode.Determinate, .05).ConfigureAwait(false);
        var local = ValidateExecutable(executablePath);
        if (!local.Valid) throw new InvalidOperationException(local.Message);
        await ReportAsync(progress, "Resolving canonical package", "Locating the exact provider database selected for launch.", DashboardProgressMode.Determinate, .12).ConfigureAwait(false);
        var databasePath = Path.GetFullPath(packagePath);
        if (!File.Exists(databasePath))
            throw new FileNotFoundException("The selected canonical database no longer exists.", databasePath);
        await ReportAsync(progress, "Verifying package identity", "Calculating and comparing the canonical package SHA-256.", DashboardProgressMode.Determinate, .25).ConfigureAwait(false);
        var installedHash = await HashAsync(databasePath, cancellationToken).ConfigureAwait(false);
        if (!installedHash.Equals(expectedDatabaseHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The canonical database changed after the selected build. Build or verify it again before launching Mids.");
        await ReportAsync(progress, "Reading package archive", "Reading the provider manifest and database sections.", DashboardProgressMode.Determinate, .40).ConfigureAwait(false);
        var package = await new ProviderPackageReader().ReadAsync(databasePath, cancellationToken).ConfigureAwait(false);
        if (package.Manifest.Provider != provider)
            throw new InvalidDataException($"The canonical database is for {package.Manifest.Provider}, not {provider}.");
        if (!package.Manifest.PackageVersion.Equals(expectedPackageVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"The canonical database version is {package.Manifest.PackageVersion}, not {expectedPackageVersion}.");

        await ReportAsync(progress, "Validating package structure", "Checking schema, hashes, required sections, and provider references.", DashboardProgressMode.Determinate, .55).ConfigureAwait(false);
        var structural = ProviderPackageValidator.Validate(package,
            package.Manifest.DevelopmentPackage ? PackageValidationOptions.Development : PackageValidationOptions.ReleaseCandidate);
        if (!structural.IsValid)
            throw new InvalidDataException("The database failed structural validation: " +
                                           string.Join("; ", structural.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error).Select(item => item.Message)));

        await ReportAsync(progress, "Compiling database content in Mids", "The selected Mids runtime is compiling the exact canonical package before launch.", DashboardProgressMode.Indeterminate).ConfigureAwait(false);
        var verification = await _runtimeVerifier.VerifyAsync(local.ExecutablePath, databasePath, cancellationToken).ConfigureAwait(false);
        if (!verification.Valid)
            throw new InvalidDataException(RuntimeRejectionMessage(verification.Message, local.ExecutablePath, package.Manifest.SchemaVersion));
        await ReportAsync(progress, "Starting Mids", "Runtime verification passed; starting Mids with the canonical database path.", DashboardProgressMode.Determinate, .95, canCancel: false).ConfigureAwait(false);
        var processId = _launcher.Launch(local.ExecutablePath, local.ApplicationDirectory, databasePath);
        return new LocalMidsLaunchResult(
            true,
            processId,
            local.ExecutablePath,
            databasePath,
            $"Started '{local.ExecutablePath}' with the exact canonical {provider} database. Mids will retain this selection for later launches.");
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
    }

    private static Task ReportAsync(
        Func<DatabaseMaintenanceProgress, Task>? progress,
        string stage,
        string detail,
        DashboardProgressMode mode,
        double? fraction = null,
        bool canCancel = true) =>
        progress?.Invoke(new DatabaseMaintenanceProgress(stage, detail, mode, fraction, canCancel)) ?? Task.CompletedTask;

    private static string RuntimeRejectionMessage(string message, string executablePath, int packageSchema)
    {
        if (message.Contains("not supported by schema", StringComparison.OrdinalIgnoreCase))
            return $"The selected Mids application is older than this database. The database uses schema {packageSchema}, but '{executablePath}' was built for an earlier schema. Rebuild Mids from the current source, then select that new output folder in Workspace Settings.";
        return $"The local Mids runtime rejected the database: {message}";
    }
}

internal interface ILocalRuntimeVerifier
{
    Task<LocalRuntimeVerification> VerifyAsync(string executablePath, string packagePath, CancellationToken cancellationToken);
}

internal interface ILocalMidsLauncher
{
    int Launch(string executablePath, string workingDirectory);

    int Launch(string executablePath, string workingDirectory, string databasePath) =>
        Launch(executablePath, workingDirectory);
}

internal sealed class ProcessLocalMidsLauncher : ILocalMidsLauncher
{
    public int Launch(string executablePath, string workingDirectory)
        => Launch(executablePath, workingDirectory, string.Empty);

    public int Launch(string executablePath, string workingDirectory, string databasePath)
    {
        var root = InstallLayout.GetInstallRoot(Path.GetDirectoryName(executablePath));
        var launcher = Path.Combine(root, "MidsLauncher.exe");
        var managed = Path.GetFullPath(Path.GetDirectoryName(executablePath)!).TrimEnd('\\')
            .Equals(Path.GetFullPath(InstallLayout.AppDirectory(root)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
            File.Exists(launcher);
        var start = new ProcessStartInfo(managed ? launcher : executablePath)
        {
            UseShellExecute = true,
            WorkingDirectory = managed ? root : workingDirectory
        };
        if (!string.IsNullOrWhiteSpace(databasePath))
        {
            start.ArgumentList.Add("--database");
            start.ArgumentList.Add(databasePath);
        }
        var process = Process.Start(start) ?? throw new InvalidOperationException("Mids could not be started.");
        return process.Id;
    }
}

internal sealed class LocalRuntimeVerifier : ILocalRuntimeVerifier
{
    public async Task<LocalRuntimeVerification> VerifyAsync(string executablePath, string packagePath, CancellationToken cancellationToken)
    {
        var result = await MidsProviderPackageRuntimeVerifier
            .VerifyProcessAsync(executablePath, packagePath, cancellationToken)
            .ConfigureAwait(false);
        return new LocalRuntimeVerification(result.Valid, result.Message, result.RuntimeFingerprint);
    }
}

internal sealed record LocalMidsValidation(bool Valid, string Message, string ApplicationDirectory, string ExecutablePath);
internal sealed record LocalRuntimeVerification(bool Valid, string Message, string RuntimeFingerprint = "");
internal sealed record LocalMidsLaunchResult(
    bool Launched,
    int ProcessId,
    string ExecutablePath,
    string DatabasePath,
    string Message);

internal sealed record DatabaseMaintenanceProgress(
    string Stage,
    string Detail,
    DashboardProgressMode ProgressMode,
    double? Progress = null,
    bool CanCancel = true);

internal sealed record LocalRuntimeCapabilities(
    bool Valid,
    int SupportedSchema,
    string Message)
{
    private static readonly Dictionary<string, (DateTime LastWriteUtc, LocalRuntimeCapabilities Value)> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    internal static LocalRuntimeCapabilities Query(string executablePath)
    {
        var write = File.GetLastWriteTimeUtc(executablePath);
        lock (Gate)
        {
            if (Cache.TryGetValue(executablePath, out var cached) && cached.LastWriteUtc == write)
                return cached.Value;
        }

        LocalRuntimeCapabilities value;
        try
        {
            var start = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!
            };
            start.ArgumentList.Add("provider-package-runtime-info");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Mids could not be started.");
            if (!process.WaitForExit(5000))
            {
                process.Kill(true);
                throw new TimeoutException("Mids did not report its database schema within five seconds.");
            }
            var output = process.StandardOutput.ReadToEnd().Trim();
            var error = process.StandardError.ReadToEnd().Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? output : error);
            using var document = System.Text.Json.JsonDocument.Parse(output);
            var schema = document.RootElement.GetProperty("supportedSchema").GetInt32();
            value = new LocalRuntimeCapabilities(true, schema, $"Mids supports database schema {schema}.");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or Win32Exception)
        {
            value = new LocalRuntimeCapabilities(false, 0,
                $"The selected Mids executable could not report its supported database schema: {exception.Message}");
        }

        lock (Gate) Cache[executablePath] = (write, value);
        return value;
    }
}

internal interface ILocalRuntimeCapabilitiesProvider
{
    LocalRuntimeCapabilities Query(string executablePath);
}

internal sealed class ProcessLocalRuntimeCapabilitiesProvider : ILocalRuntimeCapabilitiesProvider
{
    public LocalRuntimeCapabilities Query(string executablePath) => LocalRuntimeCapabilities.Query(executablePath);
}
