using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace MidsReborn.Packager;

internal sealed record ReleaseIdentity(string FileVersion, string Tag);

internal sealed record PackageRequest(
    string RepositoryRoot, string OutputDirectory, string ProvidersRoot,
    string ReleaseTag, bool Application, IReadOnlyList<ProviderId> Providers);

internal sealed record InstallationRequest(
    string RepositoryRoot, string PackageDirectory, string ProvidersRoot,
    string OutputDirectory, bool Development, IReadOnlyList<ProviderId> InitialProviders);

internal sealed record ManifestRequest(
    string PackageDirectory, string DownloadBaseUrl, string? PreviousManifest,
    string PrivateKeyPem, string? KeyPassword, bool InitialManifest);

internal static class ReleasePackageBuilder
{
    public static string? FindRepository()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "MidsReborn.sln")) &&
                    File.Exists(Path.Combine(directory.FullName, "app", "MidsReborn", "Version.props")))
                    return directory.FullName;
        }
        return null;
    }

    public static async Task<ReleaseIdentity> ReadIdentityAsync(string repository, CancellationToken token)
    {
        var output = await RunAsync(repository, token, "dotnet", "msbuild",
            Path.Combine(repository, "app", "MidsReborn", "MidsReborn.csproj"),
            "-getProperty:MidsExpectedFileVersion", "-getProperty:ExpectedReleaseTag");
        using var document = JsonDocument.Parse(output);
        var properties = document.RootElement.GetProperty("Properties");
        return new ReleaseIdentity(
            properties.GetProperty("MidsExpectedFileVersion").GetString()!,
            properties.GetProperty("ExpectedReleaseTag").GetString()!);
    }

    public static async Task<IReadOnlyList<string>> CreatePackagesAsync(PackageRequest request,
        IProgress<string> progress, CancellationToken token)
    {
        var repository = Path.GetFullPath(request.RepositoryRoot);
        var identity = await ReadIdentityAsync(repository, token);
        if (!request.Application && request.Providers.Count == 0)
            throw new InvalidDataException("Select at least one component.");
        InstallLayout.ValidateSegment(request.ReleaseTag);
        if (request.Application && request.ReleaseTag != identity.Tag)
            throw new InvalidDataException($"The application release tag must be {identity.Tag}.");
        if (request.Providers.Distinct().Count() != request.Providers.Count ||
            request.Providers.Any(provider => !ProviderStorageLayout.OfficialProviders.Contains(provider)))
            throw new InvalidDataException("Select each official provider at most once.");
        var providerBundles = new Dictionary<ProviderId, (string Source, ProviderManifest Manifest)>();
        foreach (var provider in request.Providers)
        {
            var source = Path.Combine(Path.GetFullPath(request.ProvidersRoot),
                ProviderStorageLayout.GetProviderFolderName(provider));
            var database = Path.Combine(source, ProviderStorageLayout.GetPackageFileName(provider));
            var bundle = await new ProviderPackageReader().VerifyArchiveIntegrityAsync(database);
            if (bundle.Provider != provider || bundle.DevelopmentPackage ||
                bundle.SchemaVersion != ProviderManifest.CurrentSchemaVersion ||
                bundle.LocalDatabase.LocallyModified || bundle.LocalDatabase.IsCustom)
                throw new InvalidDataException($"{provider} is not a validated release bundle.");
            ValidateProviderAssets(provider, source);
            providerBundles.Add(provider, (source, bundle));
        }

        var output = Path.GetFullPath(request.OutputDirectory);
        if (File.Exists(output) ||
            (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()))
            throw new InvalidOperationException("Choose a new or empty output folder. Existing release files will not be overwritten.");
        var parent = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(parent);
        var staging = output + ".staging-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        var completed = false;
        try
        {
            var packages = new List<string>();
            if (request.Application)
            {
                progress.Report("Publishing the official application and updater…");
                var appPublish = Path.Combine(staging, "_work", "app");
                var updaterPublish = Path.Combine(staging, "_work", "updater");
                await RunAsync(repository, token, "dotnet", "publish",
                    Path.Combine(repository, "app", "MidsReborn", "MidsReborn.csproj"),
                    "-c", "Release", "-r", "win-x64", "--self-contained", "false",
                    "-m:1", "-p:Platform=x64", "-p:AssembleVisualStudioInstallation=false",
                    "-p:OfficialBuild=true", "-p:ReleaseTag=" + identity.Tag,
                    "-o", appPublish);
                await RunAsync(repository, token, "dotnet", "publish",
                    Path.Combine(repository, "updater", "Updater", "Updater.csproj"),
                    "-c", "Release", "-r", "win-x64", "--self-contained", "false",
                    "-p:PublishSingleFile=true", "-p:DebugType=None", "-o", updaterPublish);
                var exe = Path.Combine(appPublish, "MidsReborn.exe");
                if (!File.Exists(exe) ||
                    FileVersionInfo.GetVersionInfo(exe).FileVersion != identity.FileVersion)
                    throw new InvalidDataException("The published application version differs from Version.props.");
                File.Copy(Path.Combine(updaterPublish, "Updater.exe"), Path.Combine(appPublish, "Updater.exe"));
                var package = Path.Combine(staging, "midsreborn-" + request.ReleaseTag + ".mru");
                await MruPackage.CreateAsync(appPublish, package, "application",
                    identity.FileVersion, ProviderManifest.CurrentSchemaVersion, includeFile: IncludeApplicationFile,
                    cancellationToken: token);
                await VerifyPackageAsync(package, staging, token);
                packages.Add(package);
                progress.Report("Application package verified.");
            }
            foreach (var provider in request.Providers)
            {
                token.ThrowIfCancellationRequested();
                var name = ProviderStorageLayout.GetProviderFolderName(provider);
                progress.Report($"Validating {name}…");
                var (source, bundle) = providerBundles[provider];
                var package = Path.Combine(staging, name + "-" + bundle.PackageVersion + ".mru");
                await MruPackage.CreateAsync(source, package, name,
                    bundle.PackageVersion, bundle.SchemaVersion, bundle.MinimumApplicationVersion,
                    cancellationToken: token);
                await VerifyPackageAsync(package, staging, token);
                packages.Add(package);
                progress.Report($"{name} package verified.");
            }
            var work = Path.Combine(staging, "_work");
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            if (Directory.Exists(output)) Directory.Delete(output);
            Directory.Move(staging, output);
            completed = true;
            progress.Report("Packages created locally and verified. Upload them manually before publishing the manifest.");
            return packages.Select(path => Path.Combine(output, Path.GetFileName(path))).ToArray();
        }
        finally
        {
            if (!completed && Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    public static async Task<IReadOnlyList<string>> CreateInstallationAsync(InstallationRequest request,
        IProgress<string> progress, CancellationToken token)
    {
        var repository = Path.GetFullPath(request.RepositoryRoot);
        var identity = await ReadIdentityAsync(repository, token);
        if (request.InitialProviders.Distinct().Count() != request.InitialProviders.Count ||
            request.InitialProviders.Any(provider => !ProviderStorageLayout.OfficialProviders.Contains(provider)))
            throw new InvalidDataException("Select each official provider at most once.");
        var output = Path.GetFullPath(request.OutputDirectory);
        if (File.Exists(output) ||
            (Directory.Exists(output) && (Directory.EnumerateFileSystemEntries(output).Any() ||
                (File.GetAttributes(output) & FileAttributes.ReparsePoint) != 0)))
            throw new InvalidOperationException("Choose a new or empty installation output folder.");
        if (!request.Development && !Directory.Exists(request.PackageDirectory))
            throw new DirectoryNotFoundException("Select the folder containing the release .mru packages.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var staging = output + ".staging-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        var complete = false;
        try
        {
            var work = Path.Combine(staging, "_work");
            var app = Path.Combine(work, "app");
            var launcher = Path.Combine(work, "launcher");
            var updater = Path.Combine(work, "updater");
            var providers = Path.Combine(work, "providers");
            var configuration = request.Development ? "Debug" : "Release";
            if (request.Development)
            {
                progress.Report("Publishing the development application and updater…");
                providers = Path.GetFullPath(request.ProvidersRoot);
                await RunAsync(repository, token, "dotnet", "publish",
                    Path.Combine(repository, "app", "MidsReborn", "MidsReborn.csproj"),
                    "-c", configuration, "-r", "win-x64", "--self-contained", "false",
                    "-m:1", "-p:Platform=x64", "-p:AssembleVisualStudioInstallation=false", "-o", app);
                await RunAsync(repository, token, "dotnet", "publish",
                    Path.Combine(repository, "updater", "Updater", "Updater.csproj"),
                    "-c", configuration, "-r", "win-x64", "--self-contained", "false",
                    "-p:PublishSingleFile=true", "-p:DebugType=None", "-o", updater);
            }
            else
            {
                progress.Report("Verifying and extracting the application update package…");
                var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in Directory.GetFiles(request.PackageDirectory, "*.mru")
                             .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                {
                    var metadata = await MruPackage.ReadMetadataAsync(path, token);
                    if (!packages.TryAdd(metadata.Component, path))
                        throw new InvalidDataException($"More than one {metadata.Component} package was found.");
                }
                if (!packages.TryGetValue("application", out var applicationPackage))
                    throw new InvalidDataException("Create an application .mru package first.");
                var application = await MruPackage.ExtractAsync(applicationPackage, app, token);
                if (application.Version != identity.FileVersion ||
                    application.ProviderSchema != ProviderManifest.CurrentSchemaVersion ||
                    !File.Exists(Path.Combine(app, "MidsReborn.exe")) ||
                    !File.Exists(Path.Combine(app, "Updater.exe")))
                    throw new InvalidDataException("The application package does not match this Mids source version.");
                updater = app;
                foreach (var provider in request.InitialProviders)
                {
                    var name = ProviderStorageLayout.GetProviderFolderName(provider);
                    if (!packages.TryGetValue(name, out var package))
                        throw new InvalidDataException($"Create the {name} .mru package before including it in an installation.");
                    progress.Report($"Verifying and extracting {name}…");
                    var extracted = await MruPackage.ExtractAsync(package, Path.Combine(providers, name), token);
                    if (extracted.Component != name)
                        throw new InvalidDataException($"The {name} package has the wrong component identity.");
                }
            }
            progress.Report("Publishing the stable launcher…");
            await RunAsync(repository, token, "dotnet", "publish",
                Path.Combine(repository, "updater", "MidsReborn.Launcher", "MidsReborn.Launcher.csproj"),
                "-c", configuration, "-r", "win-x64", "--self-contained", "false",
                "-p:PublishSingleFile=true", "-p:DebugType=None", "-o", launcher);
            var layout = Path.Combine(staging, "install-layout");
            progress.Report("Validating and assembling the installation…");
            var arguments = new List<string>
            {
                "run", "--project", Path.Combine(repository, "maintainer-tools", "MidsReborn.InstallTools", "MidsReborn.InstallTools.csproj"),
                "-c", configuration, "--", request.Development ? "init-dev-install" : "init-install",
                app, launcher, updater, providers, identity.FileVersion, layout
            };
            arguments.AddRange(request.InitialProviders.Select(provider => provider.ToString()));
            await RunAsync(repository, token, "dotnet", arguments.ToArray());
            var results = new List<string> { layout };
            if (!request.Development)
            {
                var zip = Path.Combine(staging, "MidsReborn-" + identity.Tag + ".zip");
                progress.Report("Creating the ZIP from the verified installer layout…");
                await Task.Run(() => ZipFile.CreateFromDirectory(layout, zip, CompressionLevel.Optimal, false), token);
                using var archive = ZipFile.OpenRead(zip);
                var archived = archive.Entries.Where(entry => entry.Name.Length > 0)
                    .Select(entry => entry.FullName.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var installed = Directory.EnumerateFiles(layout, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(layout, path).Replace('\\', '/'))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!archived.SetEquals(installed))
                    throw new InvalidDataException("The ZIP does not contain the same files as the installer layout.");
                results.Add(zip);
            }
            Directory.Delete(work, recursive: true);
            if (Directory.Exists(output)) Directory.Delete(output);
            Directory.Move(staging, output);
            complete = true;
            progress.Report(request.Development
                ? "Development test installation created. Start its root MidsLauncher.exe."
                : "Installer layout and matching ZIP created locally. No files were uploaded.");
            return results.Select(path => Path.Combine(output, Path.GetFileName(path))).ToArray();
        }
        finally
        {
            if (!complete && Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    public static Task<string> CreateManifestAsync(ManifestRequest request,
        IProgress<string> progress, CancellationToken token) =>
        CreateManifestAsync(request, progress, TrustedReleaseManifestKeyRegistry.Resolve, token);

    internal static async Task<string> CreateManifestAsync(ManifestRequest request,
        IProgress<string> progress, Func<string, string?> trustedKey, CancellationToken token)
    {
        var directory = Path.GetFullPath(request.PackageDirectory);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        var packagePaths = Directory.GetFiles(directory, "*.mru", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (packagePaths.Length == 0) throw new InvalidDataException("No .mru packages were found in the selected folder.");
        var manifestPath = Path.Combine(directory, "update_manifest.json");
        if (File.Exists(manifestPath))
            throw new IOException("This folder already has an update_manifest.json. Choose an unfinished package folder.");
        if (!request.InitialManifest && (string.IsNullOrWhiteSpace(request.PreviousManifest) ||
                                         !File.Exists(request.PreviousManifest)))
            throw new InvalidDataException("Select the preceding signed manifest, or mark this as the first 4.0 manifest.");
        var downloadBase = ValidateDownloadBaseUrl(request.DownloadBaseUrl);
        var manifest = request.InitialManifest
            ? new ReleaseManifest()
            : ReleaseManifestSigner.Verify(await File.ReadAllTextAsync(request.PreviousManifest!, token), trustedKey);
        var components = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packagePaths)
        {
            token.ThrowIfCancellationRequested();
            var metadata = await MruPackage.ReadMetadataAsync(package, token);
            if (!components.Add(metadata.Component))
                throw new InvalidDataException($"More than one package was found for {metadata.Component}.");
            progress.Report($"Verifying {Path.GetFileName(package)} locally…");
            await VerifyPackageAsync(package, directory, token);
            AddManifestEntry(manifest, metadata, package, downloadBase);
        }
        if (request.InitialManifest && !components.Contains("application"))
            throw new InvalidDataException("The first 4.0 manifest must include an application package.");
        ValidateCombination(manifest);
        if (!File.Exists(request.PrivateKeyPem))
            throw new FileNotFoundException("Select the trusted manifest signing key.", request.PrivateKeyPem);
        using var rsa = RSA.Create();
        var pem = await File.ReadAllTextAsync(request.PrivateKeyPem, token);
        if (string.IsNullOrEmpty(request.KeyPassword)) rsa.ImportFromPem(pem);
        else rsa.ImportFromEncryptedPem(pem, request.KeyPassword);
        var keyId = ReleaseManifestSigner.CreateKeyId(rsa);
        if (trustedKey(keyId) is null)
            throw new InvalidDataException("The signing key is not trusted by this Mids build. Add its public key, then rebuild Mids and Updater.");
        var signed = ReleaseManifestSigner.Sign(manifest, rsa, keyId);
        ReleaseManifestSigner.Verify(signed, trustedKey);
        var temporary = Path.Combine(directory, ".update_manifest-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, signed, token);
            File.Move(temporary, manifestPath);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        progress.Report("Signed manifest created locally. Publish it manually after checking the public download links.");
        return manifestPath;
    }

    private static string ValidateDownloadBaseUrl(string value)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
            !uri.AbsolutePath.EndsWith('/') || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidDataException("Enter the public GitHub release asset folder URL, ending with '/'.");
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[2] != "releases" || parts[3] != "download" ||
            parts.Take(2).Append(parts[4]).Any(part => part is "." or ".." || part.Length == 0))
            throw new InvalidDataException("The URL must identify one GitHub repository and release tag.");
        return uri.AbsoluteUri;
    }

    private static void AddManifestEntry(ReleaseManifest manifest, MruMetadata metadata,
        string package, string downloadBase)
    {
        using var input = File.OpenRead(package);
        var sha = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        var previous = manifest.Updates.FirstOrDefault(item =>
            item.Component.Equals(metadata.Component, StringComparison.OrdinalIgnoreCase));
        if (previous is not null && previous.Version == metadata.Version && previous.Sha256 != sha)
            throw new InvalidDataException($"Published {metadata.Component} {metadata.Version} has different bytes.");
        if (previous is not null) manifest.Updates.Remove(previous);
        manifest.Updates.Add(new ReleaseAsset
        {
            Component = metadata.Component, Version = metadata.Version,
            DownloadUrl = downloadBase + Uri.EscapeDataString(Path.GetFileName(package)),
            Size = input.Length, Sha256 = sha, ProviderSchema = metadata.ProviderSchema,
            MinimumAppVersion = metadata.MinimumAppVersion
        });
    }

    private static void ValidateCombination(ReleaseManifest manifest)
    {
        ReleaseManifestSigner.Validate(manifest);
        var app = manifest.Updates.FirstOrDefault(item => item.Component == "application")
            ?? throw new InvalidDataException("The manifest must include the application.");
        var appVersion = Version.Parse(app.Version);
        foreach (var provider in manifest.Updates.Where(item => item.Component != "application"))
            if (Version.Parse(provider.MinimumAppVersion) > appVersion)
                throw new InvalidDataException($"{provider.Component} requires a newer application.");
    }

    private static async Task VerifyPackageAsync(string package, string staging, CancellationToken token)
    {
        var verify = Path.Combine(staging, ".verify-" + Guid.NewGuid().ToString("N"));
        try { await MruPackage.ExtractAsync(package, verify, token); }
        finally { if (Directory.Exists(verify)) Directory.Delete(verify, recursive: true); }
    }

    private static bool IncludeApplicationFile(string path)
    {
        var top = path.Split('/')[0];
        if (new[] { "Databases", "providers", "userdata", ".updates", ".history", "Backup",
                    "Staging", "Patches", "Logs" }.Contains(top, StringComparer.OrdinalIgnoreCase))
            return false;
        var name = Path.GetFileName(path);
        return !name.EndsWith(".mrbdb", StringComparison.OrdinalIgnoreCase) &&
               !name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) &&
               !name.Equals("BuildPreferences.json", StringComparison.OrdinalIgnoreCase) &&
               !name.StartsWith("appSettings", StringComparison.OrdinalIgnoreCase) &&
               !name.StartsWith("MRBBootstrap", StringComparison.OrdinalIgnoreCase) &&
               !name.StartsWith("New_MRBBootstrap", StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateProviderAssets(ProviderId provider, string directory)
    {
        if (provider != ProviderId.Homecoming) return;
        foreach (var required in new[] { "Powers", "Powersets" })
        {
            var path = Path.Combine(directory, "Assets", required);
            if (!Directory.Exists(path) || !Directory.EnumerateFiles(path, "*.png").Any())
                throw new InvalidDataException($"Homecoming is missing {required} images.");
        }
    }

    private static async Task<string> RunAsync(string directory, CancellationToken token,
        string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory, RedirectStandardOutput = true,
            RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{file} failed: {error}\n{output}".Trim());
        return output;
    }
}
