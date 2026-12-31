using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.UpdateCore;
using MidsReborn.Updater;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window = new ModernWindow();
        using var cancellation = new CancellationTokenSource();
        window.CancelRequested += cancellation.Cancel;
        var exitCode = 1;
        _ = Task.Run(async () =>
        {
            try { exitCode = await ExecuteAsync(args, window, cancellation.Token); }
            catch (OperationCanceledException)
            {
                window.PostUpdateStatus("Update cancelled.");
                exitCode = 2;
                await Task.Delay(1500);
            }
            catch (Exception error)
            {
                window.PostTriggerFailure();
                window.PostUpdateStatus(error.Message);
                await Task.Delay(3000);
            }
            finally { window.PostCloseWindow(); }
        });
        window.Show();
        return exitCode;
    }

    private static async Task<int> ExecuteAsync(string[] args, ModernWindow window, CancellationToken cancellationToken)
    {
        string? manifestPath = null, selection = null, rollback = null;
        var waitPid = 0;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--manifest" && ++i < args.Length) manifestPath = args[i];
            else if (args[i] == "--select" && ++i < args.Length) selection = args[i];
            else if (args[i] == "--rollback" && ++i < args.Length) rollback = args[i];
            else if (args[i] == "--wait-pid" && ++i < args.Length) waitPid = int.Parse(args[i]);
            else throw new ArgumentException("Usage: Updater.exe --manifest <signed.json> --select <components> [--wait-pid <pid>] | --rollback <component>");
        }
        var root = InstallLayout.GetInstallRoot();
        if (manifestPath is null && rollback is null) throw new ArgumentException("No update or rollback was specified.");
        if (manifestPath is not null && rollback is not null) throw new ArgumentException("Choose update or rollback.");
        window.PostUpdateStatus("Validating installation...");
        InstallJournal journal;
        if (rollback is not null)
        {
            window.PostUpdateVersion("Rollback " + rollback);
            journal = await new InstallTransaction().RollbackAsync(root, rollback,
                async (state, staged, _) =>
                {
                    if (!await ValidateCandidateAsync(root, state, staged))
                        throw new InvalidDataException("Rollback would create an incompatible installation.");
                }, token => WaitForAppExitAsync(waitPid, window, token), cancellationToken);
        }
        else
        {
            var signed = await File.ReadAllTextAsync(manifestPath!);
            var release = ReleaseManifestSigner.Verify(signed, TrustedReleaseManifestKeyRegistry.Resolve);
            var selected = (selection ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (selected.Count == 0) throw new InvalidDataException("No update components selected.");
            var assets = release.Updates.Where(asset => selected.Contains(asset.Component)).ToArray();
            if (assets.Length != selected.Count) throw new InvalidDataException("Selected component is absent from the signed manifest.");
            window.PostUpdateVersion(assets.Length == 1 ? assets[0].Version : $"{assets.Length} components");
            var progress = new Progress<(string Step, double Fraction)>(item =>
            {
                window.PostUpdateStatus(item.Step);
                window.PostUpdateProgress((float)item.Fraction);
                if (item.Step == "Committing...") window.PostDisableCancel();
            });
            journal = await new InstallTransaction().ApplyAsync(root, assets,
                async (candidate, staged, _) =>
                {
                    if (!await ValidateCandidateAsync(root, candidate, staged))
                        throw new InvalidDataException("The selected application and provider versions are incompatible.");
                }, token => WaitForAppExitAsync(waitPid, window, token), progress, cancellationToken);
        }
        window.PostDisableCancel();
        window.PostUpdateStatus("Finishing update and checking startup...");
        var launcher = Path.Combine(root, "MidsLauncher.exe");
        if (!File.Exists(launcher)) throw new FileNotFoundException("The root launcher is missing.", launcher);
        var start = new ProcessStartInfo(launcher) { UseShellExecute = true };
        start.ArgumentList.Add("--finish-update");
        start.ArgumentList.Add(journal.Id);
        start.ArgumentList.Add("--wait-updater-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(start);
        return 0;
    }

    private static async Task<bool> ValidateCandidateAsync(string root, InstallState candidate,
        IReadOnlyDictionary<string, string> staged)
    {
        var app = staged.GetValueOrDefault("application") ?? InstallLayout.AppDirectory(root);
        if (!File.Exists(Path.Combine(app, "MidsReborn.exe")) ||
            !File.Exists(staged.ContainsKey("application") ? Path.Combine(app, "Updater.exe") : InstallLayout.UpdaterPath(root)))
            return false;
        var metaPath = Path.Combine(app, ".mru-metadata.json");
        var appMetadata = File.Exists(metaPath)
            ? JsonSerializer.Deserialize<MruMetadata>(await File.ReadAllTextAsync(metaPath))
            : null;
        var appSchema = appMetadata?.ProviderSchema ?? ProviderManifest.CurrentSchemaVersion;
        foreach (var (name, version) in candidate.Providers)
        {
            if (!Enum.TryParse<ProviderId>(name, true, out var provider) ||
                !ProviderStorageLayout.OfficialProviders.Contains(provider)) return false;
            var directory = staged.GetValueOrDefault(name) ?? InstallLayout.ProviderDirectory(root, name);
            var path = Path.Combine(directory, ProviderStorageLayout.GetPackageFileName(provider));
            if (!File.Exists(path)) return false;
            if (provider == ProviderId.Homecoming &&
                (new[] { "Powers", "Powersets" }.Any(folder =>
                    !Directory.Exists(Path.Combine(directory, "Assets", folder)) ||
                    !Directory.EnumerateFiles(Path.Combine(directory, "Assets", folder), "*.png").Any())))
                return false;
            var manifest = await new ProviderPackageReader().VerifyArchiveIntegrityAsync(path);
            var locallyEdited = !staged.ContainsKey(name) && manifest.LocalDatabase.LocallyModified &&
                                !manifest.LocalDatabase.IsCustom;
            if (manifest.Provider != provider || manifest.PackageVersion != version ||
                manifest.SchemaVersion != appSchema ||
                (manifest.DevelopmentPackage && !locallyEdited) ||
                (staged.ContainsKey(name) && manifest.LocalDatabase.LocallyModified) ||
                manifest.LocalDatabase.IsCustom ||
                !Version.TryParse(manifest.MinimumApplicationVersion, out var minimum) ||
                !Version.TryParse(candidate.AppVersion, out var appVersion) || minimum > appVersion)
                return false;
        }
        return true;
    }

    private static async Task WaitForAppExitAsync(int pid, ModernWindow window, CancellationToken cancellationToken)
    {
        if (pid <= 0) return;
        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return; }
        using (process)
        {
            if (process.HasExited) return;
            window.PostUpdateStatus("Waiting for Mids to close...");
            process.CloseMainWindow();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new IOException("Close Mids before installing the update."); }
        }
    }
}
