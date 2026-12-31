using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MidsReborn.UpdateCore;

internal sealed class SimulatedUpdateInterruptionException(string point)
    : IOException("Injected update interruption: " + point);

public sealed class InstallJournalEntry
{
    public string Component { get; set; } = "";
    public string OldVersion { get; set; } = "";
    public string NewVersion { get; set; } = "";
    public string OldDigest { get; set; } = "";
    public string NewDigest { get; set; } = "";
}

public sealed class InstallJournal
{
    public int FormatVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Phase { get; set; } = "prepared";
    public InstallState Original { get; set; } = new();
    public InstallState Candidate { get; set; } = new();
    public List<InstallJournalEntry> Entries { get; set; } = [];
    public Dictionary<string, string> UnchangedDigests { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? UnchangedUpdaterHash { get; set; }
    public string? OldUpdaterHash { get; set; }
    public string? NewUpdaterHash { get; set; }
}

/// <summary>The sole owner of an in-place update and its crash recovery.</summary>
public static class InstallJournalStore
{
    public static bool HasPending(string root) => File.Exists(InstallLayout.PendingPath(root));

    public static InstallJournal Load(string root)
    {
        var journal = JsonSerializer.Deserialize<InstallJournal>(File.ReadAllText(InstallLayout.PendingPath(root)),
            InstallStateStore.Options) ?? throw new InvalidDataException("The pending update is empty.");
        if (journal.FormatVersion != 1 || journal.Id.Length != 32 || !journal.Id.All(Uri.IsHexDigit) ||
            journal.Phase is not ("prepared" or "swapped" or "launching" or "ready") ||
            journal.Entries.Count == 0 || journal.Entries.Select(e => e.Component)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != journal.Entries.Count)
            throw new InvalidDataException("The pending update is invalid.");
        InstallStateStore.ValidateRecord(journal.Original);
        InstallStateStore.ValidateRecord(journal.Candidate);
        if (journal.Candidate.Generation != journal.Original.Generation + 1)
            throw new InvalidDataException("The pending update generation is invalid.");
        foreach (var entry in journal.Entries)
        {
            if (entry.Component is null || entry.OldVersion is null || entry.NewVersion is null ||
                entry.OldDigest is null || entry.NewDigest is null)
                throw new InvalidDataException("The pending component entry is incomplete.");
            if (!entry.Component.Equals("application", StringComparison.OrdinalIgnoreCase))
                InstallLayout.ValidateProvider(entry.Component);
            if (entry.OldVersion.Length == 0 && entry.NewVersion.Length == 0)
                throw new InvalidDataException("The pending provider change has no old or new version.");
            if (entry.Component.Equals("application", StringComparison.OrdinalIgnoreCase) &&
                (entry.OldVersion.Length == 0 || entry.NewVersion.Length == 0))
                throw new InvalidDataException("An application update requires both versions.");
            if (entry.OldVersion.Length == 0 ? entry.OldDigest.Length != 0 : !IsHash(entry.OldDigest))
                throw new InvalidDataException("Invalid previous component digest.");
            if (entry.NewVersion.Length == 0 ? entry.NewDigest.Length != 0 : !IsHash(entry.NewDigest))
                throw new InvalidDataException("Invalid candidate component digest.");
            if (entry.OldVersion.Length != 0) InstallLayout.ValidateSegment(entry.OldVersion);
            if (entry.NewVersion.Length != 0) InstallLayout.ValidateSegment(entry.NewVersion);
            var oldVersion = entry.Component.Equals("application", StringComparison.OrdinalIgnoreCase)
                ? journal.Original.AppVersion : journal.Original.Providers.GetValueOrDefault(entry.Component) ?? "";
            var newVersion = entry.Component.Equals("application", StringComparison.OrdinalIgnoreCase)
                ? journal.Candidate.AppVersion : journal.Candidate.Providers.GetValueOrDefault(entry.Component) ?? "";
            if (entry.OldVersion != oldVersion || entry.NewVersion != newVersion)
                throw new InvalidDataException("The pending update does not match its state records.");
        }
        var changed = journal.Entries.Select(e => e.Component).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expectedUnchanged = new[] { "application", "homecoming", "rebirth", "thunderspy" }
            .Where(component => !changed.Contains(component)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (journal.UnchangedDigests is null || journal.UnchangedDigests.Count != expectedUnchanged.Count ||
            journal.UnchangedDigests.Any(pair => !expectedUnchanged.Contains(pair.Key) ||
                (journal.Original.Providers.ContainsKey(pair.Key) || pair.Key == "application"
                    ? pair.Value is null || !IsHash(pair.Value) : pair.Value is null || pair.Value.Length != 0)))
            throw new InvalidDataException("The pending update does not cover the complete installation.");
        if (changed.Contains("application") ? journal.UnchangedUpdaterHash is not null
            : journal.UnchangedUpdaterHash is null || !IsHash(journal.UnchangedUpdaterHash))
            throw new InvalidDataException("The pending update does not cover the root updater.");
        if ((journal.OldUpdaterHash is null) != (journal.NewUpdaterHash is null) ||
            (journal.OldUpdaterHash is not null &&
             (!journal.Entries.Any(e => e.Component.Equals("application", StringComparison.OrdinalIgnoreCase)) ||
              !IsHash(journal.OldUpdaterHash) || !IsHash(journal.NewUpdaterHash!))))
            throw new InvalidDataException("The pending updater replacement is invalid.");
        return journal;
    }

    public static void Write(string root, InstallJournal journal)
    {
        Fault("before-journal-" + journal.Phase);
        InstallStateStore.WriteJsonAtomically(InstallLayout.PendingPath(root), journal);
        Fault("after-journal-" + journal.Phase);
    }

    public static void Swap(string root, InstallJournal journal)
    {
        if (journal.Phase != "prepared") throw new InvalidOperationException("Update is already being installed.");
        foreach (var entry in journal.Entries)
        {
            var live = Live(root, entry.Component);
            var backup = Backup(root, journal, entry);
            var stage = Stage(root, journal, entry.Component);
            if (Directory.Exists(backup) || DirectoryDigest(live) != entry.OldDigest ||
                DirectoryDigest(stage) != entry.NewDigest)
                throw new InvalidDataException($"{entry.Component} changed after staging.");
            if (entry.OldVersion.Length != 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                Fault("before-backup-" + entry.Component);
                Directory.Move(live, backup);
                Fault("after-backup-" + entry.Component);
            }
            if (entry.NewVersion.Length != 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(live)!);
                Fault("before-activate-" + entry.Component);
                Directory.Move(stage, live);
                Fault("after-activate-" + entry.Component);
            }
        }
        journal.Phase = "swapped";
        Write(root, journal);
    }

