using MidsReborn.Data;
using SkiaSharp;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed record CustomDatabaseImportResult(
    InstalledDatabaseDescriptor Database,
    bool ReplacedExisting,
    bool MigratedLegacyLayout,
    IReadOnlyCollection<string> Warnings);

public sealed class CustomDatabaseImportConflictException(InstalledDatabaseDescriptor existing)
    : InvalidOperationException($"Custom database '{existing.DisplayName}' ({existing.DatabaseId}) is already installed.")
{
    public InstalledDatabaseDescriptor Existing { get; } = existing;
}

public sealed class CustomDatabaseImportService
{
    private readonly string? _reviewBackupRoot;

    public CustomDatabaseImportService(string? reviewBackupRoot = null) =>
        _reviewBackupRoot = reviewBackupRoot;

    public async Task<CustomDatabaseImportResult> MigrateModifiedOfficialSlotAsync(
        string sourcePackagePath,
        CancellationToken cancellationToken = default)
    {
        var sourcePath = Path.GetFullPath(sourcePackagePath);
        var reader = new ProviderPackageReader();
        if (reader.TryReadManifestForInspection(sourcePath, out var sourceManifest, out _) &&
            sourceManifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion &&
            sourceManifest.LocalDatabase.LocallyModified)
        {
            RejectReparsePoint(sourcePath);
            var backup = await BackupForReviewAsync(
                sourcePath, Path.Combine(Path.GetDirectoryName(sourcePath)!, "Assets"),
                sourceManifest.SchemaVersion, cancellationToken).ConfigureAwait(false);
            throw new InvalidDataException(
                $"The schema-{sourceManifest.SchemaVersion} locally modified provider database is preserved at '{sourcePath}'. " +
                $"A review backup is at '{backup}'. Review the edits against a schema-{ProviderManifest.CurrentSchemaVersion} provider database before importing them.");
        }
        var package = await reader.ReadAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        if (!package.Manifest.DevelopmentPackage || !package.Manifest.LocalDatabase.LocallyModified)
            throw new InvalidDataException("The selected official slot does not contain a locally modified development database.");

        var sourceHash = DatabaseSessionManager.ComputePackageHash(sourcePath);
        var local = package.Manifest.LocalDatabase;
        var now = DateTimeOffset.UtcNow.ToString("O");
        var displayName = string.IsNullOrWhiteSpace(local.DisplayName)
            ? package.Manifest.Provider + " Custom"
            : local.DisplayName;
        local.DatabaseId = $"custom:{Guid.NewGuid():D}";
        local.DisplayName = displayName;
        local.LocallyModified = true;
        local.Kind = local.Kind == CustomDatabaseKind.Unspecified ? CustomDatabaseKind.PersonalVariant : local.Kind;
        local.BaseProvider = local.BaseProvider == ProviderId.Unknown ? package.Manifest.Provider : local.BaseProvider;
        local.ParentDatabaseId = $"official:{package.Manifest.Provider.ToString().ToLowerInvariant()}";
        local.ParentDisplayName = package.Manifest.Provider.ToString();
        local.ParentPackageVersion = string.IsNullOrWhiteSpace(local.BasePackageVersion)
            ? package.Manifest.PackageVersion
            : local.BasePackageVersion;
        local.ParentContentSha256 = string.IsNullOrWhiteSpace(local.BasePackageSha256)
            ? sourceHash
            : local.BasePackageSha256;
        local.CreatedAtUtc = now;
        local.ModifiedAtUtc = now;

        var temporaryBundle = Path.Combine(Path.GetTempPath(), "MidsReborn", "LegacyDatabaseMigration", Guid.NewGuid().ToString("N"));
        var assetsRoot = Path.Combine(temporaryBundle, "Assets");
        Directory.CreateDirectory(assetsRoot);
        try
        {
            foreach (var asset in package.Assets)
            {
                var relative = asset.Path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                if (relative.StartsWith("Assets" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    relative = relative[("Assets".Length + 1)..];
                var rootPrefix = Path.GetFullPath(assetsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var target = Path.GetFullPath(Path.Combine(rootPrefix, relative));
                if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
                    !target.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Embedded asset path '{asset.Path}' is not a safe PNG path.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, asset.Content, cancellationToken).ConfigureAwait(false);
            }
            package.Assets.Clear();
            package.Manifest.Sections.RemoveAll(section => section.EntryPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase));
            var temporaryPackage = Path.Combine(temporaryBundle, "migration.mrbdb");
            await new ProviderPackageWriter().WriteAtomicAsync(package, temporaryPackage, cancellationToken).ConfigureAwait(false);
            return await ImportAsync(temporaryBundle, replaceExistingId: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { if (Directory.Exists(temporaryBundle)) Directory.Delete(temporaryBundle, recursive: true); }
            catch (IOException) { }
        }
    }

    public async Task<CustomDatabaseImportResult> ImportAsync(
        string sourcePath,
        bool replaceExistingId,
        CancellationToken cancellationToken = default)
    {
        var source = ResolveSource(sourcePath);
        RejectReparsePoint(source.PackagePath);
        var reader = new ProviderPackageReader();
        if (reader.TryReadManifestForInspection(source.PackagePath, out var sourceManifest, out _) &&
            sourceManifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion &&
            sourceManifest.DevelopmentPackage && sourceManifest.LocalDatabase.IsCustom)
        {
            var backup = await BackupForReviewAsync(
                source.PackagePath, source.AssetsPath, sourceManifest.SchemaVersion,
                cancellationToken).ConfigureAwait(false);
            throw new InvalidDataException(
                $"This schema-{sourceManifest.SchemaVersion} custom database is preserved at '{source.PackagePath}'. " +
                $"A review backup of its package and companion Assets is at '{backup}'. Review its edits against a schema-{ProviderManifest.CurrentSchemaVersion} database. " +
                "Automatic conversion could misapply custom power or enhancement changes.");
        }
        var package = await reader.ReadAsync(source.PackagePath, cancellationToken)
            .ConfigureAwait(false);
        var warnings = new List<string>();
        NormalizeLegacyMetadata(package, source.PackagePath, warnings);
        var embeddedAssets = package.Assets.ToArray();
        if (embeddedAssets.Length > 0)
        {
            package.Assets.Clear();
            package.Manifest.Sections.RemoveAll(section =>
                section.EntryPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase));
            warnings.Add("Embedded legacy assets were moved into the managed companion Assets folder.");
        }
        ValidateCustomPackage(package);
        var compiler = new ProviderPackageRuntimeCompiler();
        RequireValid(compiler.CompileEmbeddedSnapshot(
            package, package.Runtime, RuntimeCompilationOptions.Development, cancellationToken));

        var id = package.Manifest.LocalDatabase.DatabaseId;
        var installed = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath);
        var existing = installed.FirstOrDefault(item =>
            item.DatabaseId.Equals(id, StringComparison.OrdinalIgnoreCase) && !item.IsLegacyLayout);
        if (existing is not null && !replaceExistingId)
            throw new CustomDatabaseImportConflictException(existing);

        var desiredName = LocalDatabaseEditSession.CreateSafeName(
            string.IsNullOrWhiteSpace(package.Manifest.LocalDatabase.DisplayName)
                ? Path.GetFileNameWithoutExtension(source.PackagePath)
                : package.Manifest.LocalDatabase.DisplayName);
        var destinationBundle = existing?.BundleRoot ?? CreateUniqueBundlePath(desiredName);
        var packageFileName = Path.GetFileName(destinationBundle) + ".mrbdb";
        var destinationPackage = Path.Combine(destinationBundle, packageFileName);
        var staging = destinationBundle + ".import-" + Guid.NewGuid().ToString("N");
        var rollback = destinationBundle + ".rollback-" + Guid.NewGuid().ToString("N");

        try
        {
            Directory.CreateDirectory(staging);
            if (existing is not null && Directory.Exists(destinationBundle))
            {
                var previous = Path.Combine(staging, ".previous");
                Directory.CreateDirectory(previous);
                File.Copy(existing.PackagePath, Path.Combine(previous, packageFileName), overwrite: true);
                var previousAssets = Path.Combine(destinationBundle, "Assets");
                if (Directory.Exists(previousAssets))
                    await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                        previousAssets, Path.Combine(previous, "Assets"), true, cancellationToken).ConfigureAwait(false);
            }

            var stagedPackage = Path.Combine(staging, packageFileName);
            await new ProviderPackageWriter().WriteAtomicAsync(
                package, stagedPackage, cancellationToken).ConfigureAwait(false);
            foreach (var asset in embeddedAssets)
                await WriteLegacyAssetAsync(
                    Path.Combine(staging, "Assets"), asset, cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(source.AssetsPath))
                await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                    source.AssetsPath, Path.Combine(staging, "Assets"), true, cancellationToken).ConfigureAwait(false);
            else if (embeddedAssets.Length == 0)
                warnings.Add("The imported database has no companion Assets folder; missing images will use the unknown icon.");

