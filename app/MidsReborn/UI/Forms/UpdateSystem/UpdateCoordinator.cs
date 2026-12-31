using System.Diagnostics;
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

namespace Mids_Reborn.UI.Forms.UpdateSystem;

public static class UpdateCoordinator
{
    public static bool InstallSelectedDatabases(UpdateCheckResult result,
        IReadOnlyCollection<UpdateComponent> selected)
    {
        if (string.IsNullOrWhiteSpace(result.SignedManifestJson) || selected.Count == 0)
            throw new InvalidDataException("Select one or more available game databases.");
        var installable = UpdateUtils.GetInstallableProviderUpdates(result);
        if (selected.Any(component => !installable.Contains(component)) ||
            selected.Select(component => component.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Count)
            throw new InvalidDataException("Select one or more available game databases.");
        return LaunchUpdater(WriteTemporaryManifest(result.SignedManifestJson), selected);
    }

    public static void LaunchRollback(string component)
    {
        var executable = InstallLayout.UpdaterPath(AppDataPaths.ExecutableRoot);
        if (!File.Exists(executable))
        {
            MessageBox.Show("Updater.exe not found:\n" + executable);
            return;
        }
        var start = new ProcessStartInfo(executable) { UseShellExecute = true };
        start.ArgumentList.Add("--rollback");
        start.ArgumentList.Add(component);
        start.ArgumentList.Add("--wait-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(start);
    }
    public static async Task<bool> CheckAndHandleUpdatesAsync(
        IWin32Window parent,
        bool startupCheck = false,
        bool honorDelay = false)
    {
        var manualCheck = !startupCheck;
        var automatic = MidsContext.Config.AutomaticUpdates;
        UpdateUtils.ResolveSatisfiedDeferrals();
        if (!manualCheck && (!automatic.AutomaticUpdatesEnabled || automatic.Deferrals.HasUnresolved))
        {
            return false;
        }

        UpdateCheckResult result;
        try { result = await UpdateUtils.CheckForUpdatesAsync(honorDelay).ConfigureAwait(true); }
        catch (Exception)
        {
            return false;
        }
        if (result.Components.Count == 0)
        {
            if (manualCheck)
                new MessageBoxEx("Update", "No updates available.", MessageBoxEx.MessageBoxExButtons.Ok).ShowDialog(parent);
            PersistUpdateState(parent, manualCheck);
            return false;
        }

        using var dialog = new UpdateDialog(result);
        var decision = dialog.ShowDialog(parent);
        if (decision != DialogResult.Continue)
        {
            Defer(result.Components);
            PersistUpdateState(parent, manualCheck);
            return false;
        }

        var selected = dialog.SelectedComponents;
        Defer(result.Components.Except(selected));
        if (!PersistUpdateState(parent, manualCheck)) return false;
        var manifestPath = WriteTemporaryManifest(result.SignedManifestJson);
        return LaunchUpdater(manifestPath, selected);
    }

    private static bool PersistUpdateState(IWin32Window parent, bool userInitiated)
    {
        if (!userInitiated)
        {
            MidsContext.Config.SaveConfig();
            return true;
        }

        try
        {
            MidsContext.Config.SaveConfigChecked();
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(parent, exception.Message, "Save Update Settings",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private static void Defer(IEnumerable<UpdateComponent> components)
    {
        var state = MidsContext.Config.AutomaticUpdates.Deferrals;
        foreach (var component in components)
        {
            if (component.IsApplication)
                state.DeferApplication(component.Manifest.Version ?? string.Empty);
            else
            {
                var provider = component.Manifest.Provider != ProviderId.Unknown
                    ? component.Manifest.Provider.ToString()
                    : component.Manifest.Name ?? component.Id;
                state.DeferProvider(provider, component.Manifest.Version ?? string.Empty);
            }
        }
    }

    private static string WriteTemporaryManifest(string signedJson)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mids_patch_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, signedJson);
        return path;
    }

    private static bool LaunchUpdater(string manifestPath, IReadOnlyCollection<UpdateComponent> selected)
    {
        var executable = InstallLayout.UpdaterPath(AppDataPaths.ExecutableRoot);
        if (!File.Exists(executable))
        {
            MessageBox.Show("Updater.exe not found:\n" + executable);
            return false;
        }
        var start = new ProcessStartInfo(executable) { UseShellExecute = true };
        start.ArgumentList.Add("--manifest");
        start.ArgumentList.Add(manifestPath);
        start.ArgumentList.Add("--select");
        start.ArgumentList.Add(string.Join(',', selected.Select(component => component.IsApplication
            ? "application" : ProviderStorageLayout.GetProviderFolderName(component.Manifest.Provider))));
        start.ArgumentList.Add("--wait-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(start);
        return true;
    }
}
