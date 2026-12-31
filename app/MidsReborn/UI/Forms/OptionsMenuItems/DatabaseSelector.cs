using System.Diagnostics;
using Mids_Reborn.Core;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems;

public sealed class DatabaseSelector : Form
{
    private readonly bool _showCurrent;
    private readonly bool _enableBrowse;
    private readonly TextBox _search = new();
    private readonly FlowLayoutPanel _choices = new();
    private readonly Label _detailTitle = new();
    private readonly Label _details = new();
    private readonly Label _path = new();
    private readonly MidsSettingsButton _switch = new();
    private readonly Dictionary<string, MidsSettingsButton> _rows = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<InstalledDatabaseDescriptor> _installed = [];
    private string? _currentPath;
    private string? _selectedPath;

    public string? SelectedDatabase;

    public DatabaseSelector(bool showCurrent = true, bool enableBrowse = false)
    {
        _showCurrent = showCurrent;
        _enableBrowse = enableBrowse;
        Text = "Mids Reborn — Switch Game Data";
        Icon = Resources.MRB_Icon_Concept;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(940, 600);
        MinimumSize = new Size(760, 500);
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 11);
        DoubleBuffered = true;
        BuildLayout();
        ThemeManager.ApplyToolColors(this);
        Shown += (_, _) => ReloadDatabases();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 20),
            ColumnCount = 1, RowCount = 4
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));

        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        heading.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "Switch game data",
            Font = new Font("Segoe UI", 21, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        heading.Controls.Add(new Label { Name = "toolSubtitle", Dock = DockStyle.Fill,
            Text = "Choose an installed database for the planner.", TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        root.Controls.Add(heading, 0, 0);

        _search.Dock = DockStyle.Fill;
        _search.Margin = new Padding(0, 4, 0, 8);
        _search.PlaceholderText = "Search installed databases";
        _search.AccessibleName = "Search installed databases";
        _search.TextChanged += (_, _) => RenderChoices();
        root.Controls.Add(_search, 0, 1);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Margin = new Padding(0, 8, 0, 8) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        var listCard = new MidsCardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0),
            Padding = new Padding(8) };
        _choices.Dock = DockStyle.Fill;
        _choices.AutoScroll = true;
        _choices.WrapContents = false;
        _choices.FlowDirection = FlowDirection.TopDown;
        _choices.Padding = new Padding(3);
        _choices.SizeChanged += (_, _) => ResizeChoiceRows();
        listCard.Controls.Add(_choices);
        content.Controls.Add(listCard, 0, 0);

        var detailCard = new MidsCardPanel { Dock = DockStyle.Fill, Margin = new Padding(8, 0, 0, 0),
            Padding = new Padding(18) };
        var detailLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        _detailTitle.Dock = DockStyle.Fill;
        _detailTitle.Font = new Font("Segoe UI", 16, FontStyle.Bold);
        _detailTitle.AutoEllipsis = true;
        _detailTitle.TextAlign = ContentAlignment.MiddleLeft;
        detailLayout.Controls.Add(_detailTitle, 0, 0);
        _details.Dock = DockStyle.Fill;
        _details.Padding = new Padding(0, 10, 0, 0);
        _details.AutoEllipsis = true;
        detailLayout.Controls.Add(_details, 0, 1);
        _path.Name = "toolSubtitle";
        _path.Dock = DockStyle.Fill;
        _path.AutoEllipsis = true;
        _path.TextAlign = ContentAlignment.MiddleLeft;
        detailLayout.Controls.Add(_path, 0, 2);
        detailCard.Controls.Add(detailLayout);
        content.Controls.Add(detailCard, 1, 0);
        root.Controls.Add(content, 0, 2);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var links = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 15, 0, 0) };
        AddLink(links, "Import .mrbdb…", async (_, _) => await ImportCustomAsync(selectFolder: false));
        AddLink(links, "Import folder…", async (_, _) => await ImportCustomAsync(selectFolder: true));
        AddLink(links, "Open custom folder", (_, _) => OpenCustomFolder());
        if (_enableBrowse)
            AddLink(links, "Browse…", async (_, _) => await BrowseForDatabaseAsync());
        footer.Controls.Add(links, 0, 0);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var cancel = new MidsSettingsButton { Text = "Cancel", Width = 100, Height = 40,
            Margin = new Padding(0, 4, 10, 0), DialogResult = DialogResult.Cancel };
        _switch.Text = "Switch database";
        _switch.Role = MidsSettingsButtonRole.Primary;
        _switch.Width = 176;
        _switch.Height = 40;
        _switch.Margin = new Padding(0, 4, 0, 0);
        _switch.Enabled = false;
        _switch.Click += (_, _) => SwitchSelected();
        actions.Controls.Add(cancel);
        actions.Controls.Add(_switch);
        footer.Controls.Add(actions, 1, 0);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        AcceptButton = _switch;
        CancelButton = cancel;
    }

    private static void AddLink(FlowLayoutPanel parent, string text, LinkLabelLinkClickedEventHandler action)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 16, 0),
            LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings.AccentStrong };
        link.LinkClicked += action;
        parent.Controls.Add(link);
    }

    private void ReloadDatabases(string? preferredPath = null)
    {
        _installed = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath);
        _currentPath = DatabaseSessionManager.Instance.Current.PackagePath;
        var eligible = _installed.Where(item => _showCurrent || !SamePath(item.PackagePath, _currentPath)).ToArray();
        _selectedPath = eligible.FirstOrDefault(item => SamePath(item.PackagePath, preferredPath))?.PackagePath
            ?? eligible.FirstOrDefault(item => SamePath(item.PackagePath, _selectedPath))?.PackagePath
            ?? eligible.FirstOrDefault(item => SamePath(item.PackagePath, _currentPath))?.PackagePath
            ?? eligible.FirstOrDefault(item => item.CanLoad)?.PackagePath
            ?? eligible.FirstOrDefault()?.PackagePath;
        RenderChoices();
    }

    private void RenderChoices()
    {
        if (IsDisposed) return;
        _choices.SuspendLayout();
        while (_choices.Controls.Count > 0) _choices.Controls[0].Dispose();
        _rows.Clear();
        var query = _search.Text.Trim();
        var visible = _installed
            .Where(item => _showCurrent || !SamePath(item.PackagePath, _currentPath))
            .Where(item => query.Length == 0 ||
                new[] { item.SelectionDisplayName, item.RuntimeProvider.ToString(), item.ContentLabel,
                    item.Version, item.IsCustom ? "custom" : "official" }
                    .Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (visible.All(item => !SamePath(item.PackagePath, _selectedPath)))
            _selectedPath = visible.FirstOrDefault(item => item.CanLoad)?.PackagePath
                ?? visible.FirstOrDefault()?.PackagePath;
        foreach (var custom in new[] { false, true })
        {
            var group = visible.Where(item => item.IsCustom == custom).ToArray();
            if (group.Length == 0) continue;
            var label = new Label { Name = "toolSubtitle", Text = custom ? "CUSTOM" : "OFFICIAL",
                Width = 420, Height = 28, Margin = new Padding(5, 4, 0, 1),
                Font = new Font("Segoe UI", 9, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            ThemeManager.ApplyToolColors(label);
            _choices.Controls.Add(label);
            foreach (var item in group)
            {
                var current = SamePath(item.PackagePath, _currentPath);
                var trust = !item.CanLoad ? "UNAVAILABLE" : item.IsCustom ? "CUSTOM" :
                    item.TrustKind == DatabaseTrustKind.OfficialProvider ? "OFFICIAL" :
                    item.TrustKind == DatabaseTrustKind.LocallyModifiedProvider ? "LOCAL EDITS" : "DEVELOPMENT";
                var row = new MidsSettingsButton
                {
                    Text = $"{item.SelectionDisplayName}    {(current ? "CURRENT · " : "")}{trust}",
                    AccessibleName = item.SelectionDisplayName,
                    AccessibleDescription = $"{item.RuntimeProvider}, {DescribeTrust(item.TrustKind)}" +
                                            (current ? ", current database" : ""),
                    Width = 420, Height = 52, Margin = new Padding(0, 0, 0, 3),
                    Padding = new Padding(15, 0, 8, 0), TextAlign = ContentAlignment.MiddleLeft,
                    Role = MidsSettingsButtonRole.Navigation,
                    Tag = SamePath(item.PackagePath, _selectedPath) ? "nav-selected" : null
                };
                row.Click += (_, _) => SelectDatabase(item.PackagePath);
                row.DoubleClick += (_, _) => SwitchSelected();
                _rows[item.PackagePath] = row;
                _choices.Controls.Add(row);
            }
        }
        if (visible.Length == 0)
            _choices.Controls.Add(new Label { Name = "toolSubtitle", AutoSize = true,
                Text = _installed.Count == 0 ? "No databases are installed. Import a custom database below." :
                    _installed.All(item => !_showCurrent && SamePath(item.PackagePath, _currentPath))
                        ? "No other databases are installed." : "No databases match your search.",
                Margin = new Padding(8, 14, 8, 8) });
        _choices.ResumeLayout(true);
        ResizeChoiceRows();
        UpdateDetails();
    }

    private void ResizeChoiceRows()
    {
        var width = Math.Max(120, _choices.ClientSize.Width - _choices.Padding.Horizontal - 22);
        foreach (Control row in _choices.Controls) row.Width = width;
    }

    private void SelectDatabase(string path)
    {
        _selectedPath = path;
        foreach (var (key, row) in _rows)
        {
            row.Tag = SamePath(key, path) ? "nav-selected" : null;
            row.Invalidate();
        }
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        var item = _installed.FirstOrDefault(database => SamePath(database.PackagePath, _selectedPath));
        if (item is null)
        {
            _detailTitle.Text = "No database selected";
            _details.Text = "Select an installed database to see its details.";
            _path.Text = string.Empty;
            _switch.Enabled = false;
            return;
        }
        _detailTitle.Text = item.SelectionDisplayName;
        var provenance = item.IsCustom ? $"Derived from {item.ParentDisplayName}" : "Official provider package";
        _details.Text = $"Provider:  {item.RuntimeProvider}\r\n\r\n" +
                        $"Version:  {item.Version}\r\n\r\n" +
                        $"Trust:  {DescribeTrust(item.TrustKind)}\r\n\r\n" +
                        $"Compatibility:  {(item.CanLoad ? "Ready to use" : item.StatusMessage)}\r\n\r\n" +
                        $"Source:  {provenance}";
        _path.Text = item.PackagePath;
        _switch.Enabled = item.CanLoad && !SamePath(item.PackagePath, _currentPath);
    }

    private static bool SamePath(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
        Path.GetFullPath(first).Equals(Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static string DescribeTrust(DatabaseTrustKind trustKind) => trustKind switch
    {
        DatabaseTrustKind.OfficialProvider => "Official provider",
        DatabaseTrustKind.DevelopmentUnsigned => "Development provider database",
        DatabaseTrustKind.CustomUnsigned => "Unsigned custom",
        DatabaseTrustKind.LocallyModifiedProvider => "Locally edited provider",
        _ => "Invalid or unsupported"
    };

    private void SwitchSelected()
    {
        var selected = _installed.FirstOrDefault(item => SamePath(item.PackagePath, _selectedPath));
        if (selected is null || SamePath(selected.PackagePath, _currentPath)) return;
        if (!selected.CanLoad)
        {
            MessageBox.Show(this, selected.StatusMessage, "Database unavailable",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SelectedDatabase = selected.PackagePath;
        DialogResult = DialogResult.OK;
        Close();
    }

    private async Task ImportCustomAsync(bool selectFolder)
    {
        string? path;
        if (selectFolder)
        {
            using var dialog = new FolderBrowserDialog { Description = "Select a custom database bundle folder" };
            path = dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }
        else
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Import a custom Mids database",
                Filter = "Mids database (*.mrbdb)|*.mrbdb",
                CheckFileExists = true
            };
            path = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            CustomDatabaseImportResult result;
            try
            {
                result = await new CustomDatabaseImportService().ImportAsync(path, replaceExistingId: false);
            }
            catch (CustomDatabaseImportConflictException conflict)
            {
                if (MessageBox.Show(this,
                    $"'{conflict.Existing.DisplayName}' is already installed. Replace the managed copy and retain its backup?",
                    "Custom Database Already Installed", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes) return;
                result = await new CustomDatabaseImportService().ImportAsync(path, replaceExistingId: true);
            }
            _search.Clear();
            ReloadDatabases(result.Database.PackagePath);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Custom Database Import Failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task BrowseForDatabaseAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select a provider database package",
            Filter = "Mids provider database (*.mrbdb)|*.mrbdb",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var selectedPath = dialog.FileName;
            var manifest = new MidsReborn.Data.ProviderPackageReader().ReadManifest(selectedPath);
            if (manifest.LocalDatabase.IsCustom)
            {
                CustomDatabaseImportResult imported;
                try
                {
                    imported = await new CustomDatabaseImportService().ImportAsync(selectedPath,
                        replaceExistingId: false);
                }
                catch (CustomDatabaseImportConflictException conflict)
                {
                    if (MessageBox.Show(this,
                        $"'{conflict.Existing.DisplayName}' is already installed. Replace it and retain a backup?",
                        "Custom Database Already Installed", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    imported = await new CustomDatabaseImportService().ImportAsync(selectedPath,
                        replaceExistingId: true);
                }
                selectedPath = imported.Database.PackagePath;
            }
            SelectedDatabase = selectedPath;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Database Import Failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenCustomFolder()
    {
        Directory.CreateDirectory(AppDataPaths.CustomDatabaseRoot);
        Process.Start(new ProcessStartInfo
        {
            FileName = AppDataPaths.CustomDatabaseRoot,
            UseShellExecute = true
        });
    }
}
