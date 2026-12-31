#nullable enable
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmMiniList
{
    private RichTextBox richTextBox1;
    private Label guideHeading;
    private Label guideContext;
    private FlowLayoutPanel respecOptions;
    private NumericUpDown respecLevel;
    private MidsSegmentedToggle respecDensity;
    private MidsVScrollPanel guideSections;

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.ThemeChanged -= ApplyTheme;
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(900, 740);
        MinimumSize = new Size(650, 500);
        StartPosition = FormStartPosition.CenterParent;
        Text = "In-Game Guide";
        KeyPreview = true;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135));
        var heading = ThemeManager.ToolHeading(Text, "A reference guide for applying this build in game");
        guideHeading = heading.Controls.OfType<Label>().First();
        header.Controls.Add(heading, 0, 0);
        var onTop = new CheckBox { AutoSize = true, Text = "Keep on top", Checked = true, Anchor = AnchorStyles.Right };
        TopMost = true;
        onTop.CheckedChanged += (_, _) => TopMost = onTop.Checked;
        header.Controls.Add(onTop, 1, 0);
        root.Controls.Add(header, 0, 0);
        guideContext = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Reference only — no changes are made in game" };
        root.Controls.Add(ThemeManager.ToolSection(guideContext), 0, 1);
        respecOptions = new FlowLayoutPanel { Name = "respecOptions", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 4, 0, 10), Visible = false };
        respecOptions.Controls.Add(new Label { Text = "Respec level", AutoSize = true, Margin = new Padding(0, 7, 8, 0) });
        respecLevel = new NumericUpDown { Name = "respecLevel", Minimum = 1, Maximum = 50, Value = 50, Width = 65 };
        respecDensity = new MidsSegmentedToggle { Name = "respecDensity", Width = 235, Height = 34, UseSettingsPalette = true, Margin = new Padding(15, 0, 0, 0) };
        respecDensity.SetItems("Compact", "Detailed");
        var minus = new MidsSettingsButton { Text = "−", Width = 32, AccessibleName = "Lower respec level" };
        var plus = new MidsSettingsButton { Text = "+", Width = 32, AccessibleName = "Raise respec level" };
        minus.Click += (_, _) => respecLevel.Value = Math.Max(respecLevel.Minimum, respecLevel.Value - 1);
        plus.Click += (_, _) => respecLevel.Value = Math.Min(respecLevel.Maximum, respecLevel.Value + 1);
        respecOptions.Controls.Add(minus);
        respecOptions.Controls.Add(respecLevel);
        respecOptions.Controls.Add(plus);
        respecOptions.Controls.Add(respecDensity);
        respecLevel.ValueChanged += (_, _) => RefreshRespec();
        respecDensity.SelectedIndexChanged += (_, _) => RefreshRespec();
        root.Controls.Add(respecOptions, 0, 2);
        var card = new MidsCardPanel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        richTextBox1 = new RichTextBox
        {
            Name = "richTextBox1", Dock = DockStyle.Fill, ReadOnly = true,
            DetectUrls = false, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 11),
            ScrollBars = RichTextBoxScrollBars.Vertical, HideSelection = false
        };
        card.Controls.Add(richTextBox1);
        guideSections = new MidsVScrollPanel { Name = "guideSections", Dock = DockStyle.Fill, Visible = false };
        card.Controls.Add(guideSections);
        guideSections.ClientSizeChanged += (_, _) => ReflowGuideSections();
        guideSections.AvailableClientWidthChanged += (_, _) => ReflowGuideSections();
        root.Controls.Add(card, 0, 3);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        var close = new MidsSettingsButton { Name = "closeTool", Text = "Close", Width = 100 };
        close.Click += (_, _) => Close();
        var copy = new MidsSettingsButton { Text = "Copy guide", Width = 120, Margin = new Padding(0, 0, 8, 0) };
        copy.Click += (_, _) => { if (!string.IsNullOrEmpty(richTextBox1.Text)) Clipboard.SetText(richTextBox1.Text); };
        footer.Controls.Add(close);
        footer.Controls.Add(copy);
        root.Controls.Add(ThemeManager.ToolFooter(footer), 0, 4);
        Controls.Add(root);
        ResumeLayout(true);
    }
}
