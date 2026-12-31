using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Forms.UpdateSystem.Models;
using MidsReborn.Data;
using MidsReborn.UpdateCore;
using RestSharp;
using RestSharp.Serializers.Json;

namespace Mids_Reborn.UI.Forms.UpdateSystem;

public static class UpdateUtils
{
    public const string CentralManifestUri = "https://updates.midsreborn.com/4.0/update_manifest.json";

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(bool honorDelay = false,
        bool showFetchError = true)
    {
        var manifest = await FetchCentralManifestAsync(showFetchError).ConfigureAwait(true);
        MidsContext.Config.AutomaticUpdates.LastCheckedUtc = DateTimeOffset.UtcNow;
        var result = CompareAgainstInstalledVersions(manifest.Updates);
        result.SignedManifestJson = manifest.SignedManifestJson;
        ResolveSatisfiedDeferrals();
        return result;
    }

    internal static UpdateCheckResult CompareAgainstInstalledVersions(IReadOnlyCollection<ManifestEntry> entries)
    {
        var result = new UpdateCheckResult();
        var appEntry = entries
            .Where(entry => entry.Type == PatchType.Application &&
                            entry.Name?.Equals(MidsContext.AppName, StringComparison.OrdinalIgnoreCase) == true)
            .OrderByDescending(entry => ParseVersion(entry.Version))
            .FirstOrDefault();
        if (appEntry is not null && ParseVersion(appEntry.Version) > MidsContext.AppFileVersion)
        {
            result.Components.Add(new UpdateComponent
            {
                Id = "application",
                DisplayName = $"{appEntry.Name} {appEntry.Version}",
                CurrentVersion = MidsContext.AppFileVersion.ToString(),
                Manifest = appEntry
            });
        }

        var official = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
            .Where(database => !database.IsLegacyLayout &&
                               (database.TrustKind is DatabaseTrustKind.OfficialProvider or DatabaseTrustKind.LocallyModifiedProvider) &&
                               !database.IsCustom && database.RuntimeProvider != ProviderId.Unknown)
            .GroupBy(database => database.RuntimeProvider)
            .Select(group => group.OrderByDescending(database => ParseVersion(database.Version)).First())
            .ToDictionary(database => database.RuntimeProvider);
        foreach (var provider in ProviderStorageLayout.OfficialProviders)
        {
            var entry = entries
                .Where(candidate => candidate.Type == PatchType.Database &&
                                    (candidate.Provider == provider ||
                                     candidate.Name?.Equals(provider.ToString(), StringComparison.OrdinalIgnoreCase) == true))
                .OrderByDescending(candidate => ParseVersion(candidate.Version))
                .FirstOrDefault();
            official.TryGetValue(provider, out var installed);
            if (entry is null || (installed is not null && ParseVersion(entry.Version) <= ParseVersion(installed.Version))) continue;
            result.Components.Add(new UpdateComponent
            {
                Id = "database:" + provider.ToString().ToLowerInvariant(),
                DisplayName = $"{installed?.DisplayName ?? provider.ToString()} database {entry.Version}",
                CurrentVersion = installed?.Version,
                Manifest = entry
            });
        }

        return result;
    }

    public static void ResolveSatisfiedDeferrals()
    {
        var deferrals = MidsContext.Config.AutomaticUpdates.Deferrals;
        if (Version.TryParse(deferrals.DeferredApplicationVersion, out var deferredApp) &&
            MidsContext.AppFileVersion >= deferredApp)
            deferrals.ClearApplication();

        var installed = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
            .Where(database => !database.IsLegacyLayout &&
                               (database.TrustKind is DatabaseTrustKind.OfficialProvider or DatabaseTrustKind.LocallyModifiedProvider) &&
                               !database.IsCustom)
            .GroupBy(database => database.RuntimeProvider.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Max(database => ParseVersion(database.Version)),
                StringComparer.OrdinalIgnoreCase);
        foreach (var deferred in deferrals.DeferredProviderVersions.ToArray())
        {
            if (installed.TryGetValue(deferred.Key, out var version) && version >= ParseVersion(deferred.Value))
                deferrals.ClearProvider(deferred.Key);
        }
    }

    public static IReadOnlyList<UpdateComponent> GetInstallableProviderUpdates(UpdateCheckResult result)
    {
        var release = ReleaseManifestSigner.Verify(result.SignedManifestJson,
            TrustedReleaseManifestKeyRegistry.Resolve);
        var installable = release.Updates
            .Where(asset => !asset.Component.Equals("application", StringComparison.OrdinalIgnoreCase) &&
                            asset.ProviderSchema == ProviderManifest.CurrentSchemaVersion &&
                            Version.TryParse(asset.MinimumAppVersion, out var minimum) &&
                            minimum <= MidsContext.AppFileVersion)
            .Select(asset => asset.Component)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return result.Components
            .Where(component => !component.IsApplication &&
                                installable.Contains(component.Manifest.Provider.ToString()))
            .ToArray();
    }

    private static async Task<Manifest> FetchCentralManifestAsync(bool showFetchError)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            var signedJson = await client.GetStringAsync(CentralManifestUri).ConfigureAwait(true);
            var release = ReleaseManifestSigner.Verify(signedJson, TrustedReleaseManifestKeyRegistry.Resolve);
            var manifest = new Manifest { ManifestVersion = "4.0", SignedManifestJson = signedJson };
            foreach (var asset in release.Updates)
            {
                var application = asset.Component.Equals("application", StringComparison.OrdinalIgnoreCase);
                if (!application && !Enum.TryParse<ProviderId>(asset.Component, true, out _))
                    throw new InvalidDataException($"Unknown update component: {asset.Component}");
                manifest.Updates.Add(new ManifestEntry(
                    application ? PatchType.Application : PatchType.Database,
                    application ? MidsContext.AppName : asset.Component,
                    asset.Version, Path.GetFileName(new Uri(asset.DownloadUrl).AbsolutePath))
                {
                    Provider = application ? ProviderId.Unknown : Enum.Parse<ProviderId>(asset.Component, true),
                });
            }
            return manifest;
        }
        catch (Exception exception)
        {
            if (showFetchError)
                new MessageBoxEx(
                    $"Mids could not fetch the central MRB update manifest.\r\n\r\n{exception.Message}\r\n\r\n{CentralManifestUri}",
                    MessageBoxEx.MessageBoxExButtons.Ok,
                    MessageBoxEx.MessageBoxExIcon.Error,
                    true).ShowDialog();
            throw;
        }
    }

    private static Version ParseVersion(string? value) => Version.TryParse(value, out var version) ? version : new Version(0, 0);
}