            var roundTrip = await new ProviderPackageReader().ReadAsync(stagedPackage, cancellationToken).ConfigureAwait(false);
            ValidateCustomPackage(roundTrip);
            RequireValid(compiler.CompileEmbeddedSnapshot(
                roundTrip, roundTrip.Runtime, RuntimeCompilationOptions.Development, cancellationToken));

            if (Directory.Exists(destinationBundle)) Directory.Move(destinationBundle, rollback);
            Directory.Move(staging, destinationBundle);
            if (Directory.Exists(rollback)) Directory.Delete(rollback, recursive: true);
        }
        catch
        {
            if (Directory.Exists(destinationBundle) && Directory.Exists(rollback)) Directory.Delete(destinationBundle, recursive: true);
            if (Directory.Exists(rollback)) Directory.Move(rollback, destinationBundle);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            throw;
        }

        var descriptor = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
            .First(item => item.DatabaseId.Equals(id, StringComparison.OrdinalIgnoreCase) &&
                           Path.GetFullPath(item.PackagePath).Equals(Path.GetFullPath(destinationPackage), StringComparison.OrdinalIgnoreCase));
        return new CustomDatabaseImportResult(descriptor, existing is not null, source.LegacyFlat, warnings);
    }

    private static void NormalizeLegacyMetadata(
        ProviderPackage package,
        string sourcePackagePath,
        ICollection<string> warnings)
    {
        var local = package.Manifest.LocalDatabase;
        if (!package.Manifest.DevelopmentPackage || !local.LocallyModified)
            return;

        var changed = false;
        var sourceHash = DatabaseSessionManager.ComputePackageHash(sourcePackagePath);
        if (string.IsNullOrWhiteSpace(local.DatabaseId))
        {
            local.DatabaseId = $"custom:{Guid.NewGuid():D}";
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(local.DisplayName))
        {
            local.DisplayName = Path.GetFileNameWithoutExtension(sourcePackagePath);
            changed = true;
        }
        if (local.Kind == CustomDatabaseKind.Unspecified)
        {
            local.Kind = CustomDatabaseKind.PersonalVariant;
            changed = true;
        }
        if (local.BaseProvider == ProviderId.Unknown)
        {
            local.BaseProvider = package.Manifest.Provider;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(local.BasePackageVersion))
        {
            local.BasePackageVersion = package.Manifest.PackageVersion;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(local.BasePackageSha256))
        {
            local.BasePackageSha256 = sourceHash;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(local.ParentDatabaseId))
        {
            local.ParentDatabaseId = $"official:{local.BaseProvider.ToString().ToLowerInvariant()}";
            local.ParentDisplayName = local.BaseProvider.ToString();
            local.ParentPackageVersion = local.BasePackageVersion;
            local.ParentContentSha256 = local.BasePackageSha256;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(local.CreatedAtUtc))
        {
            local.CreatedAtUtc = !string.IsNullOrWhiteSpace(local.ModifiedAtUtc)
                ? local.ModifiedAtUtc
                : DateTimeOffset.UtcNow.ToString("O");
            changed = true;
        }

        if (changed)
            warnings.Add("Legacy custom metadata was upgraded with a stable database ID and explicit provenance.");
    }

    private static async Task WriteLegacyAssetAsync(
        string assetsRoot,
        PackageAsset asset,
        CancellationToken cancellationToken)
    {
        var relative = asset.Path.Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);
        if (relative.StartsWith("Assets" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            relative = relative[("Assets".Length + 1)..];
        var rootPrefix = Path.GetFullPath(assetsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var destination = Path.GetFullPath(Path.Combine(rootPrefix, relative));
        if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
            !destination.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Embedded asset path '{asset.Path}' is not a safe PNG path.");
        try
        {
            using var input = new MemoryStream(asset.Content, writable: false);
            using var codec = SKCodec.Create(input);
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png)
                throw new InvalidDataException($"Embedded asset '{asset.Path}' does not contain PNG image data.");
            var decodedBytes = checked((long)codec.Info.Width * codec.Info.Height * 4L);
            if (codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
                decodedBytes > AssetSession.DecodedImageBudgetBytes)
                throw new InvalidDataException(
                    $"Embedded asset '{asset.Path}' exceeds the 64-MiB decoded-image safety limit.");
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or OverflowException)
        {
            throw new InvalidDataException($"Embedded asset '{asset.Path}' is not a readable PNG.", exception);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllBytesAsync(destination, asset.Content, cancellationToken).ConfigureAwait(false);
    }

    private static (string PackagePath, string AssetsPath, bool LegacyFlat) ResolveSource(string sourcePath)
    {
        var full = Path.GetFullPath(sourcePath);
        if (Directory.Exists(full))
        {
            RejectReparsePoint(full);
            var packages = Directory.EnumerateFiles(full, "*.mrbdb", SearchOption.TopDirectoryOnly).ToArray();
            if (packages.Length != 1)
                throw new InvalidDataException("A custom database bundle must contain exactly one top-level .mrbdb file.");
            return (packages[0], Path.Combine(full, "Assets"), false);
        }
        if (!File.Exists(full) || !full.EndsWith(".mrbdb", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("Select a custom database bundle folder or .mrbdb file.", full);
        return (full, Path.Combine(Path.GetDirectoryName(full)!, "Assets"), true);
    }

    private static void ValidateCustomPackage(ProviderPackage package)
    {
        var local = package.Manifest.LocalDatabase;
        if (!package.Manifest.DevelopmentPackage || !local.LocallyModified ||
            !local.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The selected package is not an unsigned custom Mids database.");
        if (package.Manifest.Provider is not (ProviderId.Homecoming or ProviderId.Rebirth or ProviderId.Thunderspy))
            throw new InvalidDataException("The custom database uses an unsupported runtime provider.");
        if (package.Manifest.Signature.Length != 0 || !string.IsNullOrWhiteSpace(package.Manifest.PublicKeyId))
            throw new InvalidDataException("Custom databases must be unsigned.");
        if (package.Assets.Count != 0)
            throw new InvalidDataException("Custom database assets must be supplied in the companion Assets folder.");
    }

    private static string CreateUniqueBundlePath(string safeName)
    {
        Directory.CreateDirectory(DatabaseTrustPolicy.CustomDatabaseRoot);
        var candidate = Path.Combine(DatabaseTrustPolicy.CustomDatabaseRoot, safeName);
        var suffix = 2;
        while (Directory.Exists(candidate) || File.Exists(candidate))
            candidate = Path.Combine(DatabaseTrustPolicy.CustomDatabaseRoot, $"{safeName}-{suffix++}");
        return candidate;
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Import source '{path}' uses a link or reparse point.");
    }

    private async Task<string> BackupForReviewAsync(
        string sourcePackagePath,
        string sourceAssetsPath,
        int schemaVersion,
        CancellationToken cancellationToken)
    {
        var backupRoot = Path.GetFullPath(_reviewBackupRoot ??
            Path.Combine(AppDataPaths.UserDataRoot, "DatabaseSchemaBackups"));
        var sourceDirectory = Path.GetFullPath(Path.GetDirectoryName(sourcePackagePath)!);
        var sourcePrefix = sourceDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (backupRoot.Equals(sourceDirectory, StringComparison.OrdinalIgnoreCase) ||
            backupRoot.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The schema review backup folder must be outside the source database bundle.");

        Directory.CreateDirectory(backupRoot);
        var name = $"schema-{schemaVersion}-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
        var staging = Path.GetFullPath(Path.Combine(backupRoot, "." + name + ".partial"));
        var destination = Path.GetFullPath(Path.Combine(backupRoot, name));
        var backupPrefix = backupRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!staging.StartsWith(backupPrefix, StringComparison.OrdinalIgnoreCase) ||
            !destination.StartsWith(backupPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The schema review backup path escaped its destination folder.");

        var expectedHash = DatabaseSessionManager.ComputePackageHash(sourcePackagePath);
        try
        {
            Directory.CreateDirectory(staging);
            var copiedPackage = Path.Combine(staging, Path.GetFileName(sourcePackagePath));
            File.Copy(sourcePackagePath, copiedPackage);
            if (Directory.Exists(sourceAssetsPath))
            {
                RejectReparsePoint(sourceAssetsPath);
                await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                    sourceAssetsPath, Path.Combine(staging, "Assets"),
                    validatePng: false, cancellationToken).ConfigureAwait(false);
            }
            if (!DatabaseSessionManager.ComputePackageHash(copiedPackage)
                    .Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The schema review backup did not match the source package.");
            await File.WriteAllTextAsync(
                Path.Combine(staging, "backup.txt"),
                $"Original package: {sourcePackagePath}{Environment.NewLine}" +
                $"Schema: {schemaVersion}{Environment.NewLine}" +
                $"SHA-256: {expectedHash}{Environment.NewLine}",
                cancellationToken).ConfigureAwait(false);
            Directory.Move(staging, destination);
            return destination;
        }
        catch
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    private static void RequireValid(RuntimeCompilationResult compilation)
    {
        if (compilation.IsValid) return;
        throw new InvalidDataException(string.Join("; ", compilation.Diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Message)));
    }
}
