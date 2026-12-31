using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Resolves loose companion image folders. New database packages are data-only;
/// embedded images in legacy packages are ignored by runtime image lookup.
/// Installing and removing provider images belongs to the installer.
/// </summary>
public static class ProviderAssetCache
{
    public static async Task<string> PrepareAsync(
        DatabaseSession session, CancellationToken cancellationToken = default)
    {
        var roots = await PrepareRootsAsync(session, cancellationToken).ConfigureAwait(false);
        return roots[0];
    }

    /// <summary>
    /// Returns image roots in lookup order. A personal variant's own loose
    /// images override its installed parent's loose images; common app assets
    /// are loaded separately by AssetManager.
    /// </summary>
    public static Task<IReadOnlyList<string>> PrepareRootsAsync(
        DatabaseSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        var packageDirectory = Path.GetFullPath(
            Path.GetDirectoryName(session.PackagePath) ?? AppContext.BaseDirectory);
        if (session.Manifest.LocalDatabase is { IsCustom: true, Kind: CustomDatabaseKind.PersonalVariant } local &&
            !string.IsNullOrWhiteSpace(local.ParentDatabaseId))
        {
            var parent = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
                .FirstOrDefault(candidate =>
                    candidate.DatabaseId.Equals(local.ParentDatabaseId, StringComparison.OrdinalIgnoreCase) &&
                    !Path.GetFullPath(candidate.PackagePath).Equals(
                        Path.GetFullPath(session.PackagePath), StringComparison.OrdinalIgnoreCase));
            if (parent is not null && File.Exists(parent.PackagePath))
                return Task.FromResult<IReadOnlyList<string>>([packageDirectory, parent.BundleRoot]);
        }

        return Task.FromResult<IReadOnlyList<string>>([packageDirectory]);
    }
}
