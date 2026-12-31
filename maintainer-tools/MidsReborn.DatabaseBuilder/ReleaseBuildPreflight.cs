using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal static class ReleaseBuildPreflight
{
    public static async Task<ReleaseBuildResources> PrepareAsync(
        ReleaseBuildRequest request,
        LocalDatabaseInstallService localInstaller,
        CancellationToken cancellationToken,
        Func<DatabaseMaintenanceProgress, Task>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(localInstaller);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Providers.Count == 0 || request.Providers.All(provider => provider == ProviderId.Unknown))
            throw new InvalidDataException("Select at least one provider for the release.");
        await ReportAsync(progress, "Resolving release runtime", "Checking the selected Mids executable and package schema support.", .12).ConfigureAwait(false);
        var localMids = localInstaller.ValidateExecutable(request.MidsExecutablePath);
        if (!localMids.Valid)
            throw new InvalidDataException($"A matching local Mids application is required for strict release verification. {localMids.Message}");

        await ReportAsync(progress, "Release preflight complete", "The selected Mids runtime is ready.", .70).ConfigureAwait(false);
        return new ReleaseBuildResources(new MidsProviderPackageRuntimeVerifier(localMids.ExecutablePath));
    }

    private static Task ReportAsync(
        Func<DatabaseMaintenanceProgress, Task>? progress,
        string stage,
        string detail,
        double fraction) =>
        progress?.Invoke(new DatabaseMaintenanceProgress(
            stage, detail, DashboardProgressMode.Determinate, fraction)) ?? Task.CompletedTask;

}

internal sealed class ReleaseBuildResources : IDisposable
{
    public ReleaseBuildResources(IProviderPackageRuntimeVerifier runtimeVerifier) =>
        RuntimeVerifier = runtimeVerifier ?? throw new ArgumentNullException(nameof(runtimeVerifier));

    public IProviderPackageRuntimeVerifier RuntimeVerifier { get; }

    public void Dispose() { }
}
