using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MidsReborn.UpdateCore;

var scratch = Path.Combine(Path.GetTempPath(), "mids-updater-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
try
{
    var appBytes = await Package("application", "4.0.0.2", ("MidsReborn.exe", "app-two"),
        ("Updater.exe", "updater-two"));
    var providerBytes = await Package("Homecoming", "1.1", ("homecoming.mrbdb", "provider-two"));
    var assets = new[] { Asset("application", "4.0.0.2", appBytes), Asset("Homecoming", "1.1", providerBytes) };
    var transaction = new InstallTransaction(new HttpClient(new PackageHandler(new Dictionary<string, byte[]>
    {
        ["application"] = appBytes, ["Homecoming"] = providerBytes
    })));
    var root = Path.Combine(scratch, "normal");
    Seed(root);
    var closeCalled = false;
    var combined = await transaction.ApplyAsync(root, assets, Validate, _ =>
    {
        closeCalled = true;
        Check(InstallJournalStore.DirectoryDigest(InstallLayout.AppDirectory(root)) != "", "App was closed before staging.");
        return Task.CompletedTask;
    });
    Check(closeCalled && InstallJournalStore.HasPending(root), "Combined update was not journaled.");
    Check(InstallStateStore.Load(root).AppVersion == "4.0.0.1", "State changed before startup confirmation.");
    Complete(root, combined);
    var updated = InstallStateStore.Load(root);
    Check(updated.AppVersion == "4.0.0.2" && updated.Providers["Homecoming"] == "1.1" &&
        File.ReadAllText(InstallLayout.UpdaterPath(root)) == "updater-two", "Combined update failed.");

    await Expect<InvalidDataException>(() => transaction.RollbackAsync(root, "Homecoming",
        (_, _, _) => throw new InvalidDataException("Incompatible rollback.")));
    Check(InstallStateStore.Load(root).Providers["Homecoming"] == "1.1", "Incompatible rollback changed files.");
    Complete(root, await transaction.RollbackAsync(root, "Homecoming", Validate));
    Check(InstallStateStore.Load(root).Providers["Homecoming"] == "1.0" &&
        InstallStateStore.Load(root).AppVersion == "4.0.0.2", "Independent provider rollback failed.");
    Complete(root, await transaction.RollbackAsync(root, "application", Validate));
    Check(InstallStateStore.Load(root).AppVersion == "4.0.0.1" &&
        File.ReadAllText(InstallLayout.UpdaterPath(root)) == "updater-one", "App rollback failed.");
    Check(Directory.EnumerateDirectories(Path.Combine(root, ".history", "app")).Count() == 1 &&
        Directory.EnumerateDirectories(Path.Combine(root, ".history", "providers", "homecoming")).Count() == 1,
        "History did not retain exactly one previous copy per changed component.");

    var providerOnly = Path.Combine(scratch, "provider-only");
    Seed(providerOnly);
    Complete(providerOnly, await transaction.ApplyAsync(providerOnly, [assets[1]], Validate));
    Check(InstallStateStore.Load(providerOnly).AppVersion == "4.0.0.1" &&
        InstallStateStore.Load(providerOnly).Providers["Homecoming"] == "1.1", "Provider-only update failed.");
    var appOnly = Path.Combine(scratch, "app-only");
    Seed(appOnly);
    Complete(appOnly, await transaction.ApplyAsync(appOnly, [assets[0]], Validate));
    Check(InstallStateStore.Load(appOnly).AppVersion == "4.0.0.2" &&
        InstallStateStore.Load(appOnly).Providers["Homecoming"] == "1.0", "App-only update failed.");

    var noProvider = Path.Combine(scratch, "no-provider");
    Seed(noProvider, allProviders: false, includeHomecoming: false);
    Check(InstallStateStore.Load(noProvider).Providers.Count == 0,
        "An empty provider selection was rejected.");
    var incompleteSelection = InstallStateStore.Load(noProvider);
    incompleteSelection.Providers["Homecoming"] = "1.0";
    ExpectSync<InvalidDataException>(() => InstallStateStore.ValidateFiles(noProvider, incompleteSelection));
    Complete(noProvider, await transaction.ApplyAsync(noProvider, [assets[0]], Validate));
    Check(InstallStateStore.Load(noProvider).AppVersion == "4.0.0.2" &&
        InstallStateStore.Load(noProvider).Providers.Count == 0,
        "App-only update required a provider.");
    Complete(noProvider, await transaction.ApplyAsync(noProvider, [assets[1]], Validate));
    Check(InstallStateStore.Load(noProvider).Providers["Homecoming"] == "1.1",
        "First Homecoming installation failed.");
    Complete(noProvider, await transaction.RollbackAsync(noProvider, "Homecoming", Validate));
    Check(InstallStateStore.Load(noProvider).Providers.Count == 0 &&
        !Directory.Exists(InstallLayout.ProviderDirectory(noProvider, "Homecoming")),
        "First Homecoming rollback did not restore the empty installation.");
    foreach (var point in new[] { "before-activate-Homecoming", "after-activate-Homecoming" })
    {
        var interruptedFirstInstall = Path.Combine(scratch, "first-homecoming-" + point);
        Seed(interruptedFirstInstall, allProviders: false, includeHomecoming: false);
        try
        {
            Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", point);
            await Expect<IOException>(() => transaction.ApplyAsync(interruptedFirstInstall, [assets[1]], Validate));
        }
        finally { Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null); }
        InstallJournalStore.Recover(interruptedFirstInstall);
        Check(InstallStateStore.Load(interruptedFirstInstall).Providers.Count == 0 &&
              !Directory.Exists(InstallLayout.ProviderDirectory(interruptedFirstInstall, "Homecoming")),
            "Interrupted first Homecoming installation was not removed at " + point);
    }
    foreach (var point in new[] { "before-backup-homecoming", "after-backup-homecoming" })
    {
        var interruptedFirstRollback = Path.Combine(scratch, "first-homecoming-" + point);
        Seed(interruptedFirstRollback, allProviders: false, includeHomecoming: false);
        Complete(interruptedFirstRollback, await transaction.ApplyAsync(interruptedFirstRollback, [assets[1]], Validate));
        try
        {
            Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", point);
            await Expect<IOException>(() => transaction.RollbackAsync(interruptedFirstRollback, "Homecoming", Validate));
        }
        finally { Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null); }
        InstallJournalStore.Recover(interruptedFirstRollback);
        Check(InstallStateStore.Load(interruptedFirstRollback).Providers["Homecoming"] == "1.1" &&
              File.Exists(Path.Combine(InstallLayout.ProviderDirectory(interruptedFirstRollback, "Homecoming"),
                  "homecoming.mrbdb")),
            "Interrupted first Homecoming rollback was not restored at " + point);
    }

    var homecomingOnly = Path.Combine(scratch, "homecoming-only");
    Seed(homecomingOnly, allProviders: false);
    Complete(homecomingOnly, await transaction.ApplyAsync(homecomingOnly, assets, Validate));
    Check(InstallStateStore.Load(homecomingOnly).Providers.Count == 1 &&
        InstallStateStore.Load(homecomingOnly).Providers["Homecoming"] == "1.1" &&
        InstallStateStore.Load(homecomingOnly).AppVersion == "4.0.0.2" &&
        !Directory.Exists(InstallLayout.ProviderDirectory(homecomingOnly, "Rebirth")),
        "An app and Homecoming update required unreleased providers.");
    var rebirthBytes = await Package("Rebirth", "1.0", ("rebirth.mrbdb", "rebirth-one"));
    var rebirthTransaction = new InstallTransaction(new HttpClient(new PackageHandler(new Dictionary<string, byte[]>
    {
        ["Rebirth"] = rebirthBytes
    })));
    Complete(homecomingOnly, await rebirthTransaction.ApplyAsync(homecomingOnly,
        [Asset("Rebirth", "1.0", rebirthBytes)], (candidate, staged, _) =>
        {
            Check(candidate.Providers.ContainsKey("Rebirth") &&
                File.Exists(Path.Combine(staged["Rebirth"], "rebirth.mrbdb")),
                "The new provider was not staged and selected.");
            return Task.CompletedTask;
        }));
    Check(InstallStateStore.Load(homecomingOnly).Providers["Rebirth"] == "1.0" &&
        InstallStateStore.Load(homecomingOnly).PreviousProviders["Rebirth"] == "",
        "The first Rebirth installation did not record its absent previous state.");
    Complete(homecomingOnly, await rebirthTransaction.RollbackAsync(homecomingOnly, "Rebirth", Validate));
    Check(!InstallStateStore.Load(homecomingOnly).Providers.ContainsKey("Rebirth") &&
        !Directory.Exists(InstallLayout.ProviderDirectory(homecomingOnly, "Rebirth")) &&
        InstallStateStore.Load(homecomingOnly).PreviousProviders["Rebirth"] == "1.0",
        "Rollback of a newly installed provider did not restore absence.");
    Complete(homecomingOnly, await rebirthTransaction.RollbackAsync(homecomingOnly, "Rebirth", Validate));
    Check(InstallStateStore.Load(homecomingOnly).Providers["Rebirth"] == "1.0",
        "Rollback did not restore the removed provider.");
    foreach (var point in new[] { "before-activate-Rebirth", "after-activate-Rebirth" })
    {
        var interruptedAddition = Path.Combine(scratch, "add-" + point);
        Seed(interruptedAddition, allProviders: false);
        try
        {
            Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", point);
            await Expect<IOException>(() => rebirthTransaction.ApplyAsync(interruptedAddition,
                [Asset("Rebirth", "1.0", rebirthBytes)], Validate));
        }
        finally { Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null); }
        InstallJournalStore.Recover(interruptedAddition);
        Check(!InstallStateStore.Load(interruptedAddition).Providers.ContainsKey("Rebirth") &&
            !Directory.Exists(InstallLayout.ProviderDirectory(interruptedAddition, "Rebirth")),
            "Interrupted provider addition was not removed at " + point);
    }
    foreach (var point in new[] { "before-backup-rebirth", "after-backup-rebirth" })
    {
        var interruptedRemoval = Path.Combine(scratch, "remove-" + point);
        Seed(interruptedRemoval, allProviders: false);
        Complete(interruptedRemoval, await rebirthTransaction.ApplyAsync(interruptedRemoval,
            [Asset("Rebirth", "1.0", rebirthBytes)], Validate));
        try
        {
            Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", point);
            await Expect<IOException>(() => rebirthTransaction.RollbackAsync(interruptedRemoval, "Rebirth", Validate));
        }
        finally { Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null); }
        InstallJournalStore.Recover(interruptedRemoval);
        Check(InstallStateStore.Load(interruptedRemoval).Providers["Rebirth"] == "1.0" &&
            File.Exists(Path.Combine(InstallLayout.ProviderDirectory(interruptedRemoval, "Rebirth"), "rebirth.mrbdb")),
            "Interrupted provider removal was not restored at " + point);
    }

    var corrupt = Path.Combine(scratch, "corrupt");
    Seed(corrupt);
    await Expect<CryptographicException>(() => transaction.ApplyAsync(corrupt,
        [Asset("application", "4.0.0.2", appBytes, new string('0', 64))], Validate));
    Check(!InstallJournalStore.HasPending(corrupt) && InstallStateStore.Load(corrupt).AppVersion == "4.0.0.1",
        "Corrupt download affected the installation.");
    var incompleteBytes = await Package("application", "4.0.0.2", ("MidsReborn.exe", "app-two"));
    var incomplete = new InstallTransaction(new HttpClient(new PackageHandler(new Dictionary<string, byte[]>
    {
        ["application"] = incompleteBytes
    })));
    await Expect<InvalidDataException>(() => incomplete.ApplyAsync(corrupt,
        [Asset("application", "4.0.0.2", incompleteBytes)], Validate));
    using (var cancelled = new CancellationTokenSource())
    {
        await Expect<OperationCanceledException>(() => transaction.ApplyAsync(corrupt, [assets[0]],
            (_, _, _) => { cancelled.Cancel(); return Task.CompletedTask; },
            cancellationToken: cancelled.Token));
    }
    Check(!InstallJournalStore.HasPending(corrupt) && InstallStateStore.Load(corrupt).AppVersion == "4.0.0.1",
        "Cancelled or incomplete staging changed the installation.");
    var failedCommit = Path.Combine(scratch, "failed-commit");
    Seed(failedCommit);
    await Expect<InvalidDataException>(() => transaction.ApplyAsync(failedCommit, [assets[0]], Validate,
        _ =>
        {
            var stagedApp = Directory.EnumerateDirectories(Path.Combine(failedCommit, ".updates"))
                .Select(path => Path.Combine(path, "application"))
                .Single(Directory.Exists);
            File.WriteAllText(Path.Combine(stagedApp, "MidsReborn.exe"), "altered after validation");
            return Task.CompletedTask;
        }));
    Check(!InstallJournalStore.HasPending(failedCommit) &&
        InstallStateStore.Load(failedCommit).AppVersion == "4.0.0.1" &&
        File.ReadAllText(Path.Combine(InstallLayout.AppDirectory(failedCommit), "MidsReborn.exe")) == "app-one",
        "An ordinary commit failure did not restore the old installation immediately.");

    using (var key = RSA.Create(2048))
    {
        var signed = ReleaseManifestSigner.Sign(new ReleaseManifest { Updates = [assets[0]] }, key, "check");
        ReleaseManifestSigner.Verify(signed, _ => key.ExportSubjectPublicKeyInfoPem());
        var envelope = JsonSerializer.Deserialize<SignedReleaseManifest>(signed)!;
        envelope.PayloadBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("{}"));
        ExpectSync<CryptographicException>(() => ReleaseManifestSigner.Verify(
            JsonSerializer.Serialize(envelope), _ => key.ExportSubjectPublicKeyInfoPem()));
    }
    var badHeader = new MruMetadata
    {
        Component = "application", Version = "4.0.0.3", ProviderSchema = 11,
        Files = [new MruFile("../escape", 1, new string('0', 64))]
    };
    var badPackage = Path.Combine(scratch, "bad-path.mru");
    await using (var output = File.Create(badPackage))
    {
        await output.WriteAsync("MRU2"u8.ToArray());
        var header = JsonSerializer.SerializeToUtf8Bytes(badHeader);
        await output.WriteAsync(BitConverter.GetBytes(header.Length));
        await output.WriteAsync(header);
    }
    await Expect<InvalidDataException>(() => MruPackage.ReadMetadataAsync(badPackage));

    var points = new[]
    {
        "before-journal-prepared", "after-journal-prepared",
        "before-backup-application", "after-backup-application", "before-activate-application", "after-activate-application",
        "before-backup-Homecoming", "after-backup-Homecoming", "before-activate-Homecoming", "after-activate-Homecoming",
        "before-journal-swapped", "after-journal-swapped",
        "before-backup-updater", "after-backup-updater", "before-activate-updater", "after-activate-updater",
        "before-journal-launching", "after-journal-launching", "before-journal-ready", "after-journal-ready",
        "before-state-write", "after-state-write"
    };
    for (var i = 0; i < points.Length; i++)
    {
        var faultRoot = Path.Combine(scratch, "fault-" + i);
        Seed(faultRoot);
        var point = points[i];
        try
        {
            Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", point);
            try
            {
                var journal = await transaction.ApplyAsync(faultRoot, assets, Validate);
                InstallJournalStore.ReplaceUpdater(faultRoot, journal);
                InstallJournalStore.MarkLaunching(faultRoot, journal);
                InstallJournalStore.ConfirmStartup(faultRoot, journal);
                throw new Exception("The fault was not reached: " + point);
            }
            catch (IOException error) when (error.Message.Contains("Injected update interruption")) { }
        }
        finally { Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null); }
        InstallJournalStore.Recover(faultRoot);
        Check(!InstallJournalStore.HasPending(faultRoot), "Recovery left a pending journal: " + point);
        var expectedNew = point is "after-journal-ready" or "before-state-write" or "after-state-write";
        var recovered = InstallStateStore.Load(faultRoot);
        Check(recovered.AppVersion == (expectedNew ? "4.0.0.2" : "4.0.0.1") &&
            recovered.Providers["Homecoming"] == (expectedNew ? "1.1" : "1.0"),
            "Recovery selected a mixed version at " + point);
        Check(File.ReadAllText(InstallLayout.UpdaterPath(faultRoot)) ==
            (expectedNew ? "updater-two" : "updater-one"), "Updater recovery failed at " + point);
    }
    var damaged = Path.Combine(scratch, "damaged-history");
    Seed(damaged);
    Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", "after-backup-application");
    await Expect<IOException>(() => transaction.ApplyAsync(damaged, assets, Validate));
    Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null);
    var damagedJournal = InstallJournalStore.Load(damaged);
    var backup = InstallLayout.HistoryDirectory(damaged, "application", "4.0.0.1", damagedJournal.Id);
    File.WriteAllText(Path.Combine(backup, "MidsReborn.exe"), "corrupt");
    await Expect<InvalidDataException>(() => Task.Run(() => InstallJournalStore.Recover(damaged)));
    Check(InstallJournalStore.HasPending(damaged), "Corrupt recovery copy was incorrectly accepted.");

    var altered = Path.Combine(scratch, "altered-journal");
    Seed(altered);
    var alteredJournal = await transaction.ApplyAsync(altered, [assets[1]], Validate);
    var pendingPath = InstallLayout.PendingPath(altered);
    var originalJson = File.ReadAllText(pendingPath);
    File.WriteAllText(pendingPath, originalJson.Replace("\"Component\": \"Homecoming\"",
        "\"Component\": \"../escape\""));
    await Expect<InvalidDataException>(() => Task.Run(() => InstallJournalStore.Recover(altered)));
    File.WriteAllText(pendingPath, originalJson);
    InstallJournalStore.Recover(altered);
    var alteredUnchanged = Path.Combine(scratch, "altered-unchanged");
    Seed(alteredUnchanged);
    var alteredUnchangedJournal = await transaction.ApplyAsync(alteredUnchanged, [assets[1]], Validate);
    File.WriteAllText(Path.Combine(InstallLayout.ProviderDirectory(alteredUnchanged, "Rebirth"), "rebirth.mrbdb"), "changed");
    await Expect<InvalidDataException>(() => Task.Run(() =>
        InstallJournalStore.MarkLaunching(alteredUnchanged, alteredUnchangedJournal)));
    await Expect<InvalidDataException>(() => Task.Run(() => InstallJournalStore.Recover(alteredUnchanged)));
    Check(InstallJournalStore.HasPending(alteredUnchanged), "An altered untouched provider passed recovery.");
    Console.WriteLine($"Updater checks passed: empty install, first Homecoming add/remove, later provider add/remove, app-only, provider-only, combined updates, rollback, package rejection, and {points.Length + 8} interruption points.");
}
finally
{
    Environment.SetEnvironmentVariable("MIDS_UPDATE_FAULT", null);
    if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
}

