using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.UpdateSystem.Models;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms.UpdateSystem;

public sealed class UpdateDialog : Form
{
    private static readonly Color Page = Color.FromArgb(9, 21, 34);
    private static readonly Color Header = Color.FromArgb(15, 40, 66);
    private static readonly Color Footer = Color.FromArgb(7, 24, 39);
    private static readonly Color Row = Color.FromArgb(16, 42, 64);
    private static readonly Color SelectedRow = Color.FromArgb(18, 54, 81);
    private static readonly Color Border = Color.FromArgb(35, 98, 131);
    private static readonly Color Accent = Color.FromArgb(40, 188, 235);
    private static readonly Color TextColor = Color.FromArgb(236, 249, 255);
    private static readonly Color Muted = Color.FromArgb(159, 195, 213);
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 2;

    private readonly UpdateCheckResult _result;
    private readonly Label _selectedCount;
    private readonly Button _install;

    public UpdateDialog(UpdateCheckResult result)
    {
        _result = result;
        Text = "Mids Updates";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Page;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(640, Math.Min(600, 286 + result.Components.Count * 78));
        MinimumSize = new Size(500, 360);
        DoubleBuffered = true;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, Padding = new Padding(1) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        layout.Controls.Add(BuildHeader(), 0, 0);
        layout.Controls.Add(BuildBody(), 0, 1);

        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Footer, Padding = new Padding(24, 15, 24, 15) };
        footer.Paint += (_, e) => { using var pen = new Pen(Border); e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0); };
        var footerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        footerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
        footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 154));
        _selectedCount = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Muted, AutoEllipsis = true };
        var notNow = MakeButton("Not now", false);
        notNow.DialogResult = DialogResult.Abort;
        _install = MakeButton("Install selected", true);
        _install.Click += (_, _) => { DialogResult = DialogResult.Continue; Close(); };
        footerLayout.Controls.Add(_selectedCount, 0, 0);
        footerLayout.Controls.Add(notNow, 1, 0);
        footerLayout.Controls.Add(_install, 2, 0);
        footer.Controls.Add(footerLayout);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);

        AcceptButton = _install;
        CancelButton = notNow;
        UpdateSelectedCount();
    }

    public IReadOnlyCollection<UpdateComponent> SelectedComponents =>
        _result.Components.Where(component => component.Selected).ToArray();

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width < 2 || Height < 2) return;
        using var path = RoundedPath(new Rectangle(0, 0, Width, Height), 14);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 14);
        using var pen = new Pen(Color.FromArgb(22, 140, 185));
        e.Graphics.DrawPath(pen, path);
    }

    private Control BuildHeader()
    {
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Header, Margin = Padding.Empty, Padding = new Padding(18, 12, 12, 12) };
        header.Paint += (_, e) => { using var pen = new Pen(Border); e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1); };
        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 1));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        var logo = new MidsLogoPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 9, 14, 9) };
        var divider = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(48, 118, 154), Margin = new Padding(0, 9, 0, 9) };
        var title = new Label { Text = "U P D A T E S", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(142, 218, 255), Font = new Font("Segoe UI", 10, FontStyle.Bold), Padding = new Padding(18, 0, 0, 0) };
        var close = new Button { Text = "×", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Header,
            ForeColor = Muted, Font = new Font("Segoe UI", 18), Margin = Padding.Empty, AccessibleName = "Close updates" };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => { DialogResult = DialogResult.Abort; Close(); };
        columns.Controls.Add(logo, 0, 0);
        columns.Controls.Add(divider, 1, 0);
        columns.Controls.Add(title, 2, 0);
        columns.Controls.Add(close, 3, 0);
        header.Controls.Add(columns);
        header.MouseDown += DragHeader;
        logo.MouseDown += DragHeader;
        title.MouseDown += DragHeader;
        return header;
    }

    private Control BuildBody()
    {
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = Padding.Empty, Padding = new Padding(25, 22, 25, 18), BackColor = Page };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.Controls.Add(new Label { Text = "Updates available", Dock = DockStyle.Fill, ForeColor = TextColor,
            Font = new Font("Segoe UI", 18, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        body.Controls.Add(new Label { Text = "Choose what to install. Mids will download and verify your selections before it closes to finish the update.",
            Dock = DockStyle.Fill, ForeColor = Color.FromArgb(177, 205, 221), Font = new Font("Segoe UI", 10),
            TextAlign = ContentAlignment.TopLeft, Padding = new Padding(0, 5, 0, 0) }, 0, 1);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty, BackColor = Page };
        var options = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = _result.Components.Count, Margin = Padding.Empty, Padding = Padding.Empty };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var index = 0; index < _result.Components.Count; index++)
        {
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
            options.Controls.Add(BuildOption(_result.Components[index]), 0, index);
        }
        scroll.Controls.Add(options);
        body.Controls.Add(scroll, 0, 2);
        return body;
    }

    private Control BuildOption(UpdateComponent component)
    {
        var row = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), Padding = new Padding(15, 8, 12, 8),
            BackColor = component.Selected ? SelectedRow : Row, Cursor = Cursors.Hand };
        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty,
            BackColor = row.BackColor };
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var check = new CheckBox { Checked = component.Selected, Dock = DockStyle.Fill, Margin = Padding.Empty,
            FlatStyle = FlatStyle.Flat, ForeColor = Accent, BackColor = row.BackColor,
            AccessibleName = $"Install {component.DisplayName}" };
        var name = component.IsApplication ? "Mids Reborn" : component.Manifest.Provider == ProviderId.Thunderspy
            ? "ThunderSpy" : component.Manifest.Provider.ToString();
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = row.BackColor };
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        details.Controls.Add(new Label { Text = name, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = TextColor, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 0, 0);
        details.Controls.Add(new Label { Text = component.IsApplication ? "Application update" : "Game database and images",
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.5f), ForeColor = Muted,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 0, 1);
        var versions = new Label { Text = $"{component.CurrentVersion ?? "Not installed"}  →  {component.Manifest.Version}",
            AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(120, 222, 255),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(8, 0, 2, 0) };
        columns.Controls.Add(check, 0, 0);
        columns.Controls.Add(details, 1, 0);
        columns.Controls.Add(versions, 2, 0);
        row.Controls.Add(columns);
        row.Paint += (_, e) =>
        {
            using var pen = new Pen(check.Checked ? Accent : Border);
            e.Graphics.DrawRectangle(pen, 0, 0, row.Width - 1, row.Height - 1);
            if (check.Checked)
            {
                using var brush = new SolidBrush(Accent);
                e.Graphics.FillRectangle(brush, 0, 0, 3, row.Height);
            }
        };
        check.CheckedChanged += (_, _) =>
        {
            component.Selected = check.Checked;
            row.BackColor = check.Checked ? SelectedRow : Row;
            columns.BackColor = row.BackColor;
            details.BackColor = row.BackColor;
            check.BackColor = row.BackColor;
            row.Invalidate();
            UpdateSelectedCount();
        };
        row.Click += (_, _) => check.Checked = !check.Checked;
        details.Click += (_, _) => check.Checked = !check.Checked;
        foreach (Control child in details.Controls) child.Click += (_, _) => check.Checked = !check.Checked;
        versions.Click += (_, _) => check.Checked = !check.Checked;
        return row;
    }

    private void UpdateSelectedCount()
    {
        var count = _result.Components.Count(component => component.Selected);
        _selectedCount.Text = $"{count} update{(count == 1 ? "" : "s")} selected";
        _install.Enabled = count > 0;
    }

    private static Button MakeButton(string text, bool primary)
    {
        var button = new Button { Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = TextColor,
            BackColor = primary ? Color.FromArgb(12, 128, 186) : Color.FromArgb(20, 45, 67),
            Margin = new Padding(5, 1, 0, 1) };
        button.FlatAppearance.BorderColor = primary ? Color.FromArgb(67, 198, 239) : Color.FromArgb(73, 115, 142);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(25, 174, 224) : Color.FromArgb(29, 65, 90);
        return button;
    }

    private static GraphicsPath RoundedPath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void DragHeader(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WmNcLButtonDown, HtCaption, 0);
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, int wParam, int lParam);
}
