using System.Diagnostics;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

public sealed class BuildBackupManagerForm : Form
{
    private readonly BuildFilePersistenceService _service;
    private readonly DataGridView _grid = new();
    private readonly Label _summary = new();
    private BuildBackupCatalog _catalog = new();

    public BuildBackupManagerForm(BuildFilePersistenceService? service = null)
    {
        _service = service ?? BuildFilePersistenceService.Instance;
        Text = "Build Backup Manager";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(840, 520);
        Size = new Size(1040, 650);
        Font = new Font("Segoe UI", 9.5f);
        Icon = MRBResourceLib.Resources.MRB_Icon_Concept;

        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), RowCount = 3, ColumnCount = 1 };
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        heading.Controls.Add(new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 20f),
            Text = "Build Backups"
        });
        _summary.AutoSize = true;
        _summary.Margin = new Padding(0, 5, 0, 14);
        heading.Controls.Add(_summary);
        shell.Controls.Add(heading, 0, 0);

        ConfigureGrid();
        shell.Controls.Add(_grid, 0, 1);
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 14, 0, 0)
        };
        var close = Button("Close", MidsSettingsButtonRole.Secondary, (_, _) => Close());
        var restore = Button("Restore As…", MidsSettingsButtonRole.Primary, RestoreSelected);
        var openBackup = Button("Open Backup Folder", MidsSettingsButtonRole.Immediate, (_, _) => OpenBackupFolder());
        var openOriginal = Button("Open Original Folder", MidsSettingsButtonRole.Immediate, (_, _) => OpenOriginalFolder());
        actions.Controls.Add(close);
        actions.Controls.Add(restore);
        actions.Controls.Add(openBackup);
        actions.Controls.Add(openOriginal);
        shell.Controls.Add(actions, 0, 2);
        Controls.Add(shell);
        ThemeManager.ThemeChanged += ApplyTheme;
        FormClosed += (_, _) => ThemeManager.ThemeChanged -= ApplyTheme;
        Load += (_, _) => RefreshCatalog();
        ApplyTheme();
    }

    private static MidsSettingsButton Button(string text, MidsSettingsButtonRole role, EventHandler handler)
    {
        var button = new MidsSettingsButton { Text = text, Role = role, AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        button.Click += handler;
        return button;
    }

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AutoGenerateColumns = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.FromArgb(10, 18, 30);
        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.ColumnHeadersHeight = 36;
        _grid.MultiSelect = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.RowTemplate.Height = 34;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.Columns.Add(Column("OriginalName", "Build", 120));
        _grid.Columns.Add(Column("OriginalPath", "Original path", 230));
        _grid.Columns.Add(Column("Created", "Snapshot", 110));
        _grid.Columns.Add(Column("Format", "Format", 55));
        _grid.Columns.Add(Column("Database", "Database", 100));
        _grid.Columns.Add(Column("Character", "Character / archetype", 120));
        _grid.Columns.Add(Column("Size", "Size", 60));
        _grid.Columns.Add(Column("State", "State", 75));
    }

    private static DataGridViewTextBoxColumn Column(string name, string header, float weight) => new()
    {
        Name = name,
        HeaderText = header,
        FillWeight = weight
    };

    private void RefreshCatalog()
    {
        _catalog = _service.GetCatalog();
        _grid.Rows.Clear();
        foreach (var group in _catalog.Entries
                     .GroupBy(entry => entry.Metadata.OriginalPath, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => Path.GetFileName(group.Key), StringComparer.OrdinalIgnoreCase))
        {
            foreach (var entry in group.OrderByDescending(item => item.Metadata.CreatedAtUtc))
            {
                var index = _grid.Rows.Add(
                    entry.Metadata.OriginalName,
                    entry.Metadata.OriginalPath,
                    entry.Metadata.CreatedAtUtc.ToLocalTime().ToString("g"),
                    entry.Metadata.Format.ToString().ToUpperInvariant(),
                    string.IsNullOrWhiteSpace(entry.Metadata.DatabaseDisplayName) ? entry.Metadata.DatabaseProvider : entry.Metadata.DatabaseDisplayName,
                    string.Join(" · ", new[] { entry.Metadata.CharacterName, entry.Metadata.Archetype }.Where(value => !string.IsNullOrWhiteSpace(value))),
                    FormatBytes(entry.Size),
                    entry.Metadata.RecoveryOnly ? "Recovery" : entry.OriginalExists ? "Protected" : "Original missing");
                _grid.Rows[index].Tag = entry;
            }
        }

        _summary.Text = $"{_catalog.Count:N0} snapshots · {FormatBytes(_catalog.TotalBytes)}" +
                        (_catalog.Errors.Count > 0 ? $" · {_catalog.Errors.Count} corrupt metadata entries isolated" : string.Empty);
    }

    private BuildBackupEntry? SelectedEntry => _grid.SelectedRows.Count == 1
        ? _grid.SelectedRows[0].Tag as BuildBackupEntry
        : null;

    private void RestoreSelected(object? sender, EventArgs e)
    {
        var entry = SelectedEntry;
        if (entry == null) return;
        if (!_service.Validate(entry, out var error))
        {
            MessageBox.Show(this, error, "Backup Validation Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = entry.Metadata.Format == BuildFileFormat.Mbd
                ? "Mids build (*.mbd)|*.mbd"
                : "Legacy Mids build (*.mxd)|*.mxd",
            FileName = entry.Metadata.OriginalName,
            InitialDirectory = Directory.Exists(Path.GetDirectoryName(entry.Metadata.OriginalPath))
                ? Path.GetDirectoryName(entry.Metadata.OriginalPath)
                : MidsContext.Config?.BuildsPath
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var result = RestoreWithBackupProtection(entry, dialog.FileName);
        if (!result.Succeeded)
        {
            MessageBox.Show(this, result.Error, "Restore Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.Warning))
        {
            MessageBox.Show(this, result.Warning, "Build Restored with a Warning", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        RefreshCatalog();
        if (MessageBox.Show(this,
                $"The snapshot was restored to:\r\n{dialog.FileName}\r\n\r\nOpen the restored build now?",
                "Build Restored", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
        if (Path.GetExtension(dialog.FileName).Equals(".mbd", StringComparison.OrdinalIgnoreCase))
        {
            BuildManager.Instance.LoadFromFile(dialog.FileName);
        }
        else
        {
            Stream? stream = null;
            MainModule.MidsController.Toon.Load(dialog.FileName, ref stream);
            stream?.Dispose();
        }
    }

    private BuildFilePersistenceResult RestoreWithBackupProtection(BuildBackupEntry entry, string destination)
    {
        var settings = MidsContext.Config?.BuildStorage ?? new BuildStorageSettings();
        while (true)
        {
            var result = _service.Restore(entry, destination, settings);
            if (result.Status != BuildFilePersistenceStatus.BackupRequiredFailed) return result;

            var choice = MessageBox.Show(this,
                "Mids could not protect the existing destination before restoring, so it has not been changed.\r\n\r\n" +
                $"{result.Error}\r\n\r\n" +
                "Retry: try destination protection again\r\n" +
                "Ignore: restore this operation without protecting the destination\r\n" +
                "Abort: cancel the restore",
                "Destination Backup Required", MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (choice == DialogResult.Retry) continue;
            if (choice == DialogResult.Abort) return result;
            return _service.Restore(entry, destination, settings, saveWithoutRequiredBackup: true);
        }
    }

    private void OpenBackupFolder()
    {
        var entry = SelectedEntry;
        var path = entry == null ? _service.BackupRoot : Path.GetDirectoryName(entry.SnapshotPath)!;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void OpenOriginalFolder()
    {
        var entry = SelectedEntry;
        var path = entry == null ? null : Path.GetDirectoryName(entry.Metadata.OriginalPath);
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            MessageBox.Show(this, "The original folder no longer exists.", "Original Folder", MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void ApplyTheme()
    {
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        BackColor = palette.Page;
        ForeColor = palette.Text;
        _grid.BackgroundColor = palette.Page;
        _grid.GridColor = palette.Border;
        _grid.DefaultCellStyle.BackColor = palette.Card;
        _grid.DefaultCellStyle.ForeColor = palette.Text;
        _grid.DefaultCellStyle.SelectionBackColor = palette.NavigationSelectedTop;
        _grid.DefaultCellStyle.SelectionForeColor = palette.Text;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = palette.CardRaised;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = palette.Text;
        _grid.EnableHeadersVisualStyles = false;
        _summary.ForeColor = palette.MutedText;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }
}