static Task Validate(InstallState candidate, IReadOnlyDictionary<string, string> staged, CancellationToken _)
{
    if (staged.TryGetValue("application", out var app) &&
        (!File.Exists(Path.Combine(app, "MidsReborn.exe")) || !File.Exists(Path.Combine(app, "Updater.exe"))))
        throw new InvalidDataException("Incomplete app package.");
    if (staged.TryGetValue("Homecoming", out var provider) &&
        !File.Exists(Path.Combine(provider, "homecoming.mrbdb")))
        throw new InvalidDataException("Incomplete provider package.");
    if (!candidate.AppVersion.StartsWith("4.0."))
        throw new InvalidDataException("Incompatible selection.");
    return Task.CompletedTask;
}

static void Complete(string root, InstallJournal journal)
{
    InstallJournalStore.ReplaceUpdater(root, journal);
    InstallJournalStore.MarkLaunching(root, journal);
    InstallJournalStore.ConfirmStartup(root, journal);
}

static void Seed(string root, bool allProviders = true, bool includeHomecoming = true)
{
    var app = InstallLayout.AppDirectory(root);
    var provider = InstallLayout.ProviderDirectory(root, "Homecoming");
    Directory.CreateDirectory(app);
    if (includeHomecoming) Directory.CreateDirectory(provider);
    File.WriteAllText(Path.Combine(app, "MidsReborn.exe"), "app-one");
    File.WriteAllText(InstallLayout.UpdaterPath(root), "updater-one");
    if (includeHomecoming) File.WriteAllText(Path.Combine(provider, "homecoming.mrbdb"), "provider-one");
    foreach (var name in allProviders ? new[] { "Rebirth", "ThunderSpy" } : [])
    {
        var directory = InstallLayout.ProviderDirectory(root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name.ToLowerInvariant() + ".mrbdb"), name);
    }
    var initial = new InstallState { AppVersion = "4.0.0.1", Generation = 1 };
    if (includeHomecoming) initial.Providers["Homecoming"] = "1.0";
    if (allProviders)
    {
        initial.Providers["Rebirth"] = "1.0";
        initial.Providers["ThunderSpy"] = "1.0";
    }
    InstallStateStore.WriteAtomically(root, initial);
}

static async Task<byte[]> Package(string component, string version, params (string Name, string Content)[] files)
{
    var source = Path.Combine(Path.GetTempPath(), "mids-package-source-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(source);
    var output = source + ".mru";
    try
    {
        foreach (var (name, content) in files) File.WriteAllText(Path.Combine(source, name), content);
        await MruPackage.CreateAsync(source, output, component, version, 11);
        return await File.ReadAllBytesAsync(output);
    }
    finally
    {
        if (File.Exists(output)) File.Delete(output);
        Directory.Delete(source, recursive: true);
    }
}

static ReleaseAsset Asset(string component, string version, byte[] bytes, string? hash = null) => new()
{
    Component = component, Version = version, ProviderSchema = 11,
    DownloadUrl = $"https://github.com/example/MidsReborn/releases/download/check/{component}.mru",
    Size = bytes.Length, Sha256 = hash ?? Convert.ToHexString(SHA256.HashData(bytes))
};

static async Task Expect<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static void ExpectSync<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class PackageHandler(IReadOnlyDictionary<string, byte[]> packages) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var component = Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(packages[component])
        });
    }
}
