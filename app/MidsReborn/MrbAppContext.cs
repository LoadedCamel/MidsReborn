using Microsoft.Win32;
using Mids_Reborn.UI.Forms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Forms.OptionsMenuItems;
using Mids_Reborn.UI.Forms.UpdateSystem;
using Mids_Reborn.UI.Forms.UpdateSystem.Models;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;
using MidsReborn.Data;
using System.Diagnostics;
using MRBResourceLib;

namespace Mids_Reborn
{
    public class MrbAppContext : ApplicationContext
    {
        private bool _shutdownRan;
        private readonly DatabaseLaunchOptions _databaseLaunchOptions;

        public MrbAppContext(string[]? args)
        {
            Application.ApplicationExit += OnApplicationExit;
            SystemEvents.SessionEnding += OnSessionEnding;

            try
            {
                _databaseLaunchOptions = DatabaseLaunchOptions.Parse(args);
                InitializeApplication(args);
            }
            catch (Exception exception)
            {
                MessageBox.Show(exception.Message, "Database Launch Failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                ExitThread();
            }
        }

        private void InitializeApplication(string[]? args)
        {
            using (var splash = new Loader(_databaseLaunchOptions, async () =>
                   {
                       // Keep the story's ending visible while the main window performs
                       // its existing construction and Load work.
                       if (DatabaseSessionManager.Instance.Current.Provider == ProviderId.Unknown)
                       {
                           var emptyForm = CreateNoDatabaseWindow();
                           emptyForm.FormClosed += (sender, e) => OnMainFormClosed();
                           MainForm = emptyForm;
                           emptyForm.Show();
                           await Task.Yield();
                           SignalLauncherReady();
                           return;
                       }
                       var mainForm = new MainWindow2(_databaseLaunchOptions.RemainingArguments);
                       mainForm.FormClosed += (sender, e) => OnMainFormClosed();
                       MainForm = mainForm;
                       mainForm.Show();
                       await mainForm.StartupReady;
                       SignalLauncherReady();
                   }))
            {
                var result = splash.ShowDialog();
                if (result != DialogResult.OK)
                {
                    MainForm?.Dispose();
                    if (splash.StartupException != null) throw splash.StartupException;
                    ExitThread();
                    return;
                }
            }
        }

        private static Form CreateNoDatabaseWindow()
        {
            ThemeManager.SetTheme(MidsContext.Config?.SelectedTheme ?? "Hero");
            var form = new Form
            {
                Text = "Mids Reborn — Game Data",
                Icon = Resources.MRB_Icon_Concept,
                StartPosition = FormStartPosition.CenterScreen,
                ClientSize = new Size(790, 540),
                MinimumSize = new Size(540, 390),
                MaximizeBox = false,
                Font = new Font("Segoe UI", 11)
            };

            var choiceView = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(26),
                ColumnCount = 1,
                RowCount = 5
            };
            choiceView.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            choiceView.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            choiceView.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            choiceView.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            choiceView.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            choiceView.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "Choose game data",
                Font = new Font("Segoe UI", 21, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);
            choiceView.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "Select the game databases you want Mids to use. You can install more later. Mids can still open if you skip this step.",
                TextAlign = ContentAlignment.TopLeft
            }, 0, 1);
            var choices = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(8)
            };
            var providerChecks = new List<CheckBox>();
            choices.SizeChanged += (_, _) =>
            {
                var width = Math.Max(0, choices.ClientSize.Width - choices.Padding.Horizontal - 24);
                foreach (var card in choices.Controls.OfType<MidsCardPanel>()) card.Width = width;
            };
            choiceView.Controls.Add(choices, 0, 2);
            var status = new Label { Name = "toolSubtitle", Dock = DockStyle.Fill,
                Text = "Checking available game databases...", TextAlign = ContentAlignment.MiddleLeft };
            choiceView.Controls.Add(status, 0, 3);
            var choiceActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            choiceActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
            choiceActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            choiceActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
            var continueButton = new MidsSettingsButton { Text = "Continue without data", Dock = DockStyle.Fill };
            var retryButton = new MidsSettingsButton { Text = "Retry", Width = 86, Visible = false };
            var installButton = new MidsSettingsButton { Text = "Download and install selected", Dock = DockStyle.Fill,
                Role = MidsSettingsButtonRole.Primary, Enabled = false };
            choiceActions.Controls.Add(continueButton, 0, 0);
            choiceActions.Controls.Add(retryButton, 1, 0);
            choiceActions.Controls.Add(installButton, 2, 0);
            choiceView.Controls.Add(choiceActions, 0, 4);

            var emptyView = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(26),
                ColumnCount = 1,
                RowCount = 4,
                Visible = false
            };
            emptyView.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            emptyView.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
            emptyView.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            emptyView.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            emptyView.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "No game data installed",
                Font = new Font("Segoe UI", 20, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            emptyView.Controls.Add(new Label { Dock = DockStyle.Fill,
                Text = "Mids is open, but character data is unavailable. Install a game database whenever you are ready.",
                TextAlign = ContentAlignment.TopLeft }, 0, 1);
            var localDatabase = new LinkLabel { Text = "Open a database already on this computer",
                AutoSize = true, Dock = DockStyle.Top };
            var checkUpdates = new LinkLabel { Text = "Check for Mids updates",
                AutoSize = true, Dock = DockStyle.Top };
            var emptyLinks = new FlowLayoutPanel { Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown, WrapContents = false };
            emptyLinks.Controls.Add(localDatabase);
            emptyLinks.Controls.Add(checkUpdates);
            emptyView.Controls.Add(emptyLinks, 0, 2);
            var emptyActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            emptyActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158));
            emptyActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            emptyActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 236));
            var closeButton = new MidsSettingsButton { Text = "Close Mids", Dock = DockStyle.Fill };
            var chooseButton = new MidsSettingsButton { Text = "Install game data", Dock = DockStyle.Fill,
                Role = MidsSettingsButtonRole.Primary };
            emptyActions.Controls.Add(closeButton, 0, 0);
            emptyActions.Controls.Add(chooseButton, 2, 0);
            emptyView.Controls.Add(emptyActions, 0, 3);
            form.Controls.Add(choiceView);
            form.Controls.Add(emptyView);
            ThemeManager.ApplyToolColors(form);

            UpdateCheckResult? available = null;
            async Task RefreshChoicesAsync()
            {
                available = null;
                choices.Controls.Clear();
                providerChecks.Clear();
                status.Text = "Checking available game databases...";
                installButton.Enabled = false;
                retryButton.Visible = false;
                try
                {
                    var result = await UpdateUtils.CheckForUpdatesAsync(showFetchError: false);
                    if (form.IsDisposed) return;
                    available = result;
                    var installable = UpdateUtils.GetInstallableProviderUpdates(result);
                    foreach (var provider in ProviderStorageLayout.OfficialProviders)
                    {
                        var component = result.Components.FirstOrDefault(item =>
                            !item.IsApplication && item.Manifest.Provider == provider);
                        var canInstall = component is not null && installable.Contains(component);
                        var name = provider.ToString();
                        var checkbox = new CheckBox
                        {
                            Text = name,
                            Tag = canInstall ? component : null,
                            Enabled = canInstall,
                            Checked = canInstall,
                            Dock = DockStyle.Fill,
                            Font = new Font("Segoe UI", 12, FontStyle.Bold)
                        };
                        checkbox.CheckedChanged += (_, _) => installButton.Enabled =
                            providerChecks.Any(item => item.Checked);
                        providerChecks.Add(checkbox);
                        var card = new MidsCardPanel { Width = 680, Height = 76,
                            Margin = new Padding(0, 0, 0, 5), Padding = new Padding(16, 8, 16, 8) };
                        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
                        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
                        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
                        row.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
                        row.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
                        row.Controls.Add(checkbox, 0, 0);
                        row.Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight,
                            Text = canInstall ? "AVAILABLE" : component is null ? "COMING LATER" : "UNAVAILABLE",
                            Font = new Font("Segoe UI", 9, FontStyle.Bold) }, 1, 0);
                        var description = new Label { Name = "toolSubtitle", Dock = DockStyle.Fill,
                            Text = canInstall ? "Game database and images" : component is null
                                ? "Will appear here when released" : "Requires a newer Mids version" };
                        row.Controls.Add(description, 0, 1);
                        row.SetColumnSpan(description, 2);
                        card.Controls.Add(row);
                        ThemeManager.ApplyToolColors(card);
                        choices.Controls.Add(card);
                    }
                    installButton.Enabled = providerChecks.Any(item => item.Checked);
                    status.Text = installable.Count > 0
                        ? "Select more than one when additional databases become available."
                        : "No game databases are available for download yet.";
                }
                catch (Exception error)
                {
                    if (form.IsDisposed) return;
                    status.Text = $"Could not check available game data: {error.Message}";
                    retryButton.Visible = true;
                }
            }

            void ShowEmpty()
            {
                choiceView.Visible = false;
                emptyView.Visible = true;
                emptyView.BringToFront();
                form.ClientSize = new Size(522, 411);
            }

            continueButton.Click += (_, _) => ShowEmpty();
            closeButton.Click += (_, _) => form.Close();
            chooseButton.Click += async (_, _) =>
            {
                emptyView.Visible = false;
                choiceView.Visible = true;
                choiceView.BringToFront();
                form.ClientSize = new Size(790, 540);
                await RefreshChoicesAsync();
            };
            retryButton.Click += async (_, _) => await RefreshChoicesAsync();
            checkUpdates.LinkClicked += async (_, _) =>
            {
                if (await UpdateCoordinator.CheckAndHandleUpdatesAsync(form)) form.Close();
            };
            installButton.Click += (_, _) =>
            {
                var selected = providerChecks
                    .Where(item => item.Checked).Select(item => item.Tag).OfType<UpdateComponent>().ToArray();
                try
                {
                    if (available is not null && UpdateCoordinator.InstallSelectedDatabases(available, selected))
                        form.Close();
                }
                catch (Exception error) { status.Text = error.Message; }
            };
            localDatabase.LinkClicked += async (_, _) =>
            {
                using var selector = new DatabaseSelector(showCurrent: false, enableBrowse: true);
                if (selector.ShowDialog(form) != DialogResult.OK || string.IsNullOrWhiteSpace(selector.SelectedDatabase)) return;
                if (!await MainModule.MidsController.LoadData(selector.SelectedDatabase)) return;
                RestartMids();
                form.Close();
            };
            form.Shown += async (_, _) => await RefreshChoicesAsync();
            return form;
        }

        private static void RestartMids()
        {
            var launcher = Path.Combine(AppDataPaths.ExecutableRoot, "MidsLauncher.exe");
            var executable = File.Exists(launcher) ? launcher : Environment.ProcessPath
                ?? throw new FileNotFoundException("The Mids executable could not be found.");
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true });
        }

        private static void SignalLauncherReady()
        {
            var readyPath = Environment.GetEnvironmentVariable("MIDS_LAUNCH_READY_PATH");
            if (!string.IsNullOrWhiteSpace(readyPath) &&
                Path.GetDirectoryName(Path.GetFullPath(readyPath))?.TrimEnd(Path.DirectorySeparatorChar)
                    .Equals(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) == true)
            {
                using var marker = new FileStream(readyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                marker.Flush(flushToDisk: true);
            }
        }

        private void RunShutdown()
        {
            if (_shutdownRan) return;
            _shutdownRan = true;

            try
            {
                var cfg = MidsContext.Config;
                if (cfg is null) return;
                if (MainForm is not null && MainForm.WindowState is FormWindowState.Normal)
                {
                    cfg.Bounds = MainForm.Bounds;
                    cfg.WindowState = MainForm.WindowState.ToString();
                }

                cfg.SaveConfig();
                AssetManager.Shutdown();
            }
            catch
            {
                // never throw on shutdown
            }
        }

        private void OnMainFormClosed()
        {
            RunShutdown();
            ExitThread();
        }

        private void OnApplicationExit(object? sender, EventArgs e) => RunShutdown();

        private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
        {
            // Called on logoff/shutdown; keep it quick and non-blocking.
            RunShutdown();
        }
    }

}