    public static void ReplaceUpdater(string root, InstallJournal journal)
    {
        if (journal.OldUpdaterHash is null) return;
        var live = InstallLayout.UpdaterPath(root);
        var backup = Path.Combine(root, ".history", "updater", journal.Id + ".exe");
        var staged = Path.Combine(root, ".updates", journal.Id, "Updater.exe");
        if (File.Exists(backup) || HashFile(live) != journal.OldUpdaterHash ||
            HashFile(staged) != journal.NewUpdaterHash)
            throw new InvalidDataException("The updater changed after staging.");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        Fault("before-backup-updater");
        File.Move(live, backup);
        Fault("after-backup-updater");
        Fault("before-activate-updater");
        File.Move(staged, live);
        Fault("after-activate-updater");
    }

    public static void MarkLaunching(string root, InstallJournal journal)
    {
        if (journal.Phase != "swapped") throw new InvalidOperationException("Update handoff is not ready.");
        if (journal.Entries.Any(e => DirectoryDigest(Live(root, e.Component)) != e.NewDigest) ||
            (journal.NewUpdaterHash is not null && HashFile(InstallLayout.UpdaterPath(root)) != journal.NewUpdaterHash))
            throw new InvalidDataException("The installed update failed final verification.");
        VerifyUnchanged(root, journal);
        InstallStateStore.ValidateFiles(root, journal.Candidate);
        journal.Phase = "launching";
        Write(root, journal);
    }

    public static void ConfirmStartup(string root, InstallJournal journal)
    {
        if (journal.Phase != "launching") throw new InvalidOperationException("No update is starting.");
        journal.Phase = "ready";
        Write(root, journal);
        CommitReady(root, journal);
    }

    public static void Recover(string root)
    {
        if (!HasPending(root)) return;
        var journal = Load(root);
        if (journal.Phase == "ready") { CommitReady(root, journal); return; }
        foreach (var entry in journal.Entries.AsEnumerable().Reverse())
        {
            var live = Live(root, entry.Component);
            var backup = Backup(root, journal, entry);
            if (entry.OldVersion.Length == 0)
            {
                if (Directory.Exists(backup))
                    throw new InvalidDataException($"The {entry.Component} addition has an unexpected backup.");
                if (Directory.Exists(live))
                {
                    if (DirectoryDigest(live) != entry.NewDigest)
                        throw new InvalidDataException($"The added {entry.Component} files are corrupt.");
                    Directory.Delete(live, recursive: true);
                }
                continue;
            }
            if (Directory.Exists(backup))
            {
                if (DirectoryDigest(backup) != entry.OldDigest)
                    throw new InvalidDataException($"The {entry.Component} recovery copy is corrupt.");
                if (Directory.Exists(live)) Directory.Delete(live, recursive: true);
                Fault("before-restore-" + entry.Component);
                Directory.Move(backup, live);
                Fault("after-restore-" + entry.Component);
            }
            else if (DirectoryDigest(live) != entry.OldDigest)
                throw new InvalidDataException($"The {entry.Component} recovery copy is missing.");
        }
        if (journal.OldUpdaterHash is not null)
        {
            var live = InstallLayout.UpdaterPath(root);
            var backup = Path.Combine(root, ".history", "updater", journal.Id + ".exe");
            if (File.Exists(backup))
            {
                if (HashFile(backup) != journal.OldUpdaterHash)
                    throw new InvalidDataException("The updater recovery copy is corrupt.");
                if (File.Exists(live)) File.Delete(live);
                Fault("before-restore-updater");
                File.Move(backup, live);
                Fault("after-restore-updater");
            }
            else if (HashFile(live) != journal.OldUpdaterHash)
                throw new InvalidDataException("The updater recovery copy is missing.");
        }
        VerifyUnchanged(root, journal);
        InstallStateStore.WriteAtomically(root, journal.Original);
        File.Delete(InstallLayout.PendingPath(root));
        CleanupStaging(root, journal.Id);
    }

