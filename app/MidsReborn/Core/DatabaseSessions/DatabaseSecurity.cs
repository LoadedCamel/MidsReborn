using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public enum DatabaseTrustKind
{
    Unknown = 0,
    OfficialProvider = 1,
    CustomUnsigned = 2,
    DevelopmentUnsigned = 3,
    LocallyModifiedProvider = 4,
    Rejected = 5
}

public sealed record DatabaseTrustEvaluation(
    DatabaseTrustKind Kind,
    string Summary,
    string TechnicalDetails)
{
    public bool IsOfficial => Kind is DatabaseTrustKind.OfficialProvider or DatabaseTrustKind.LocallyModifiedProvider;

    public static DatabaseTrustEvaluation Unknown { get; } = new(
        DatabaseTrustKind.Unknown,
        "Trust has not been evaluated.",
        string.Empty);
}

public sealed record DatabaseIdentity(
    string DatabaseId,
    string DisplayName,
    ProviderId RuntimeProvider,
    bool IsCustom)
{
    public static DatabaseIdentity FromManifest(ProviderManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var local = manifest.LocalDatabase;
        var isCustom = local.IsCustom;
        var databaseId = !string.IsNullOrWhiteSpace(local.DatabaseId)
            ? local.DatabaseId.Trim()
            : string.Empty;
        var displayName = !string.IsNullOrWhiteSpace(local.DisplayName)
            ? local.DisplayName.Trim()
            : manifest.Provider.ToString();
        return new DatabaseIdentity(databaseId, displayName, manifest.Provider, isCustom);
    }

    public static DatabaseIdentity Resolve(
        ProviderManifest manifest,
        DatabaseTrustEvaluation trust,
        string packageSha256)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(trust);

        var local = manifest.LocalDatabase;
        var providerName = manifest.Provider.ToString().ToLowerInvariant();
        var hash = packageSha256.Trim().ToLowerInvariant();
        var isCustom = local.IsCustom;
        var databaseId = isCustom && !string.IsNullOrWhiteSpace(local.DatabaseId)
            ? local.DatabaseId.Trim()
            : trust.Kind switch
            {
                DatabaseTrustKind.OfficialProvider or DatabaseTrustKind.LocallyModifiedProvider => $"official:{providerName}",
                DatabaseTrustKind.DevelopmentUnsigned => $"development:{providerName}:{hash}",
                _ => string.Empty
            };
        var displayName = !string.IsNullOrWhiteSpace(local.DisplayName)
            ? local.DisplayName.Trim()
            : manifest.Provider.ToString();
        return new DatabaseIdentity(databaseId, displayName, manifest.Provider, isCustom);
    }
}

public static class DatabaseTrustPolicy
{
    public static DatabaseTrustEvaluation Evaluate(
        ProviderPackage package,
        string packagePath)
    {
        ArgumentNullException.ThrowIfNull(package);
        _ = Path.GetFullPath(packagePath);

        if (package.Manifest.LocalDatabase.IsCustom)
        {
            return new DatabaseTrustEvaluation(
                DatabaseTrustKind.CustomUnsigned,
                "Unsigned custom database",
                "This database has a stable custom identity and its contents passed package validation.");
        }

        if (package.Manifest.LocalDatabase.LocallyModified)
            return new DatabaseTrustEvaluation(DatabaseTrustKind.LocallyModifiedProvider,
                "Locally edited provider database",
                "This provider has local edits. A provider update replaces its active files.");

        if (package.Manifest.DevelopmentPackage)
        {
            return new DatabaseTrustEvaluation(
                DatabaseTrustKind.DevelopmentUnsigned,
                "Development provider database",
                "This provider package passed structural validation and is loadable for development.");
        }

        return new DatabaseTrustEvaluation(DatabaseTrustKind.OfficialProvider,
            "Official provider database",
            "The database passed package validation; update downloads are authorized by the signed release manifest.");
    }

    public static string CustomDatabaseRoot => AppDataPaths.CustomDatabaseRoot;

    public static bool IsManagedCustomPackage(string packagePath)
    {
        var fullPath = Path.GetFullPath(packagePath);
        if (File.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
            return false;
        var root = Path.GetFullPath(CustomDatabaseRoot);
        var parent = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(parent) ||
            !string.Equals(Path.GetDirectoryName(parent), root, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(parent), ".previous", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileNameWithoutExtension(fullPath), Path.GetFileName(parent), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !ContainsReparsePoint(root, parent);
    }

    private static bool ContainsReparsePoint(string root, string leaf)
    {
        var rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                                Path.DirectorySeparatorChar;
        if (!leaf.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (var current = new DirectoryInfo(leaf); current != null; current = current.Parent)
        {
            // A new custom bundle's leaf directory does not exist until the save
            // transaction creates its staging directory. DirectoryInfo.Attributes
            // reports an invalid bit mask for a missing path, which must not be
            // mistaken for a reparse point. Existing ancestors are still checked.
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
            if (string.Equals(current.FullName, root, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
