using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed record InstalledDatabaseDescriptor(
    string DatabaseId,
    string DisplayName,
    ProviderId RuntimeProvider,
    string Version,
    string PackagePath,
    string BundleRoot,
    bool IsCustom,
    CustomDatabaseKind CustomKind,
    ProviderId BaseProvider,
    string ParentDatabaseId,
    string ParentDisplayName,
    DatabaseTrustKind TrustKind,
    bool CanLoad,
    string StatusMessage,
    bool IsLegacyLayout = false)
{
    public string ContentLabel { get; init; } = string.Empty;

    public string SelectionDisplayName
    {
        get
        {
            if (TrustKind == DatabaseTrustKind.DevelopmentUnsigned)
            {
                var hash = DatabaseId.Split(':').LastOrDefault() ?? string.Empty;
                return $"{DisplayName} — Development database {Version}" +
                       (hash.Length >= 8 ? $" ({hash[..8]})" : string.Empty);
            }
            if (TrustKind == DatabaseTrustKind.LocallyModifiedProvider)
            {
                return $"{DisplayName} — Locally edited {Version}";
            }
            return DisplayName;
        }
    }
}

public static class ProviderPackageLocator
{
    public static string? ResolveCanonicalOfficialPackage(string? configuredPath, string databasesRoot)
    {
        if (string.IsNullOrWhiteSpace(configuredPath)) return configuredPath;
        try
        {
            var fullRoot = Path.GetFullPath(databasesRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(configuredPath);
            var customRoot = Path.GetFullPath(AppDataPaths.CustomDatabaseRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(customRoot, StringComparison.OrdinalIgnoreCase) ||
                (File.Exists(fullPath) && new ProviderPackageReader().TryReadManifest(fullPath, out var selected, out _) &&
                 selected.LocalDatabase.IsCustom))
                return fullPath;
            if (!ProviderStorageLayout.TryGetOfficialProviderFromPackagePath(fullPath, out var provider))
            {
                return fullPath;
            }

            var installRoot = Directory.GetParent(fullRoot)?.FullName;
            return installRoot is not null && File.Exists(InstallLayout.StatePath(installRoot))
                ? ProviderStorageLayout.GetPackagePath(fullRoot, provider)
                : fullPath;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Leave malformed legacy configuration untouched so the normal startup
            // recovery flow can report it rather than failing during migration.
            return configuredPath;
        }
    }

    public static string Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("A database package or provider directory is required.", nameof(path));
        }

        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath))
        {
            if (!Path.GetExtension(fullPath).Equals(".mrbdb", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"'{fullPath}' is not an .mrbdb provider package.");
            }
            return fullPath;
        }

        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException(fullPath);
        }

        var preferredName = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var preferred = Path.Combine(fullPath, $"{preferredName}.mrbdb");
        if (File.Exists(preferred))
        {
            return preferred;
        }

        var packages = Directory.EnumerateFiles(fullPath, "*.mrbdb", SearchOption.TopDirectoryOnly)
            .OrderBy(candidate => candidate, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return packages.Length switch
        {
            1 => packages[0],
            0 => throw new FileNotFoundException($"No .mrbdb provider package exists in '{fullPath}'."),
            _ => throw new InvalidDataException($"Provider directory '{fullPath}' contains more than one .mrbdb package.")
        };
    }

    public static IReadOnlyList<InstalledDatabaseDescriptor> FindInstalledDescriptors(string root)
    {
        var result = new List<InstalledDatabaseDescriptor>();
        var fullRoot = Path.GetFullPath(root);
        var customRoot = ResolveCustomRoot(fullRoot);
        var managedInstall = Path.GetFileName(fullRoot).Equals("providers", StringComparison.OrdinalIgnoreCase) &&
                             File.Exists(InstallLayout.StatePath(Directory.GetParent(fullRoot)?.FullName ?? fullRoot));
        if (!Directory.Exists(fullRoot) && !Directory.Exists(customRoot) && !managedInstall)
        {
            return result;
        }

        MigrateLegacyCustomBundles(fullRoot, customRoot);
        if (Directory.Exists(fullRoot) || managedInstall)
        {
            foreach (var provider in ProviderStorageLayout.OfficialProviders)
            {
                var providerDirectory = ProviderStorageLayout.GetProviderDirectory(fullRoot, provider);
                var package = ProviderStorageLayout.GetPackagePath(fullRoot, provider);
                if (File.Exists(package))
                {
                    result.Add(Describe(package, providerDirectory, isLegacyLayout: false));
                    continue;
                }

            }
        }

        if (Directory.Exists(customRoot))
        {
            foreach (var package in Directory.EnumerateDirectories(customRoot)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                         .Select(TryResolveBundlePackage)
                         .Where(path => path != null))
            {
                result.Add(Describe(package!, Path.GetDirectoryName(package!)!, isLegacyLayout: false));
            }

            foreach (var package in Directory.EnumerateFiles(customRoot, "*.mrbdb", SearchOption.TopDirectoryOnly)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(Describe(package, customRoot, isLegacyLayout: true));
            }
        }

        return result
            .OrderBy(item => item.IsCustom)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.DatabaseId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyDictionary<string, string> FindInstalled(string root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var database in FindInstalledDescriptors(root))
        {
            var displayName = database.DisplayName;
            if (!string.IsNullOrWhiteSpace(database.ContentLabel))
            {
                displayName = $"{displayName} — {database.ContentLabel}";
            }
            if (database.IsCustom)
            {
                displayName += $" ({database.RuntimeProvider}, unsigned)";
            }
            else if (database.TrustKind == DatabaseTrustKind.DevelopmentUnsigned)
            {
                displayName += $" ({database.RuntimeProvider}, unsigned)";
            }
            else if (database.TrustKind == DatabaseTrustKind.LocallyModifiedProvider)
            {
                displayName += " (local edits)";
            }
            if (database.IsLegacyLayout)
            {
                displayName += " [migration required]";
            }

            var uniqueName = displayName;
            for (var suffix = 2; result.ContainsKey(uniqueName); suffix++)
            {
                uniqueName = $"{displayName} ({suffix})";
            }
            result.Add(uniqueName, database.PackagePath);
        }
        return result;
    }

    public static InstalledDatabaseDescriptor? FindById(string root, string databaseId) =>
        string.IsNullOrWhiteSpace(databaseId)
            ? null
            : FindInstalledDescriptors(root).FirstOrDefault(item =>
                item.DatabaseId.Equals(databaseId, StringComparison.OrdinalIgnoreCase));

    private static InstalledDatabaseDescriptor Describe(string packagePath, string bundleRoot, bool isLegacyLayout)
    {
        var fullPath = Path.GetFullPath(packagePath);
        var reader = new ProviderPackageReader();
        if (!reader.TryReadManifest(fullPath, out var manifest, out var failureReason))
        {
            if (reader.TryReadManifestForInspection(fullPath, out var olderManifest, out _) &&
                olderManifest.DevelopmentPackage && olderManifest.LocalDatabase.IsCustom &&
                olderManifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
            {
                var local = olderManifest.LocalDatabase;
                return new InstalledDatabaseDescriptor(
                    local.DatabaseId,
                    string.IsNullOrWhiteSpace(local.DisplayName)
                        ? Path.GetFileNameWithoutExtension(fullPath)
                        : local.DisplayName,
                    olderManifest.Provider,
                    olderManifest.PackageVersion,
                    fullPath,
                    Path.GetFullPath(bundleRoot),
                    true,
                    local.Kind,
                    local.BaseProvider,
                    local.ParentDatabaseId,
                    local.ParentDisplayName,
                    DatabaseTrustKind.Rejected,
                    false,
                    $"Schema-{olderManifest.SchemaVersion} custom database is preserved here. Back up this bundle and review its edits against a schema-{ProviderManifest.CurrentSchemaVersion} database before importing it.",
                    isLegacyLayout);
            }
            return RejectedDescriptor(fullPath, bundleRoot, isLegacyLayout, failureReason);
        }

        try
        {
            var packageHash = DatabaseSessionManager.ComputePackageHash(fullPath);
            var package = new ProviderPackage { Manifest = manifest };
            var trustEvaluation = DatabaseTrustPolicy.Evaluate(package, fullPath);
            var identity = DatabaseIdentity.Resolve(manifest, trustEvaluation, packageHash);
            var custom = identity.IsCustom;
            var canLoad = !isLegacyLayout;
            var status = isLegacyLayout
                ? "Move this legacy custom package into a managed bundle before loading it."
                : trustEvaluation.Summary;
            var content = manifest.DatabaseIdentity.Issue > 0 && manifest.DatabaseIdentity.ContentUnitNumber > 0
                ? $"Issue {manifest.DatabaseIdentity.Issue}, {manifest.DatabaseIdentity.ContentUnit} " +
                  $"{manifest.DatabaseIdentity.ContentUnitNumber} · DB {manifest.PackageVersion}"
                : $"DB {manifest.PackageVersion}";
            return new InstalledDatabaseDescriptor(
                identity.DatabaseId,
                identity.DisplayName,
                manifest.Provider,
                manifest.PackageVersion,
                fullPath,
                Path.GetFullPath(bundleRoot),
                custom,
                manifest.LocalDatabase.Kind == CustomDatabaseKind.Unspecified && custom
                    ? CustomDatabaseKind.PersonalVariant
                    : manifest.LocalDatabase.Kind,
                manifest.LocalDatabase.BaseProvider,
                manifest.LocalDatabase.ParentDatabaseId,
                manifest.LocalDatabase.ParentDisplayName,
                trustEvaluation.Kind,
                canLoad,
                status,
                isLegacyLayout)
            {
                ContentLabel = content
            };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return RejectedDescriptor(fullPath, bundleRoot, isLegacyLayout, exception.Message);
        }
    }

    private static InstalledDatabaseDescriptor RejectedDescriptor(
        string fullPath,
        string bundleRoot,
        bool isLegacyLayout,
        string failureReason) =>
        new(
            string.Empty,
            Path.GetFileNameWithoutExtension(fullPath),
            ProviderId.Unknown,
            string.Empty,
            fullPath,
            Path.GetFullPath(bundleRoot),
            false,
            CustomDatabaseKind.Unspecified,
            ProviderId.Unknown,
            string.Empty,
            string.Empty,
            DatabaseTrustKind.Rejected,
            false,
            failureReason,
            isLegacyLayout);

    private static string? TryResolveBundlePackage(string directory)
    {
        var name = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var preferred = Path.Combine(directory, $"{name}.mrbdb");
        if (File.Exists(preferred))
        {
            return preferred;
        }
        return null;
    }

    private static string ResolveCustomRoot(string officialRoot)
    {
        var applicationRoot = Path.GetFullPath(AppDataPaths.BaseDataPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = officialRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return candidate.Equals(applicationRoot, StringComparison.OrdinalIgnoreCase)
            ? AppDataPaths.CustomDatabaseRoot
            : Path.Combine(officialRoot, "Custom");
    }

    internal static void MigrateLegacyCustomBundles(string officialRoot, string customRoot)
    {
        var legacyRoot = Path.Combine(Path.GetFullPath(officialRoot), "Custom");
        var destinationRoot = Path.GetFullPath(customRoot);
        if (!Directory.Exists(legacyRoot) ||
            legacyRoot.Equals(destinationRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Directory.CreateDirectory(destinationRoot);
        var existingIds = Directory.EnumerateFiles(destinationRoot, "*.mrbdb", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            })
            .Select(ReadCustomDatabaseId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var sourcePackages = Directory.EnumerateDirectories(legacyRoot)
            .Select(TryResolveBundlePackage)
            .Where(path => path != null)
            .Cast<string>()
            .Concat(Directory.EnumerateFiles(legacyRoot, "*.mrbdb", SearchOption.TopDirectoryOnly))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

        foreach (var sourcePackage in sourcePackages)
        {
            var databaseId = ReadCustomDatabaseId(sourcePackage);
            if (string.IsNullOrWhiteSpace(databaseId) || existingIds.Contains(databaseId))
            {
                continue;
            }

            var sourceBundle = Path.GetDirectoryName(sourcePackage)!;
            var baseName = LocalDatabaseEditSession.CreateSafeName(
                Path.GetFileNameWithoutExtension(sourcePackage));
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Custom Database";
            var destinationBundle = Path.Combine(destinationRoot, baseName);
            for (var suffix = 2; Directory.Exists(destinationBundle) || File.Exists(destinationBundle); suffix++)
            {
                destinationBundle = Path.Combine(destinationRoot, $"{baseName}-{suffix}");
            }

            var staging = destinationBundle + ".migration-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staging);
                File.Copy(sourcePackage,
                    Path.Combine(staging, Path.GetFileName(destinationBundle) + ".mrbdb"),
                    overwrite: false);
                var sourceAssets = Path.Combine(sourceBundle, "Assets");
                if (Directory.Exists(sourceAssets))
                {
                    CopyDirectory(sourceAssets, Path.Combine(staging, "Assets"));
                }
                Directory.Move(staging, destinationBundle);
                existingIds.Add(databaseId);
            }
            catch (IOException)
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch (UnauthorizedAccessException)
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
        }
    }

    private static string? ReadCustomDatabaseId(string packagePath)
    {
        // Legacy layout migration copies the original bundle without changing its contents.
        // Inspecting the old manifest keeps schema-8 custom edits visible for manual review.
        if (!new ProviderPackageReader().TryReadManifestForInspection(packagePath, out var manifest, out _))
        {
            return null;
        }

        var local = manifest.LocalDatabase;
        return manifest.DevelopmentPackage && local.LocallyModified &&
               local.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
            ? local.DatabaseId
            : null;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