    private static void CommitReady(string root, InstallJournal journal)
    {
        foreach (var entry in journal.Entries)
            if (DirectoryDigest(Live(root, entry.Component)) != entry.NewDigest)
                throw new InvalidDataException($"The active {entry.Component} files are incomplete.");
        if (journal.NewUpdaterHash is not null && HashFile(InstallLayout.UpdaterPath(root)) != journal.NewUpdaterHash)
            throw new InvalidDataException("The active updater is incomplete.");
        VerifyUnchanged(root, journal);
        Fault("before-state-write");
        InstallStateStore.WriteAtomically(root, journal.Candidate);
        Fault("after-state-write");
        File.Delete(InstallLayout.PendingPath(root));
        CleanupStaging(root, journal.Id);
        try { PruneHistory(root, journal.Candidate); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void PruneHistory(string root, InstallState state)
    {
        var app = Path.Combine(root, ".history", "app");
        Prune(app, state.PreviousAppVersion);
        var providers = Path.Combine(root, ".history", "providers");
        if (Directory.Exists(providers))
            foreach (var directory in Directory.EnumerateDirectories(providers))
                Prune(directory, state.PreviousProviders.GetValueOrDefault(Path.GetFileName(directory)));
        var updater = Path.Combine(root, ".history", "updater");
        if (Directory.Exists(updater))
        {
            foreach (var file in Directory.EnumerateFiles(updater, "*.exe"))
                if (state.PreviousAppVersion is null ||
                    !File.Exists(Path.Combine(app, state.PreviousAppVersion + "-" + Path.GetFileNameWithoutExtension(file), "MidsReborn.exe")))
                    File.Delete(file);
        }
    }

    public static string DirectoryDigest(string directory)
    {
        if (!Directory.Exists(directory)) return "";
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("An installation component is a link.");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("An installation component contains a link.");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                else files.Add(entry);
            }
        }
        foreach (var file in files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/').ToLowerInvariant();
            sha.AppendData(Encoding.UTF8.GetBytes(relative + "\n"));
            using var input = File.OpenRead(file);
            sha.AppendData(SHA256.HashData(input));
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    public static string HashFile(string path) => File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";

    private static string Live(string root, string component) =>
        component.Equals("application", StringComparison.OrdinalIgnoreCase)
            ? InstallLayout.AppDirectory(root) : InstallLayout.ProviderDirectory(root, component);
    public static void VerifyUnchanged(string root, InstallJournal journal)
    {
        foreach (var (component, digest) in journal.UnchangedDigests)
            if (DirectoryDigest(Live(root, component)) != digest)
                throw new InvalidDataException($"The unchanged {component} component changed during the transaction.");
        if (journal.UnchangedUpdaterHash is not null &&
            HashFile(InstallLayout.UpdaterPath(root)) != journal.UnchangedUpdaterHash)
            throw new InvalidDataException("The unchanged updater changed during the transaction.");
    }
    private static string Stage(string root, InstallJournal journal, string component) =>
        Path.Combine(root, ".updates", journal.Id, component);
    private static string Backup(string root, InstallJournal journal, InstallJournalEntry entry) =>
        entry.OldVersion.Length == 0
            ? Path.Combine(root, ".history", "providers", InstallLayout.ValidateProvider(entry.Component),
                "absent-" + journal.Id)
            : InstallLayout.HistoryDirectory(root, entry.Component, entry.OldVersion, journal.Id);
    private static bool IsHash(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);
    private static void CleanupStaging(string root, string id)
    {
        var path = Path.Combine(root, ".updates", id);
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private static void Prune(string path, string? version)
    {
        if (!Directory.Exists(path)) return;
        var directories = Directory.EnumerateDirectories(path).ToArray();
        var keep = version is null ? null : directories
            .Where(directory => Path.GetFileName(directory).StartsWith(version + "-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault();
        foreach (var directory in directories)
        {
            if (directory == keep) continue;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
                Directory.Delete(directory, recursive: true);
        }
    }
    private static void Fault(string point)
    {
        if (Environment.GetEnvironmentVariable("MIDS_UPDATE_FAULT") == point)
            throw new SimulatedUpdateInterruptionException(point);
    }
}
