namespace Mids_Reborn.Core;

public sealed class UpdateDeferralState
{
    public string DeferredApplicationVersion { get; set; } = string.Empty;

    public Dictionary<string, string> DeferredProviderVersions { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public bool HasUnresolved => !string.IsNullOrWhiteSpace(DeferredApplicationVersion) ||
                                 DeferredProviderVersions.Count > 0;

    public void DeferApplication(string version) => DeferredApplicationVersion = version?.Trim() ?? string.Empty;

    public void DeferProvider(string provider, string version)
    {
        if (!string.IsNullOrWhiteSpace(provider) && !string.IsNullOrWhiteSpace(version))
            DeferredProviderVersions[provider] = version.Trim();
    }

    public void ClearApplication() => DeferredApplicationVersion = string.Empty;

    public void ClearProvider(string provider) => DeferredProviderVersions.Remove(provider);

    public void ClearAll()
    {
        DeferredApplicationVersion = string.Empty;
        DeferredProviderVersions.Clear();
    }
}
