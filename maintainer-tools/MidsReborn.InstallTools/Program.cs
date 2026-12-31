using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

try
{
    switch (args[0])
    {
        case "sync-vs-install" when args.Length == 3:
            await SynchronizeVisualStudioInstallAsync(args[1], args[2]);
            Console.WriteLine("Visual Studio installation layout refreshed.");
            break;
        case "init-install" when args.Length >= 7:
            await InitializeInstallAsync(args[1], args[2], args[3], args[4], args[5], args[6], false,
                ParseInitialProviders(args[7..]));
            Console.WriteLine("Fresh 4.0 installation layout created.");
            break;
        case "init-dev-install" when args.Length >= 7:
            await InitializeInstallAsync(args[1], args[2], args[3], args[4], args[5], args[6], true,
                ParseInitialProviders(args[7..]));
            Console.WriteLine("Fresh 4.0 development layout created.");
            break;
        default:
            throw new ArgumentException("Unknown internal install-tool command.");
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = 1;
}
static bool IncludeApplicationFile(string path)
{
    var top = path.Split('/')[0];
    if (new[] { "Databases", "providers", "userdata", ".updates", ".history", "Backup", "Staging", "Patches", "Logs" }
        .Contains(top, StringComparer.OrdinalIgnoreCase)) return false;
    var name = Path.GetFileName(path);
    return !name.EndsWith(".mrbdb", StringComparison.OrdinalIgnoreCase) &&
           !name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) &&
           !name.Equals("BuildPreferences.json", StringComparison.OrdinalIgnoreCase) &&
           !name.StartsWith("appSettings", StringComparison.OrdinalIgnoreCase) &&
           !name.StartsWith("MRBBootstrap", StringComparison.OrdinalIgnoreCase) &&
           !name.StartsWith("New_MRBBootstrap", StringComparison.OrdinalIgnoreCase);
}

static async Task SynchronizeVisualStudioInstallAsync(string installRoot, string providersRoot)
{
    var root = Path.GetFullPath(installRoot);
    if (!root.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Contains("bin", StringComparer.OrdinalIgnoreCase) ||
        !File.Exists(Path.Combine(InstallLayout.AppDirectory(root), "MidsReborn.exe")))
        throw new InvalidDataException("The Visual Studio bin/current application is missing.");
    if (File.Exists(InstallLayout.PendingPath(root)))
        throw new InvalidDataException("A pending update must be recovered through MidsLauncher.exe before F5.");
    if (!File.Exists(Path.Combine(root, "MidsLauncher.exe")) || !File.Exists(InstallLayout.UpdaterPath(root)))
        throw new InvalidDataException("The Visual Studio launcher or updater is missing.");

    var source = Path.Combine(Path.GetFullPath(providersRoot), "Homecoming");
    var package = Path.Combine(source, "homecoming.mrbdb");
    var manifest = await new ProviderPackageReader().VerifyArchiveIntegrityAsync(package);
    if (manifest.Provider != ProviderId.Homecoming || manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
        throw new InvalidDataException("Homecoming needs a current-schema database for Visual Studio.");
    ValidateProviderAssets(ProviderId.Homecoming, source);
    var appVersion = FileVersionInfo.GetVersionInfo(Path.Combine(InstallLayout.AppDirectory(root), "MidsReborn.exe")).FileVersion;
    if (!Version.TryParse(appVersion, out var app) ||
        !Version.TryParse(manifest.MinimumApplicationVersion, out var minimum) || minimum > app)
        throw new InvalidDataException("Homecoming is incompatible with the Visual Studio application build.");

    var destination = InstallLayout.ProviderDirectory(root, "homecoming");
    var staging = Path.Combine(root, ".vs-homecoming-staging");
    var backup = Path.Combine(root, ".vs-homecoming-previous");
    if (Directory.Exists(backup))
    {
        if (!Directory.Exists(destination)) Directory.Move(backup, destination);
        else Directory.Delete(backup, recursive: true);
    }
    if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
    CopyTree(source, staging, _ => true);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    if (Directory.Exists(destination)) Directory.Move(destination, backup);
    try { Directory.Move(staging, destination); }
    catch
    {
        if (Directory.Exists(backup)) Directory.Move(backup, destination);
        throw;
    }
    var state = new InstallState
    {
        Generation = 1,
        AppVersion = appVersion,
        Providers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["homecoming"] = manifest.PackageVersion }
    };
    InstallStateStore.WriteAtomically(root, state);
    if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
    Directory.CreateDirectory(Path.Combine(root, "userdata"));
    Directory.CreateDirectory(Path.Combine(root, ".updates"));
    Directory.CreateDirectory(Path.Combine(root, ".history"));
}

static IReadOnlyList<ProviderId> ParseInitialProviders(string[] names)
{
    var providers = new List<ProviderId>();
    foreach (var name in names)
    {
        if (!Enum.TryParse<ProviderId>(name, ignoreCase: true, out var provider) ||
            !ProviderStorageLayout.OfficialProviders.Contains(provider) || providers.Contains(provider))
            throw new InvalidDataException($"Invalid or repeated initial provider: {name}");
        providers.Add(provider);
    }
    return providers;
}

