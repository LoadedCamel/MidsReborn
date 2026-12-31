using System.Diagnostics;
using MidsReborn.UpdateCore;

var root = Path.GetFullPath(AppContext.BaseDirectory);
Process? launched = null;
var startupConfirmed = false;
try
{
    string? handoff = null;
    var waitPid = 0;
    var forwarded = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--finish-update" && ++i < args.Length) handoff = args[i];
        else if (args[i] == "--wait-updater-pid" && ++i < args.Length) waitPid = int.Parse(args[i]);
        else forwarded.Add(args[i]);
    }
    if (waitPid > 0)
    {
        try
        {
            using var previousUpdater = Process.GetProcessById(waitPid);
            if (!previousUpdater.WaitForExit(120000)) throw new IOException("The previous updater did not exit.");
        }
        catch (ArgumentException) { }
    }
    using var installLock = InstallStateStore.AcquireLockAsync(root).GetAwaiter().GetResult();
    InstallJournal? journal = null;
    if (InstallJournalStore.HasPending(root))
    {
        journal = InstallJournalStore.Load(root);
        if (handoff != journal.Id || journal.Phase != "swapped")
        {
            InstallJournalStore.Recover(root);
            journal = null;
        }
        else
        {
            InstallJournalStore.ReplaceUpdater(root, journal);
            InstallJournalStore.MarkLaunching(root, journal);
        }
    }
    else if (handoff is not null)
        throw new InvalidDataException("The update handoff has no pending transaction.");

    var state = journal?.Candidate ?? InstallStateStore.Load(root);
    MigrateUserdata(root);
    var app = Path.Combine(InstallLayout.AppDirectory(root), "MidsReborn.exe");
    var readyPath = Path.Combine(Path.GetTempPath(), "mids-ready-" + Guid.NewGuid().ToString("N"));
    var start = new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app)! };
    var maintainerCommand = forwarded.Count > 0 && new[]
    {
        "verify-provider-package-runtime", "verify-release-candidate",
        "verify-embedded-provider-runtime", "provider-package-runtime-info", "export-mhd-picker-inventory"
    }.Contains(forwarded[0], StringComparer.OrdinalIgnoreCase);
    start.RedirectStandardOutput = maintainerCommand;
    start.RedirectStandardError = maintainerCommand;
    start.Environment[InstallLayout.InstallRootEnvironment] = root;
    start.Environment[InstallLayout.LauncherEnvironment] = "1";
    start.Environment["MIDS_LAUNCH_READY_PATH"] = readyPath;
    foreach (var argument in forwarded) start.ArgumentList.Add(argument);
    launched = Process.Start(start) ?? throw new InvalidOperationException("Mids did not start.");
    var process = launched;
    if (maintainerCommand)
    {
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Console.Out.Write(stdout.GetAwaiter().GetResult());
        Console.Error.Write(stderr.GetAwaiter().GetResult());
        Environment.ExitCode = process.ExitCode;
        return;
    }
    var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(3);
    while (!process.HasExited && !File.Exists(readyPath) && DateTime.UtcNow < deadline)
        Thread.Sleep(100);
    var ready = File.Exists(readyPath);
    if (ready) File.Delete(readyPath);
    if (!ready)
    {
        if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
        if (journal is not null) InstallJournalStore.Recover(root);
        throw new InvalidOperationException(journal is null
            ? "Mids did not finish starting."
            : "The updated Mids did not finish starting. The previous installation was restored. Start Mids again.");
    }
    if (journal is not null) InstallJournalStore.ConfirmStartup(root, journal);
    startupConfirmed = true;
    process.WaitForExit();
}
catch (Exception error)
{
    if (!startupConfirmed)
    {
        try
        {
            if (launched is { HasExited: false })
            {
                launched.Kill(entireProcessTree: true);
                launched.WaitForExit();
            }
            using var recoveryLock = InstallStateStore.AcquireLockAsync(root).GetAwaiter().GetResult();
            if (InstallJournalStore.HasPending(root)) InstallJournalStore.Recover(root);
        }
        catch (Exception recoveryError)
        {
            error = new AggregateException(error, new InvalidOperationException(
                "Automatic recovery could not prove a complete installation. Mids will not start.", recoveryError));
        }
    }
    System.Windows.Forms.MessageBox.Show(error.Message, "Mids Launcher", System.Windows.Forms.MessageBoxButtons.OK,
        System.Windows.Forms.MessageBoxIcon.Error);
    Environment.ExitCode = 1;
}
finally { launched?.Dispose(); }

static void MigrateUserdata(string root)
{
    var destination = Path.Combine(root, "userdata");
    if (Directory.Exists(destination)) return;
    var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MidsReborn");
    var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MidsRebornUserData");
    if (!Path.GetFullPath(root).TrimEnd('\\').Equals(Path.GetFullPath(roaming).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
        !Directory.Exists(legacy))
    {
        Directory.CreateDirectory(destination);
        return;
    }
    var temporary = Path.Combine(root, ".updates", "userdata-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temporary);
    var disposable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "WebView2", "EBWebView", "Cache", "GPUCache", "Code Cache" };
    var pending = new Stack<string>();
    pending.Push(legacy);
    while (pending.TryPop(out var folder))
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            var relative = Path.GetRelativePath(legacy, entry);
            if (relative.Split(Path.DirectorySeparatorChar).Any(disposable.Contains)) continue;
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Legacy user data contains a link.");
            if ((attributes & FileAttributes.Directory) != 0) { pending.Push(entry); continue; }
            var target = Path.Combine(temporary, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = File.OpenRead(entry);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
    }
    Directory.Move(temporary, destination);
}
