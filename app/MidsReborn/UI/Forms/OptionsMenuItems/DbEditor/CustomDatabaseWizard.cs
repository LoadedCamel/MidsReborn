using System.Globalization;
using Mids_Reborn.Core;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor;

internal sealed class CustomDatabaseWizard : Form
{
    private readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _displayName = new();
    private readonly TextBox _folderName = new();
    private readonly CheckBox _includeAssets = new() { Text = "Include source database assets", AutoSize = true };
    private readonly TextBox _version = new();
    private readonly DateTimePicker _date = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd" };
    private readonly NumericUpDown _issue = new() { Minimum = 1, Maximum = 999, Value = 1 };
    private readonly NumericUpDown _pageVolume = new() { Minimum = 1, Maximum = 999, Value = 1 };
    private readonly ComboBox _contentUnit = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TableLayoutPanel _identityFields = new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
    private bool _kindInitialized;

    public CustomDatabaseWizard(DatabaseSession source)
    {
        Text = "Create Custom Database";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 470);
        Padding = new Padding(20);

        _kind.Items.Add("Personal variant");
        _kind.Items.Add("New server database");
        _contentUnit.Items.AddRange([ProviderContentUnit.Page, ProviderContentUnit.Volume]);
        _contentUnit.SelectedIndex = 0;
        _version.Text = source.Manifest.PackageVersion;
        if (DateOnly.TryParseExact(source.Manifest.DatabaseIdentity.DatabaseDate, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            _date.Value = date.ToDateTime(TimeOnly.MinValue);
        _issue.Value = Math.Clamp(source.Manifest.DatabaseIdentity.Issue, 1, 999);
        _pageVolume.Value = Math.Clamp(source.Manifest.DatabaseIdentity.ContentUnitNumber, 1, 999);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            AutoSize = true
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(new Label
        {
            Text = $"Create an unsigned custom database derived from {source.DisplayName}.\r\n" +
                   $"Runtime compatibility remains {source.Provider}; the source package is never overwritten.",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 14)
        });
        root.Controls.Add(BuildBasics());
        root.Controls.Add(_includeAssets);
        root.Controls.Add(_identityFields);
        root.Controls.Add(BuildButtons());
        Controls.Add(root);

        _kind.SelectedIndexChanged += (_, _) => ApplyKindDefaults();
        _displayName.TextChanged += (_, _) =>
        {
            if (!_folderName.Modified) _folderName.Text = LocalDatabaseEditSession.CreateSafeName(_displayName.Text);
        };
        _kind.SelectedIndex = 0;
        _kindInitialized = true;
    }

    public CustomDatabaseCreationRequest? Request { get; private set; }

    private Control BuildBasics()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 0, 12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, "Database type", _kind);
        AddRow(layout, "Display name", _displayName);
        AddRow(layout, "Folder name", _folderName);
        return layout;
    }

    private void BuildIdentityFields()
    {
        _identityFields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        _identityFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _identityFields.Padding = new Padding(0, 14, 0, 0);
        AddRow(_identityFields, "Database version", _version);
        AddRow(_identityFields, "Database date", _date);
        AddRow(_identityFields, "Issue", _issue);
        AddRow(_identityFields, "Page / volume", _contentUnit);
        AddRow(_identityFields, "Page / volume number", _pageVolume);
    }

    private Control BuildButtons()
    {
        BuildIdentityFields();
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var create = new Button { Text = "Create Database", AutoSize = true, DialogResult = DialogResult.None };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        create.Click += (_, _) => Accept();
        panel.Controls.Add(create);
        panel.Controls.Add(cancel);
        AcceptButton = create;
        CancelButton = cancel;
        return panel;
    }

    private void ApplyKindDefaults()
    {
        var newServer = _kind.SelectedIndex == 1;
        _identityFields.Visible = newServer;
        _includeAssets.Enabled = !newServer;
        if (newServer || !_kindInitialized || !_includeAssets.Focused) _includeAssets.Checked = true;
    }

    private void Accept()
    {
        var display = _displayName.Text.Trim();
        var folder = LocalDatabaseEditSession.CreateSafeName(_folderName.Text);
        if (display.Length == 0 || folder.Length == 0)
        {
            MessageBox.Show(this, "Enter a display name and folder name.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
            .Any(database => database.DisplayName.Equals(display, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "That database display name is already installed. Enter a unique name.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var bundlePath = Path.Combine(DatabaseTrustPolicy.CustomDatabaseRoot, folder);
        if (Directory.Exists(bundlePath) || File.Exists(bundlePath))
        {
            MessageBox.Show(this, "That Custom folder name is already in use. Enter a unique folder name.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var kind = _kind.SelectedIndex == 1
            ? CustomDatabaseKind.NewServer
            : CustomDatabaseKind.PersonalVariant;
        Request = new CustomDatabaseCreationRequest(
            display,
            folder,
            kind,
            kind == CustomDatabaseKind.NewServer || _includeAssets.Checked
                ? CustomAssetCopyMode.EffectiveSourceOverlay
                : CustomAssetCopyMode.ChangedAssetsOnly,
            _version.Text.Trim(),
            DateOnly.FromDateTime(_date.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (int)_issue.Value,
            (int)_pageVolume.Value,
            (ProviderContentUnit)_contentUnit.SelectedItem!);
        DialogResult = DialogResult.OK;
        Close();
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control control)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 8, 7) }, 0, row);
        control.Dock = DockStyle.Top;
        control.Margin = new Padding(0, 4, 0, 4);
        layout.Controls.Add(control, 1, row);
    }
}