static async Task InitializeInstallAsync(string appPublish, string launcherPublish, string updaterPublish, string providersRoot,
    string appVersion, string destination, bool development, IReadOnlyCollection<ProviderId> providers)
{
    InstallLayout.ValidateSegment(appVersion);
    var root = Path.GetFullPath(destination);
    foreach (var protectedRoot in new[]
             {
                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
             }.Where(path => !string.IsNullOrWhiteSpace(path)))
    {
        var prefix = Path.GetFullPath(protectedRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (root.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("In-app updates require a per-user writable installation directory.");
    }
    if (File.Exists(InstallLayout.StatePath(root)))
        throw new InvalidOperationException("The target already contains an active installation.");
    if (!File.Exists(Path.Combine(appPublish, "MidsReborn.exe")) ||
        !File.Exists(Path.Combine(updaterPublish, "Updater.exe")) ||
        !File.Exists(Path.Combine(launcherPublish, "MidsLauncher.exe")))
        throw new InvalidDataException("Published application, updater, or launcher is missing.");
    var initialExecutableVersion = FileVersionInfo.GetVersionInfo(Path.Combine(appPublish, "MidsReborn.exe")).FileVersion;
    if (initialExecutableVersion != appVersion)
        throw new InvalidDataException($"Initial version {appVersion} differs from the published executable {initialExecutableVersion}.");
    var state = new InstallState { AppVersion = appVersion, Generation = 1 };
    var providerSources = new Dictionary<ProviderId, (string Source, string Version)>();
    foreach (var provider in providers)
    {
        var name = ProviderStorageLayout.GetProviderFolderName(provider);
        var source = Path.Combine(providersRoot, ProviderStorageLayout.GetProviderFolderName(provider));
        var packagePath = Path.Combine(source, ProviderStorageLayout.GetPackageFileName(provider));
        var manifest = await new ProviderPackageReader().VerifyArchiveIntegrityAsync(packagePath);
        if (manifest.Provider != provider || (!development && manifest.DevelopmentPackage) ||
            manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion ||
            (!development && (manifest.LocalDatabase.IsCustom || manifest.LocalDatabase.LocallyModified)))
            throw new InvalidDataException($"The {name} initial package is not a validated release.");
        if (!Version.TryParse(manifest.MinimumApplicationVersion, out var minimum) ||
            !Version.TryParse(appVersion, out var initialAppVersion) || minimum > initialAppVersion)
            throw new InvalidDataException($"The {name} initial package is incompatible with Mids {appVersion}.");
        ValidateProviderAssets(provider, source);
        providerSources[provider] = (source, manifest.PackageVersion);
        state.Providers[name] = manifest.PackageVersion;
    }
    var appDestination = InstallLayout.AppDirectory(root);
    CopyTree(appPublish, appDestination, path => IncludeApplicationFile(path) &&
        !Path.GetFileName(path).Equals("Updater.exe", StringComparison.OrdinalIgnoreCase));
    File.Copy(Path.Combine(launcherPublish, "MidsLauncher.exe"), Path.Combine(root, "MidsLauncher.exe"));
    File.Copy(Path.Combine(updaterPublish, "Updater.exe"), InstallLayout.UpdaterPath(root));
    Directory.CreateDirectory(Path.Combine(root, "providers"));
    foreach (var (provider, (source, _)) in providerSources)
        CopyTree(source, InstallLayout.ProviderDirectory(root, ProviderStorageLayout.GetProviderFolderName(provider)), _ => true);
    Directory.CreateDirectory(Path.Combine(root, ".updates"));
    Directory.CreateDirectory(Path.Combine(root, ".history"));
    await File.WriteAllTextAsync(Path.Combine(appDestination, ".mru-metadata.json"),
        JsonSerializer.Serialize(new MruMetadata
        {
            Component = "application", Version = appVersion,
            ProviderSchema = ProviderManifest.CurrentSchemaVersion,
            Files = [new MruFile("MidsReborn.exe", new FileInfo(Path.Combine(appDestination, "MidsReborn.exe")).Length,
                Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(appDestination, "MidsReborn.exe")))).ToLowerInvariant())]
        }));
    InstallStateStore.WriteAtomically(root, state);
}

static void CopyTree(string source, string destination, Func<string, bool> include)
{
    var fullSource = Path.GetFullPath(source);
    if (!Directory.Exists(fullSource)) throw new DirectoryNotFoundException(fullSource);
    var pending = new Stack<string>();
    pending.Push(fullSource);
    while (pending.TryPop(out var folder))
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            var relative = Path.GetRelativePath(fullSource, path).Replace('\\', '/');
            if (!include(relative) && (File.GetAttributes(path) & FileAttributes.Directory) == 0) continue;
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Installation source contains a link: {path}");
            if ((attributes & FileAttributes.Directory) != 0) { pending.Push(path); continue; }
            var target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: false);
        }
    }
}

static void ValidateProviderAssets(ProviderId provider, string directory)
{
    if (provider != ProviderId.Homecoming) return;
    foreach (var required in new[] { "Powers", "Powersets" })
    {
        var path = Path.Combine(directory, "Assets", required);
        if (!Directory.Exists(path) || !Directory.EnumerateFiles(path, "*.png").Any())
            throw new InvalidDataException($"Homecoming release is missing {required} images.");
    }
}
