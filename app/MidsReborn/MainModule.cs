using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Forms;
using MidsReborn.Data;

namespace Mids_Reborn
{
    public sealed class MainModule
    {
        public class MidsController
        {
            public static Rectangle SzFrmCompare = new();
            public static Rectangle SzFrmData = new();
            public static Rectangle SzFrmRecipe = new();
            public static Rectangle SzFrmSets = new();
            public static Rectangle SzFrmStats = new();
            public static Rectangle SzFrmTotalsV2 = new();

            public static bool IsAppInitialized { get; private set; }
            private static frmBusy? _bFrm;

            public static Toon? Toon
            {
                get => MidsContext.Character as Toon;
                set => MidsContext.Character = value;
            }

            private static void BusyHide()
            {
                if (_bFrm == null)
                    return;
                _bFrm.Close();
                _bFrm = null;
            }

            public static async Task ChangeDatabase(frmBusy? iFrm, string? selectedPath = null)
            {
                string? capturedBuild = null;
                PreparedDatabaseSwitch? prepared = null;
                var committed = false;
                var targetPath = selectedPath ?? MidsContext.Config?.DataPath;
                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    throw new InvalidOperationException("No provider package was selected.");
                }

                try
                {
                    iFrm?.SetMessage(@"Loading and validating provider package...");
                    var packagePath = ProviderPackageLocator.Resolve(targetPath);
                    prepared = await DatabaseSwitchCoordinator.Instance.PrepareAsync(packagePath, MidsContext.Character);
                    var candidate = prepared.CandidateSession;
                    var preview = prepared.Preview;
                    capturedBuild = BuildManager.Instance.CaptureForDatabaseSwitch();
                    var choice = MessageBox.Show(
                        $"Switch from {prepared.PreviousSession.Provider} to {candidate.Provider}?\r\n\r\n" +
                        $"Exact matches: {preview.ExactCount}\r\n" +
                        $"Reviewed aliases: {preview.AliasCount}\r\n" +
                        $"Missing items: {preview.MissingCount}\r\n" +
                        $"Purchased slots after switch: {preview.ProjectedPurchasedSlotsUsed} / {preview.TargetPurchasedSlotBudget}\r\n" +
                        $"Fixed slots becoming purchased: {preview.FixedSlotsConvertedToPurchased}\r\n" +
                        $"Purchased slots becoming fixed: {preview.PurchasedSlotsConvertedToFixed}\r\n" +
                        (preview.PurchasedSlotShortage > 0
                            ? $"Slot shortage: {preview.PurchasedSlotShortage}. Repair the build before keeping it.\r\n"
                            : string.Empty) +
                        "\r\n" +
                        "Yes = switch and keep the compatible parts of this build.\r\n" +
                        "No = switch and start a blank build.\r\n" +
                        "Cancel = keep the current database and build.",
                        "Switch Provider Database",
                        MessageBoxButtons.YesNoCancel,
                        preview.MissingCount == 0 ? MessageBoxIcon.Question : MessageBoxIcon.Warning);
                    if (choice == DialogResult.Cancel)
                    {
                        return;
                    }

                    if (choice == DialogResult.Yes && !preview.CanTransferCoreBuild)
                    {
                        MessageBox.Show(
                            $"The selected provider does not contain this build's archetype or one of its core powersets.\r\n\r\n" +
                            "The provider was not switched and the current database and build are unchanged. Choose No if you want to switch and start a blank build.",
                            "Core Build Is Not Available",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }


                    if (choice == DialogResult.Yes && !preview.CanPreserveSlotLayout)
                    {
                        MessageBox.Show(
                            $"This build would exceed {candidate.Provider}'s purchased-slot budget by {preview.PurchasedSlotShortage}.\r\n\r\n" +
                            "The provider was not switched and no slots or enhancements were changed. Remove or rearrange purchased slots, then try again; or choose No to start a blank build.",
                            "Provider Switch Needs Slot Repair",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    string? preparedBuild = null;
                    if (choice == DialogResult.Yes && capturedBuild != null)
                    {
                        iFrm?.SetMessage(@"Preparing stable-key build mapping...");
                        preparedBuild = BuildManager.Instance.PrepareForDatabaseSwitch(capturedBuild, prepared);
                        if (preparedBuild == null)
                        {
                            throw new InvalidOperationException("The open build could not be prepared for the selected provider.");
                        }
                    }

                    iFrm?.SetMessage(@"Activating provider database...");
                    await DatabaseSwitchCoordinator.Instance.CommitAsync(
                        prepared,
                        () =>
                        {
                            if (choice == DialogResult.Yes && preparedBuild != null)
                            {
                                iFrm?.SetMessage(@"Rebinding the prepared build...");
                                return BuildManager.Instance.RestorePreparedDatabaseSwitchBuild(preparedBuild);
                            }
                            var toon = new Toon
                            {
                                Archetype = ArchetypeSelectionOrder.GetDefault(DatabaseAPI.Database.Classes)
                            };
                            MidsContext.Character = toon;
                            return true;
                        },
                        capturedBuild == null ? null : () => BuildManager.Instance.RestoreCapturedBuild(capturedBuild));
                    committed = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Database Switch Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    if (!committed) prepared?.Dispose();
                    iFrm?.Close();
                }
            }

            public static async Task<bool> SelectDefaultDatabase(Action? onRuntimePreparing = null)
            {
                var installedDatabases = ProviderPackageLocator
                    .FindInstalledDescriptors(AppDataPaths.BaseDataPath)
                    .Where(database => database.CanLoad && !database.IsLegacyLayout)
                    .ToArray();
                if (installedDatabases.Length == 0) return false;

                var defaultDatabase = installedDatabases
                    .OrderByDescending(database => database.RuntimeProvider == MidsReborn.Data.ProviderId.Homecoming)
                    .ThenByDescending(database => database.TrustKind == DatabaseTrustKind.OfficialProvider)
                    .ThenBy(database => database.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .First();
                if (MidsContext.Config == null) return false;
                return await LoadData(defaultDatabase.PackagePath, onRuntimePreparing: onRuntimePreparing,
                    reportFailure: false);
            }

            public static async Task<bool> LoadData(
                string? path,
                bool persistSelection = true,
                Action? onRuntimePreparing = null,
                bool reportFailure = true)
            {
                try
                {
                    var packagePath = ProviderPackageLocator.Resolve(path);
                    var session = await DatabaseSwitchCoordinator.Instance.ActivateInitialAsync(
                        packagePath,
                        CancellationToken.None,
                        persistSelection,
                        onRuntimePreparing);
                    BuildPreferences.Load();
                }
                catch (Exception ex)
                {
                    if (reportFailure)
                        MessageBox.Show($"The provider database could not be loaded.\r\n\r\n{ex.Message}", @"Database Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
                GC.Collect();
                IsAppInitialized = true;
                return true;
            }

        }
    }
}
