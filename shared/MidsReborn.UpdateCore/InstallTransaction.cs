using System.Security.Cryptography;
using System.Text.Json;

namespace MidsReborn.UpdateCore;

public sealed class InstallTransaction(HttpClient? client = null)
{
    private readonly HttpClient _client = client ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };

    public async Task<InstallJournal> ApplyAsync(string root, IReadOnlyCollection<ReleaseAsset> assets,
        Func<InstallState, IReadOnlyDictionary<string, string>, CancellationToken, Task> validateCandidate,
        Func<CancellationToken, Task>? closeApp = null,
        IProgress<(string Step, double Fraction)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (assets.Count == 0 || assets.Select(a => a.Component).Distinct(StringComparer.OrdinalIgnoreCase).Count() != assets.Count)
            throw new InvalidDataException("Select distinct update components.");
        if (InstallJournalStore.HasPending(root)) throw new InvalidOperationException("Recover the interrupted update first.");
        var original = InstallStateStore.Load(root);
        var id = Guid.NewGuid().ToString("N");
        var run = Path.Combine(root, ".updates", id);
        Directory.CreateDirectory(run);
        var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var asset in assets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReleaseManifestSigner.Validate(new ReleaseManifest { Updates = [asset] });
                var archive = Path.Combine(run, asset.Component + ".mru");
                await DownloadAsync(asset, archive, progress, cancellationToken);
                var destination = Path.Combine(run, asset.Component);
                var parsed = await MruPackage.ExtractAsync(archive, destination, cancellationToken);
                if (!parsed.Component.Equals(asset.Component, StringComparison.OrdinalIgnoreCase) ||
                    parsed.Version != asset.Version || parsed.ProviderSchema != asset.ProviderSchema ||
                    parsed.MinimumAppVersion != asset.MinimumAppVersion)
                    throw new InvalidDataException($"Package identity differs from manifest: {asset.Component}");
                staged.Add(asset.Component, destination);
                await File.WriteAllTextAsync(Path.Combine(destination, ".mru-metadata.json"),
                    JsonSerializer.Serialize(parsed), cancellationToken);
                progress?.Report(("Verified " + asset.Component, 1));
            }

            var candidate = Candidate(original, assets.Select(a => (a.Component, (string?)a.Version)));
            await validateCandidate(candidate, staged, cancellationToken);
            var journal = Prepare(root, original, candidate, staged, assets.Select(asset => asset.Component), id);
            await CommitAsync(root, journal, closeApp, progress, cancellationToken);
            return journal;
        }
        finally
        {
            if (!InstallJournalStore.HasPending(root) && Directory.Exists(run))
                Directory.Delete(run, recursive: true);
        }
    }

    public async Task<InstallJournal> RollbackAsync(string root, string component,
        Func<InstallState, IReadOnlyDictionary<string, string>, CancellationToken, Task> validateCandidate,
        Func<CancellationToken, Task>? closeApp = null,
        CancellationToken cancellationToken = default)
    {
        if (InstallJournalStore.HasPending(root)) throw new InvalidOperationException("Recover the interrupted update first.");
        var original = InstallStateStore.Load(root);
        var name = component.Equals("application", StringComparison.OrdinalIgnoreCase)
            ? "application" : InstallLayout.ValidateProvider(component);
        var hasPrevious = name == "application" ? !string.IsNullOrWhiteSpace(original.PreviousAppVersion)
            : original.PreviousProviders.ContainsKey(name);
        var previous = name == "application" ? original.PreviousAppVersion
            : original.PreviousProviders.GetValueOrDefault(name);
        if (!hasPrevious || (previous?.Length == 0 && name == "application"))
            throw new InvalidOperationException($"No previous {name} version is available.");
        var id = Guid.NewGuid().ToString("N");
        var run = Path.Combine(root, ".updates", id);
        var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!string.IsNullOrEmpty(previous))
            {
                var history = FindHistory(root, name, previous);
                var destination = Path.Combine(run, name);
                CopyTree(history, destination);
                staged.Add(name, destination);
                if (name == "application")
                {
                    var oldTransactionId = Path.GetFileName(history)[(previous.Length + 1)..];
                    var previousUpdater = Path.Combine(root, ".history", "updater", oldTransactionId + ".exe");
                    if (!File.Exists(previousUpdater)) throw new InvalidDataException("The previous updater is missing.");
                    File.Copy(previousUpdater, Path.Combine(destination, "Updater.exe"));
                }
            }
            var candidate = Candidate(original, [(name, previous)]);
            await validateCandidate(candidate, staged, cancellationToken);
            var journal = Prepare(root, original, candidate, staged, [name], id);
            await CommitAsync(root, journal, closeApp, null, cancellationToken);
            return journal;
        }
        finally
        {
            if (!InstallJournalStore.HasPending(root) && Directory.Exists(run))
                Directory.Delete(run, recursive: true);
        }
    }

    private static InstallJournal Prepare(string root, InstallState original, InstallState candidate,
        IReadOnlyDictionary<string, string> staged, IEnumerable<string> changedComponents, string id)
    {
        var journal = new InstallJournal { Id = id, Original = original, Candidate = candidate };
        var changed = changedComponents.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (staged.ContainsKey("application"))
        {
            var newUpdater = Path.Combine(staged["application"], "Updater.exe");
            if (!File.Exists(newUpdater)) throw new InvalidDataException("The app package has no updater.");
            journal.OldUpdaterHash = InstallJournalStore.HashFile(InstallLayout.UpdaterPath(root));
            journal.NewUpdaterHash = InstallJournalStore.HashFile(newUpdater);
            File.Move(newUpdater, Path.Combine(root, ".updates", id, "Updater.exe"));
        }
        else journal.UnchangedUpdaterHash = InstallJournalStore.HashFile(InstallLayout.UpdaterPath(root));
        foreach (var component in new[] { "application", "homecoming", "rebirth", "thunderspy" })
        {
            if (changed.Contains(component)) continue;
            var live = component == "application" ? InstallLayout.AppDirectory(root)
                : InstallLayout.ProviderDirectory(root, component);
            journal.UnchangedDigests[component] = InstallJournalStore.DirectoryDigest(live);
        }
        foreach (var component in changed)
        {
            var oldVersion = component.Equals("application", StringComparison.OrdinalIgnoreCase)
                ? original.AppVersion : original.Providers.GetValueOrDefault(component) ?? "";
            var newVersion = component.Equals("application", StringComparison.OrdinalIgnoreCase)
                ? candidate.AppVersion : candidate.Providers.GetValueOrDefault(component) ?? "";
            var current = component.Equals("application", StringComparison.OrdinalIgnoreCase)
                ? InstallLayout.AppDirectory(root) : InstallLayout.ProviderDirectory(root, component);
            journal.Entries.Add(new InstallJournalEntry
            {
                Component = component, OldVersion = oldVersion, NewVersion = newVersion,
                OldDigest = InstallJournalStore.DirectoryDigest(current),
                NewDigest = staged.TryGetValue(component, out var path)
                    ? InstallJournalStore.DirectoryDigest(path) : ""
            });
        }
        return journal;
    }

    private static async Task CommitAsync(string root, InstallJournal journal,
        Func<CancellationToken, Task>? closeApp, IProgress<(string Step, double Fraction)>? progress,
        CancellationToken cancellationToken)
    {
        // Downloads, archive verification, signature and compatibility checks are already complete.
        if (closeApp is not null) await closeApp(cancellationToken);
        using var installLock = await InstallStateStore.AcquireLockAsync(root, cancellationToken);
        if (InstallJournalStore.HasPending(root)) throw new InvalidOperationException("Another update is pending.");
        var current = InstallStateStore.Load(root);
        if (current.Generation != journal.Original.Generation ||
            current.AppVersion != journal.Original.AppVersion ||
            journal.Entries.Any(e => InstallJournalStore.DirectoryDigest(
                e.Component.Equals("application", StringComparison.OrdinalIgnoreCase)
                    ? InstallLayout.AppDirectory(root) : InstallLayout.ProviderDirectory(root, e.Component)) != e.OldDigest))
            throw new InvalidOperationException("The installation changed while the update was staged.");
        InstallJournalStore.VerifyUnchanged(root, journal);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(("Committing...", 1));
        try
        {
            InstallJournalStore.Write(root, journal);
            InstallJournalStore.Swap(root, journal);
        }
        catch (Exception error) when (error is not SimulatedUpdateInterruptionException)
        {
            if (InstallJournalStore.HasPending(root))
            {
                try
                {
                    if (InstallJournalStore.Load(root).Id == journal.Id)
                        InstallJournalStore.Recover(root);
                }
                catch (Exception recoveryError)
                {
                    throw new AggregateException(
                        "The update failed and automatic recovery could not prove a complete installation.",
                        error, recoveryError);
                }
            }
            throw;
        }
    }

    private static InstallState Candidate(InstallState original, IEnumerable<(string Component, string? Version)> changes)
    {
        var result = new InstallState
        {
            Generation = original.Generation + 1,
            AppVersion = original.AppVersion, PreviousAppVersion = original.PreviousAppVersion,
            Providers = new Dictionary<string, string>(original.Providers, StringComparer.OrdinalIgnoreCase),
            PreviousProviders = new Dictionary<string, string>(original.PreviousProviders, StringComparer.OrdinalIgnoreCase)
        };
        foreach (var (component, version) in changes)
        {
            if (component.Equals("application", StringComparison.OrdinalIgnoreCase))
            {
                InstallLayout.ValidateSegment(version!);
                if (result.AppVersion == version)
                    throw new InvalidOperationException("The selected application version is already active.");
                result.PreviousAppVersion = result.AppVersion;
                result.AppVersion = version;
            }
            else
            {
                var provider = InstallLayout.ValidateProvider(component);
                var current = result.Providers.GetValueOrDefault(provider);
                if (current == version)
                    throw new InvalidOperationException($"The selected {provider} version is already active.");
                if (string.IsNullOrEmpty(version))
                {
                    if (current is null)
                        throw new InvalidOperationException($"The {provider} provider cannot be removed.");
                    result.PreviousProviders[provider] = current;
                    result.Providers.Remove(provider);
                }
                else
                {
                    InstallLayout.ValidateSegment(version);
                    result.PreviousProviders[provider] = current ?? "";
                    result.Providers[provider] = version;
                }
            }
        }
        InstallStateStore.ValidateRecord(result);
        return result;
    }

    private static string FindHistory(string root, string component, string version)
    {
        var parent = component == "application" ? Path.Combine(root, ".history", "app")
            : Path.Combine(root, ".history", "providers", component);
        var matches = Directory.Exists(parent)
            ? Directory.EnumerateDirectories(parent, version + "-*").ToArray() : [];
        if (matches.Length != 1) throw new InvalidDataException($"The previous {component} copy is missing or ambiguous.");
        return matches[0];
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("History contains a link.");
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("History contains a link.");
            var output = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(file, output);
        }
    }

    private async Task DownloadAsync(ReleaseAsset asset, string destination,
        IProgress<(string Step, double Fraction)>? progress, CancellationToken cancellationToken)
    {
        using var response = await _client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072];
        long written = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            written += count;
            if (written > asset.Size) throw new InvalidDataException("Downloaded package exceeds expected size.");
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            sha.AppendData(buffer, 0, count);
            progress?.Report(("Downloading " + asset.Component, (double)written / asset.Size));
        }
        await output.FlushAsync(cancellationToken);
        if (written != asset.Size ||
            !Convert.ToHexString(sha.GetHashAndReset()).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("Downloaded package failed size or SHA-256 verification.");
    }
}
