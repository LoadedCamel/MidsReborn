using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor
{
    public partial class frmDBEdit : Form
    {
        private Button btnClose;

        private Button btnEditEnh;

        private Button btnEditEntity;

        private Button btnEditIOSetPvE;

        private Button btnPSBrowse;

        private Button btnRecipe;

        private Button btnSalvage;
        private Button exportIndexes;


        private bool Initialized;
        private Label Label1;
        private Label Label11;
        private Label Label13;
        private Label Label15;
        private Label Label2;
        private Label Label3;
        private Label Label4;
        private Label Label5;
        private Label Label6;
        private Label Label7;
        private Label Label9;
        private Label lblCountAT;
        private Label lblCountEnh;
        private Label lblCountFX;
        private Label lblCountIOSet;
        private Label lblCountPS;
        private Label lblCountPwr;
        private Label lblCountRecipe;
        private Label lblCountSalvage;
        private Label lblDate;
        private frmBusy? _frmBusy;
        private LocalDatabaseEditSession? _editSession;
        private IDisposable? _ownedEditorContext;
        private bool _preparing;
        private bool _saving;
        private readonly Label _sessionStatus = new() { AutoSize = true, Padding = new Padding(8), ForeColor = Color.White };
        private bool SourceIsCustom => _editSession?.SourceIsCustom ??
            DatabaseSessionManager.Instance.Current.TrustKind == DatabaseTrustKind.CustomUnsigned;
        private readonly Button _restorePreviousButton;
        private bool _committed;
        private bool _closingAfterDecision;
        private bool _editorInitializationCompleted;

        public frmDBEdit() : this(LocalDatabaseEditorContext.Current)
        {
        }

        public frmDBEdit(LocalDatabaseEditSession? editSession)
        {
            _editSession = editSession;
            Load += frmDBEdit_Load;
            Initialized = false;
            InitializeComponent();
            var componentResourceManager = new ComponentResourceManager(typeof(frmDBEdit));
            Icon = Resources.MRB_Icon_Concept;
            Name = nameof(frmDBEdit);
            btnDbCreate.Text = SourceIsCustom
                ? @"Save as New Custom Database..."
                : @"Create Custom Database...";
            btnSaveChanges.Text = @"Save Changes";
            btnSaveChanges.Visible = true;
            btnSaveChanges.BackColor = Color.MediumSeaGreen;
            btnClose.Text = @"Close";
            txtDBVer.Cursor = Cursors.Hand;
            txtDBVer.Click += DatabaseVersion_Click;
            lblDate.Cursor = Cursors.Hand;
            lblDate.Click += DatabaseDate_Click;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + 43);
            _restorePreviousButton = new Button
            {
                BackColor = Color.SteelBlue,
                FlatStyle = FlatStyle.Popup,
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(300, 625),
                Name = "btnRestorePrevious",
                Size = new Size(234, 31),
                Text = @"Restore Previous Version",
                UseVisualStyleBackColor = false,
                Enabled = File.Exists(Path.Combine(
                    Path.GetDirectoryName(DatabaseSessionManager.Instance.Current.PackagePath) ?? string.Empty,
                    ".previous",
                    Path.GetFileName(DatabaseSessionManager.Instance.Current.PackagePath)))
            };
            _restorePreviousButton.Click += RestorePreviousButton_Click;
            Controls.Add(_restorePreviousButton);
            DbEditorResponsiveLayout.ConfigureDatabaseMenu(
                this,
                tableLayoutPanel1,
                tableLayoutPanel3,
                tableLayoutPanel2,
                [btnDbCreate, btnSaveChanges, _restorePreviousButton, btnClose], _sessionStatus);
            UpdateSessionStatus();
            Shown += frmDBEdit_Shown;
            FormClosing += frmDBEdit_FormClosing;
            FormClosed += (_, _) =>
            {
                _ownedEditorContext?.Dispose();
                _ownedEditorContext = null;
            };
        }

        private NumericUpDown UdIssue
        {
            get => udIssue;
            [MethodImpl(MethodImplOptions.Synchronized)]
            set
            {
                KeyPressEventHandler pressEventHandler = udIssue_KeyPress;
                EventHandler eventHandler = udIssue_ValueChanged;
                if (udIssue != null)
                {
                    udIssue.KeyPress -= pressEventHandler;
                    udIssue.ValueChanged -= eventHandler;
                }

                udIssue = value;
                if (udIssue == null)
                    return;
                udIssue.KeyPress += pressEventHandler;
                udIssue.ValueChanged += eventHandler;
            }
        }

        private NumericUpDown UdPageVol
        {
            get => udPageVol;
            [MethodImpl(MethodImplOptions.Synchronized)]
            set
            {
                KeyPressEventHandler pressEventHandler = udPageVol_KeyPress;
                EventHandler eventHandler = udPageVol_ValueChanged;
                if (udPageVol != null)
                {
                    udPageVol.KeyPress -= pressEventHandler;
                    udPageVol.ValueChanged -= eventHandler;
                }

                udPageVol = value;
                if (udPageVol == null)
                    return;
                udPageVol.KeyPress += pressEventHandler;
                udPageVol.ValueChanged += eventHandler;
            }
        }

        private void btnClose_Click(object sender, EventArgs e)
        {
            if (_editSession is not null) MidsContext.Config.CoDEffectFormat = false;
            Close();
        }

        private async void btnEditEnh_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using frmEnhEdit f = new frmEnhEdit();
            f.ShowDialog();
            DisplayInfo();
        }

        private async void btnEditEntity_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using frmEntityListing f = new frmEntityListing();
            f.ShowDialog();
        }

        private async void btnEditIOSet_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using (frmSetListing f = new frmSetListing())
            {
                f.ShowDialog();
            }
            DisplayInfo();
        }

        private void btnFileReport_Click(object sender, EventArgs e)
        {
            MessageBox.Show(AppDataPaths.FileData, "File Loading Report", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async void btnPSBrowse_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using (frmPowerBrowser f = new frmPowerBrowser())
            {
                f.ShowDialog();
            }
            DisplayInfo();
        }

        private async void btnRecipe_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using frmRecipeEdit f = new frmRecipeEdit();
            f.ShowDialog();
        }

        private async void btnSalvage_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using frmSalvageEdit f = new frmSalvageEdit();
            f.ShowDialog();
        }

        private void DisplayInfo()
        {
            if (MainModule.MidsController.Toon == null) return;
            Initialized = false;
            lblDate.Text = DatabaseAPI.Database.Date.ToString("MM/dd/yyyy");
            SetNumericValue(UdIssue, DatabaseAPI.Database.Issue);
            SetNumericValue(UdPageVol, DatabaseAPI.Database.PageVol);
            txtPageVol.Text = DatabaseAPI.Database.PageVolText;
            lblCountAT.Text = Convert.ToString(DatabaseAPI.Database.Classes.Length, CultureInfo.InvariantCulture);
            lblCountEnh.Text = DatabaseAPI.Database.Enhancements.Length.ToString("#,###,##0");
            lblCountIOSet.Text = DatabaseAPI.Database.EnhancementSets.Count.ToString("#,###,##0");
            lblCountPS.Text = DatabaseAPI.Database.Powersets.Length.ToString("#,###,##0");
            lblCountPwr.Text = DatabaseAPI.Database.Power.Length.ToString("#,###,##0");
            txtDBVer.Text = Convert.ToString(DatabaseAPI.Database.Version, CultureInfo.InvariantCulture);
            var num1 = 0;
            var num2 = DatabaseAPI.Database.Power.Length - 1;
            for (var index = 0; index <= num2; ++index)
                num1 += DatabaseAPI.Database.Power[index].Effects.Length;
            lblCountFX.Text = num1.ToString("#,###,##0");
            var num3 = 0;
            var num4 = DatabaseAPI.Database.Recipes.Length - 1;
            for (var index = 0; index <= num4; ++index)
                num3 += DatabaseAPI.Database.Recipes[index].Item.Length;
            lblCountRecipe.Text = num3.ToString("#,###,##0");
            lblCountSalvage.Text = DatabaseAPI.Database.Salvage.Length.ToString("#,###,##0");
            Initialized = true;
        }

        internal static void SetNumericValue(NumericUpDown control, int value)
        {
            control.Value = Math.Clamp(Convert.ToDecimal(value), control.Minimum, control.Maximum);
        }

        private static void RefreshMainWindowTitle()
        {
            MainWindow2.MainInstance?.UpdateTitle();
        }

        private void frmDBEdit_Load(object? sender, EventArgs e)
        {
            Text = $@"{DatabaseAPI.DatabaseName} — Database Editor";
            UpdateModifierUiMode();
            DisplayInfo();
        }

        private void frmDBEdit_Shown(object? sender, EventArgs e)
        {
            if (_editorInitializationCompleted || _editSession is null) return;
            _editorInitializationCompleted = true;
            _editSession.CompleteEditorInitialization();
        }

        private void UpdateSessionStatus()
        {
            _sessionStatus.Text = SourceIsCustom
                ? "Custom database · Save Changes updates this custom database; Save as New creates another copy."
                : "Provider database · Save Changes updates this provider; a future provider update may replace local edits.";
        }

        internal async Task<bool> EnsureEditSessionAsync()
        {
            if (_preparing || _saving) return false;
            if (_editSession is not null) return true;
            _preparing = true;
            var enabledControls = new Control[] { tableLayoutPanel1, tableLayoutPanel3, btnDbCreate, btnSaveChanges, _restorePreviousButton, btnClose };
            var enabled = enabledControls.Select(control => control.Enabled).ToArray();
            foreach (var control in enabledControls) control.Enabled = false;
            _sessionStatus.Text = "Preparing an editing draft… Your database changes only when you save.";
            UseWaitCursor = true;
            try
            {
                var progress = new Progress<string>(stage => { if (!IsDisposed && _preparing) _sessionStatus.Text = stage; });
                var session = await LocalDatabaseEditSession.BeginAsync(progress: progress);
                try { _ownedEditorContext = LocalDatabaseEditorContext.Begin(session); }
                catch { session.Dispose(); throw; }
                _editSession = session;
                DisplayInfo();
                frmDBEdit_Shown(this, EventArgs.Empty);
                btnClose.Text = "Discard / Close";
                return true;
            }
            catch (Exception ex)
            {
                _ownedEditorContext?.Dispose();
                _ownedEditorContext = null;
                _editSession = null;
                _editorInitializationCompleted = false;
                MessageBox.Show(this, ex.Message, "Could not prepare Database Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                _preparing = false;
                UseWaitCursor = false;
                for (var i = 0; i < enabledControls.Length; i++) enabledControls[i].Enabled = enabled[i];
                UpdateSessionStatus();
            }
        }

        internal Task<bool> PrepareChildDatabaseAccessAsync() => EnsureEditSessionAsync();

        private void udIssue_KeyPress(object? sender, KeyPressEventArgs e)
        {
            if (!MainModule.MidsController.IsAppInitialized || _editSession is null) return;
            DatabaseAPI.Database.Issue = Convert.ToInt32(UdIssue.Value);
            RefreshMainWindowTitle();
        }

        private async void udIssue_ValueChanged(object? sender, EventArgs e)
        {
            if (!MainModule.MidsController.IsAppInitialized || !Initialized) return;
            var value = Convert.ToInt32(UdIssue.Value);
            if (!await EnsureEditSessionAsync()) { DisplayInfo(); return; }
            DatabaseAPI.Database.Issue = value;
            DisplayInfo();
            RefreshMainWindowTitle();
        }

        private void udPageVol_KeyPress(object? sender, KeyPressEventArgs e)
        {
            if (!MainModule.MidsController.IsAppInitialized || _editSession is null) return;
            DatabaseAPI.Database.PageVol = Convert.ToInt32(UdPageVol.Value);
            RefreshMainWindowTitle();
        }

        private async void udPageVol_ValueChanged(object? sender, EventArgs e)
        {
            if (!MainModule.MidsController.IsAppInitialized || !Initialized) return;
            var value = Convert.ToInt32(UdPageVol.Value);
            if (!await EnsureEditSessionAsync()) { DisplayInfo(); return; }
            DatabaseAPI.Database.PageVol = value;
            DisplayInfo();
            RefreshMainWindowTitle();
        }

        private async void btnExportJSON_Click(object sender, EventArgs e)
        {
            if (SourceIsCustom && !await EnsureEditSessionAsync()) return;
            ISerialize serializer = Serializer.GetSerializer();
            using frmProgress prg = new frmProgress {WindowTitle = "DB Export progress", OperationText = "", Value = 0};
            prg.Show(this);
            DatabaseAPI.SaveJsonDatabaseProgress(serializer, prg.Handle, this);
            prg.Close();
            prg.Dispose();
        }

        private async void btnJsonImporter_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using var form = new frmClassAttributes();
            form.ShowDialog(this);
        }

        private async void btnSaveChanges_Click(object sender, EventArgs e)
        {
            if (_preparing || _saving) return;
            await SaveDatabaseAsync(new LocalDatabaseSaveRequest(
                LocalDatabaseSaveMode.EditCurrent,
                LoadAfterSaving: ShouldLoadAfterSaving()));
        }

        private async void btnAttribModEdit_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using var form = new frmClassAttributes();
            form.ShowDialog(this);
        }

        private void UpdateModifierUiMode()
        {
            btnJsonImporter.Text = @"Named Tables Viewer";
            btnAttribModEdit.Text = @"Class Attributes";
        }

        private async void btnGCMIO_Click(object sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using var gcmEditor = new FrmGCMEditor();
            gcmEditor.ShowDialog(this);
        }

        private void txtPageVol_MouseHover(object sender, EventArgs e)
        {
            txtPageVol.ForeColor = Color.Gold;
        }

        private async void txtPageVol_Click(object sender, EventArgs e)
        {
            if (!await EnsureEditSessionAsync()) return;
            switch (txtPageVol.Text)
            {
                case "Page":
                    txtPageVol.Text = @"Volume";
                    break;
                case "Volume":
                    txtPageVol.Text = @"Page";
                    break;
                case "PageVol":
                    txtPageVol.Text = @"Volume";
                    break;
            }

            DatabaseAPI.Database.PageVolText = txtPageVol.Text;
            RefreshMainWindowTitle();
        }

        private void txtPageVol_MouseLeave(object sender, EventArgs e)
        {
            txtPageVol.ForeColor = Color.White;
        }

        private async void DatabaseVersion_Click(object? sender, EventArgs e)
        {
            if (!await EnsureEditSessionAsync()) return;
            var result = InputBox.Show(
                "Enter the local database version. Saving marks this provider database as locally modified.",
                "Local Database Version",
                false,
                DatabaseAPI.Database.Version.ToString(),
                InputBox.InputBoxIcon.Info,
                ValidateDatabaseVersion);
            if (!result.OK || !Version.TryParse(result.Text.Trim(), out var version)) return;
            DatabaseAPI.Database.Version = version;
            DisplayInfo();
            RefreshMainWindowTitle();
        }

        private async void DatabaseDate_Click(object? sender, EventArgs e)
        {
            if (!await EnsureEditSessionAsync()) return;
            var initial = DateOnly.FromDateTime(DatabaseAPI.Database.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var result = InputBox.Show(
                "Enter the local database date as YYYY-MM-DD. Saving marks this provider database as locally modified.",
                "Local Database Date",
                false,
                initial,
                InputBox.InputBoxIcon.Info,
                ValidateDatabaseDate);
            if (!result.OK || !DateOnly.TryParseExact(result.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date)) return;
            DatabaseAPI.Database.Date = date.ToDateTime(TimeOnly.MinValue);
            DisplayInfo();
            RefreshMainWindowTitle();
        }

        private static void ValidateDatabaseVersion(object? sender, InputBoxValidatingArgs e)
        {
            if (Version.TryParse(e.Text.Trim(), out _)) return;
            e.Cancel = true;
            e.Message = "Enter a valid version such as 2026.8.1201.";
        }

        private static void ValidateDatabaseDate(object? sender, InputBoxValidatingArgs e)
        {
            if (DateOnly.TryParseExact(e.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) return;
            e.Cancel = true;
            e.Message = "Enter the date as YYYY-MM-DD.";
        }

        private async void btnDbCreate_Click(object sender, EventArgs e)
        {
            if (_preparing || _saving) return;
            using var wizard = new CustomDatabaseWizard(DatabaseSessionManager.Instance.Current);
            if (wizard.ShowDialog(this) != DialogResult.OK || wizard.Request is null) return;
            await SaveDatabaseAsync(new LocalDatabaseSaveRequest(
                LocalDatabaseSaveMode.CreateCustom,
                wizard.Request.DisplayName,
                wizard.Request,
                ShouldLoadAfterSaving()));
        }

        private async Task<bool> SaveDatabaseAsync(LocalDatabaseSaveRequest request)
        {
            if (!await EnsureEditSessionAsync()) return false;
            if (request.Mode == LocalDatabaseSaveMode.EditCurrent && !_editSession!.IsDirty)
            {
                MessageBox.Show(this,
                    "No database changes have been made. There is nothing to save.",
                    "Database unchanged", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            _saving = true;
            tableLayoutPanel1.Enabled = tableLayoutPanel3.Enabled = false;
            UseWaitCursor = true;
            btnDbCreate.Enabled = btnSaveChanges.Enabled = btnClose.Enabled = false;
            try
            {
                var result = await _editSession!.SaveAsync(request, CancellationToken.None);
                _committed = true;
                _closingAfterDecision = true;
                    var activationMessage = result.Activated
                        ? "The saved database is now active; no restart is required."
                        : "The database was saved but was not loaded.";
                MessageBox.Show(this,
                    $"'{result.DisplayName}' was validated and written to:\r\n{result.PackagePath}\r\n\r\n" +
                    $"{result.ChangedRecords.Count} record or asset change(s) were saved. {activationMessage}",
                    "Database saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Database save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                _saving = false;
                tableLayoutPanel1.Enabled = tableLayoutPanel3.Enabled = true;
                UseWaitCursor = false;
                btnDbCreate.Enabled = btnSaveChanges.Enabled = btnClose.Enabled = true;
            }
        }

        private async void RestorePreviousButton_Click(object? sender, EventArgs e)
        {
            if (_preparing || _saving) return;
            if (MessageBox.Show(this,
                    "Restore the previous automatic backup of this database? The current local edits will be replaced.",
                    "Restore previous database", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            if (!await EnsureEditSessionAsync()) return;
            try
            {
                _saving = true;
                tableLayoutPanel1.Enabled = tableLayoutPanel3.Enabled = false;
                UseWaitCursor = true;
                await _editSession!.RestorePreviousAsync(CancellationToken.None);
                _committed = true;
                _closingAfterDecision = true;
                MessageBox.Show(this, "The previous database was restored and activated.",
                    "Database restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Restore failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _saving = false;
                tableLayoutPanel1.Enabled = tableLayoutPanel3.Enabled = true;
                UseWaitCursor = false;
            }
        }

        private async void frmDBEdit_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_committed || _closingAfterDecision) return;
            if (_preparing || _saving) { e.Cancel = true; return; }
            if (_editSession is null) return;
            IReadOnlyCollection<string> changed;
            try { changed = _editSession.ChangedRecords; }
            catch (Exception ex)
            {
                e.Cancel = true;
                MessageBox.Show(this, ex.Message, "Cannot inspect database changes", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var changedAssets = _editSession.ChangedAssets;
            if (changed.Count == 0 && changedAssets.Count == 0) return;
            var choice = MessageBox.Show(this,
                $"Save {changed.Count} changed record(s) and {changedAssets.Count} changed asset(s)?\r\n\r\n" +
                (_editSession.SourceIsCustom
                    ? "Yes updates this custom database. No discards the isolated edits. Cancel returns to the editor."
                    : "Yes saves this provider database. A future provider update may replace these local edits. No discards the isolated edits. Cancel returns to the editor."),
                "Unsaved database changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Cancel) { e.Cancel = true; return; }
            if (choice == DialogResult.No) return;
            e.Cancel = true;
            var saved = await SaveDatabaseAsync(new LocalDatabaseSaveRequest(
                LocalDatabaseSaveMode.EditCurrent,
                LoadAfterSaving: ShouldLoadAfterSaving()));
            if (saved)
            {
                _closingAfterDecision = true;
                Close();
            }
        }

        private bool ShouldLoadAfterSaving()
        {
            return MessageBox.Show(this,
                       "Load this database after it is saved?",
                       "Load after saving",
                       MessageBoxButtons.YesNo,
                       MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private static void inputBox_Validating(object? sender, InputBoxValidatingArgs e)
        {
            if (e.Text.Trim().Length != 0) return;
            e.Cancel = true;
            e.Message = "Required";
        }

        private async void btnServerDataEdit_Click(object? sender, EventArgs e)
        {
            if (!await PrepareChildDatabaseAccessAsync()) return;
            using var iFrmServerData = new frmServerData();
            iFrmServerData.ShowDialog(this);
        }

    }
}
