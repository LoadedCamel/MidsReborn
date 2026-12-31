using MidsReborn.Data;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class ProviderBuildCoordinator
{
    private readonly IDatabaseBuildEngine _engine;
    private readonly BuildRunStore _runs;
    private CancellationTokenSource? _activeRun;

    public ProviderBuildCoordinator(IDatabaseBuildEngine engine, BuildRunStore runs)
    {
        _engine = engine;
        _runs = runs;
    }

    public bool IsRunning => _activeRun is not null;

    public Task<IReadOnlyList<BuildResult>> BuildAsync(
        WorkspaceRequest workspace,
        IProgress<BuilderEvent> progress,
        CancellationToken cancellationToken) => BuildUnsignedAsync(workspace, progress, cancellationToken);

    private async Task<IReadOnlyList<BuildResult>> BuildUnsignedAsync(
        WorkspaceRequest workspace,
        IProgress<BuilderEvent> progress,
        CancellationToken cancellationToken)
    {
        if (_activeRun is not null)
        {
            throw new InvalidOperationException("A provider build is already running.");
        }

        _activeRun = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var results = new List<BuildResult>();
        var sessionId = string.IsNullOrWhiteSpace(workspace.SessionId) ? Guid.NewGuid().ToString("N") : workspace.SessionId;
        try
        {
            var providers = workspace.Providers.Count == 0
                ? new[] { ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy }
                : workspace.Providers.Distinct().Where(p => p != ProviderId.Unknown).ToArray();
            _runs.BeginSession(sessionId, providers, workspace.Trigger, workspace.ParentSessionId);
            Directory.CreateDirectory(workspace.OutputDirectory);

            foreach (var provider in providers)
            {
                _activeRun.Token.ThrowIfCancellationRequested();
                var providerFolder = ProviderStorageLayout.GetProviderFolderName(provider);
                var source = Path.Combine(workspace.SourceRoot, providerFolder, "current");
                if (!Directory.Exists(source))
                {
                    source = Path.Combine(workspace.SourceRoot, provider.ToString(), "current");
                }

                var output = ProviderStorageLayout.GetPackagePath(workspace.OutputDirectory, provider);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                if (provider == ProviderId.Homecoming)
                {
                    var assets = workspace.WorkspaceMode == BuilderWorkspaceMode.Ide
                        ? ProviderStorageLayout.GetAssetsDirectory(workspace.OutputDirectory, provider)
                        : Path.Combine(AppContext.BaseDirectory, "ProviderAssets", providerFolder, "Assets");
                    foreach (var required in new[] { "Powers", "Powersets" })
                        if (!Directory.Exists(Path.Combine(assets, required)) ||
                            !Directory.EnumerateFiles(Path.Combine(assets, required), "*.png").Any())
                            throw new InvalidDataException("Homecoming provider images are incomplete: " + assets);
                }
                var result = await _engine.BuildAsync(new BuildRequest
                {
                    SessionId = sessionId,
                    ParentSessionId = workspace.ParentSessionId,
                    Trigger = workspace.Trigger,
                    Provider = provider,
                    SourceDirectory = source,
                    OutputPath = output,
                    ReportPath = BuilderReportPaths.GetBuildReportPath(provider),
                    RulesDirectory = workspace.RulesDirectory,
                    CatalogDirectory = workspace.CatalogDirectory,
                    MetadataDirectory = workspace.MetadataDirectory,
                    PreviousPackagePath = File.Exists(output) ? output : null,
                    DevelopmentPackage = true,
                    RuntimeVerifier = new MidsProviderPackageRuntimeVerifier(
                        workspace.MidsExecutablePath, File.Exists(output) ? output : null,
                        workspace.SeedHomecomingFrom38)
                }, progress, _activeRun.Token).ConfigureAwait(false);
                if (result.Succeeded && workspace.WorkspaceMode != BuilderWorkspaceMode.Ide)
                    CopyCuratedAssets(provider, workspace.OutputDirectory);
                _runs.Add(result);
                results.Add(result);
                if (result.Cancelled) break;
            }

            return results;
        }
        finally
        {
            _runs.CompleteSession(sessionId);
            _activeRun.Dispose();
            _activeRun = null;
        }
    }

    public void Cancel() => _activeRun?.Cancel();

    private static void CopyCuratedAssets(ProviderId provider, string outputRoot)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "ProviderAssets",
            ProviderStorageLayout.GetProviderFolderName(provider), "Assets");
        if (!Directory.Exists(source))
        {
            if (provider == ProviderId.Homecoming)
                throw new DirectoryNotFoundException("The Builder distribution is missing Homecoming provider images: " + source);
            return;
        }
        var destination = ProviderStorageLayout.GetAssetsDirectory(outputRoot, provider);
        var staging = destination + ".staging-" + Guid.NewGuid().ToString("N");
        var backup = destination + ".backup-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        var pending = new Stack<string>();
        pending.Push(source);
        try
        {
            while (pending.TryPop(out var directory))
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Curated provider images contain a link: " + path);
                    var relative = Path.GetRelativePath(source, path);
                    var target = Path.Combine(staging, relative);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        Directory.CreateDirectory(target);
                        pending.Push(path);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(path, target);
                    }
                }
            }
        }
        catch
        {
            Directory.Delete(staging, recursive: true);
            throw;
        }
        try
        {
            if (Directory.Exists(destination)) Directory.Move(destination, backup);
            Directory.Move(staging, destination);
            if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
        }
        catch
        {
            if (!Directory.Exists(destination) && Directory.Exists(backup)) Directory.Move(backup, destination);
            throw;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }
}
