using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.ImportExportItems;

public partial class ImportCode
{
    private TextBox tbChunkBox = null!;
    private Label importStatus = null!;

    private void InitializeComponent()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11);
        ClientSize = new Size(840, 540);
        MinimumSize = new Size(620, 400);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        Text = "Import Build";

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16, 14, 16, 12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.Controls.Add(ThemeManager.ToolHeading("Import Build", "Paste a build code or open a text attachment"), 0, 0);

        var guidance = new Label
        {
            Dock = DockStyle.Fill,
            Text = "For legacy MxD codes, select the correct database before importing. You can also drop a .txt file into the box below.",
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false
        };
        layout.Controls.Add(ThemeManager.ToolSection(guidance), 0, 1);

        tbChunkBox = new TextBox
        {
            Name = "tbChunkBox",
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 10),
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AcceptsReturn = true,
            PlaceholderText = "Paste build data here…",
            AccessibleName = "Build data to import"
        };
        layout.Controls.Add(ThemeManager.ToolSection(tbChunkBox, "Build data"), 0, 2);

        var commands = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        var browseButton = new MidsSettingsButton { Text = "Open text file…", Dock = DockStyle.Fill, AccessibleName = "Open build data text file" };
        browseButton.Click += (_, _) => BrowseForDatachunk();
        commands.Controls.Add(browseButton, 0, 0);
        importStatus = new Label { Name = "toolWarning", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, Padding = new Padding(10, 0, 0, 0), AccessibleName = "Import status" };
        commands.Controls.Add(importStatus, 1, 0);
        var cancelButton = new MidsSettingsButton { Text = "Cancel", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
        commands.Controls.Add(cancelButton, 2, 0);
        var importButton = new MidsSettingsButton { Text = "Import", Dock = DockStyle.Fill, Role = MidsSettingsButtonRole.Primary };
        importButton.Click += BdImport_Click;
        commands.Controls.Add(importButton, 3, 0);
        layout.Controls.Add(ThemeManager.ToolFooter(commands), 0, 3);

        AcceptButton = importButton;
        CancelButton = cancelButton;
        Controls.Add(layout);
        ResumeLayout(true);
    }
}
