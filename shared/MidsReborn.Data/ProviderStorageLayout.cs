using MidsReborn.UpdateCore;

namespace MidsReborn.Data;

/// <summary>
/// Defines the on-disk bundle layout shared by Mids and DatabaseBuilder for
/// official provider databases. Custom databases keep their independent
/// Databases\Custom\&lt;name&gt; bundle layout.
/// </summary>
public static class ProviderStorageLayout
{
    public static IReadOnlyList<ProviderId> OfficialProviders { get; } =
        [ProviderId.Homecoming, ProviderId.Rebirth, ProviderId.Thunderspy];

    public static string GetProviderFolderName(ProviderId provider) => provider switch
    {
        ProviderId.Homecoming => "Homecoming",
        ProviderId.Rebirth => "Rebirth",
        ProviderId.Thunderspy => "ThunderSpy",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider,
            "A storage folder is only defined for supported official providers.")
    };

    public static string GetPackageFileName(ProviderId provider) => provider switch
    {
        ProviderId.Homecoming => "homecoming.mrbdb",
        ProviderId.Rebirth => "rebirth.mrbdb",
        ProviderId.Thunderspy => "thunderspy.mrbdb",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider,
            "A package filename is only defined for supported official providers.")
    };

    public static string GetProviderDirectory(string databasesRoot, ProviderId provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasesRoot);
        var root = Path.GetFullPath(databasesRoot);
        var installRoot = Directory.GetParent(root)?.FullName;
        if (Path.GetFileName(root).Equals("providers", StringComparison.OrdinalIgnoreCase) &&
            installRoot is not null && File.Exists(InstallLayout.StatePath(installRoot)))
        {
            return InstallLayout.ProviderDirectory(installRoot, GetProviderFolderName(provider));
        }
        return Path.Combine(root, GetProviderFolderName(provider));
    }

    public static string GetPackagePath(string databasesRoot, ProviderId provider) =>
        Path.Combine(GetProviderDirectory(databasesRoot, provider), GetPackageFileName(provider));

    public static string GetAssetsDirectory(string databasesRoot, ProviderId provider) =>
        Path.Combine(GetProviderDirectory(databasesRoot, provider), "Assets");

    public static string GetLegacyPackagePath(string databasesRoot, ProviderId provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasesRoot);
        return Path.Combine(Path.GetFullPath(databasesRoot), GetPackageFileName(provider));
    }

    public static bool TryGetOfficialProviderFromPackagePath(string path, out ProviderId provider)
    {
        provider = ProviderId.Unknown;
        if (string.IsNullOrWhiteSpace(path)) return false;
        var fileName = Path.GetFileName(path);
        foreach (var candidate in OfficialProviders)
        {
            if (!fileName.Equals(GetPackageFileName(candidate), StringComparison.OrdinalIgnoreCase)) continue;
            provider = candidate;
            return true;
        }
        return false;
    }
}
