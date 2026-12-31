using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms;

partial class frmBuildSalvageHud
{
    private Label lblEnhObtained = null!, obtainedCount = null!, remaining = null!, percentage = null!;
    private Mids_Reborn.UI.Forms.Controls.ProgressBarEx obtainedProgress = null!;
    protected override void Dispose(bool disposing)
    {
        if (disposing) Mids_Reborn.UI.Theming.ThemeManager.ThemeChanged -= UpdateColorTheme;
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10.5f);
        ClientSize = new Size(620, 292);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        KeyPreview = true;
        Text = "Enhancement Check Mode";
        var layout = new TableLayoutPanel { Name = "toolBody", Dock = DockStyle.Fill, Padding = new Padding(10), RowCount = 6, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var h in new[] { 32, 24, 84, 60, 24, 42 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        Controls.Add(layout);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        var title = new Label { Text = "Enhancement Check Mode", Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold), Cursor = Cursors.SizeAll };
        title.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) dragOrigin = e.Location; };
        title.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Left + e.X - dragOrigin.X, Top + e.Y - dragOrigin.Y); };
        var close = new Button { Text = "×", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TabStop = false };
        close.Click += (_, _) => Close();
        var icon = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(3), Image = MRBResourceLib.Resources.MRB_Icon_Concept.ToBitmap() };
        icon.Disposed += (_, _) => icon.Image?.Dispose();
        header.Controls.Add(icon, 0, 0);
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(close, 2, 0);
        var caption = new MidsCardPanel { Name = "toolFooter", Dock = DockStyle.Fill, Padding = Padding.Empty, Margin = Padding.Empty };
        caption.Controls.Add(header);
        layout.Controls.Add(caption);
        layout.Controls.Add(new Label { Text = "Click a slotted enhancement to toggle Obtained.", Dock = DockStyle.Fill });
        var progress = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        progress.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        progress.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        lblEnhObtained = new Label { Name = "lblEnhObtained", Dock = DockStyle.Fill };
        remaining = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 16, FontStyle.Bold), Margin = Padding.Empty };
        obtainedCount = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 16, FontStyle.Bold), Margin = Padding.Empty };
        percentage = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Margin = Padding.Empty };
        obtainedProgress = new Mids_Reborn.UI.Forms.Controls.ProgressBarEx { Name = "obtainedProgress", Dock = DockStyle.Fill, Maximum = 100, ShowValue = false, Margin = new Padding(6, 5, 6, 5) };
        var finished = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
        finished.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        finished.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        finished.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        finished.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        finished.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        finished.Controls.Add(lblEnhObtained, 0, 0); finished.SetColumnSpan(lblEnhObtained, 3);
        finished.Controls.Add(obtainedCount, 0, 1);
        finished.Controls.Add(obtainedProgress, 1, 1); finished.Controls.Add(percentage, 2, 1);
        var remainder = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty };
        remainder.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        remainder.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        remainder.Controls.Add(new Label { Text = "Remaining:", Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 0);
        remainder.Controls.Add(remaining, 0, 1);
        progress.Controls.Add(ThemeManager.ToolSection(finished), 0, 0);
        progress.Controls.Add(ThemeManager.ToolSection(remainder), 1, 0);
        layout.Controls.Add(progress);
        layout.Controls.Add(new Label { Text = "Mark obtained only when it matches the build:\nvariant, level and boosts where applicable.\nA recipe, salvage or catalyst alone is not the finished item.", Dock = DockStyle.Fill });
        layout.Controls.Add(new Label { Text = "Manual tracking • No game connection • Closing this panel exits check mode.", Dock = DockStyle.Fill });
        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var exit = new MidsSettingsButton { Text = "Exit check mode", AutoSize = true };
        exit.Click += (_, _) => Close();
        var recipe = new MidsSettingsButton { Name = "openRecipeViewer", Text = "Recipe Viewer", AutoSize = true };
        recipe.Click += (_, _) => _myParent.FloatRecipe(true);
        commands.Controls.AddRange([exit, recipe]);
        layout.Controls.Add(commands);
    }
}
