using System.Text.RegularExpressions;
using Mids_Reborn.Core;
using static Mids_Reborn.Core.Enums;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

public sealed partial class EnhSetInfo : UserControl
{
    private readonly Label title;
    private readonly Label subtitle;
    private readonly DataGridView enhancements;
    private readonly DataGridView bonuses;
    private readonly PictureBox setIcon;
    private readonly List<Bitmap> pieceImages = [];
    private int setIndex = -1;

    public EnhSetInfo()
    {
        InitializeComponent();
        Font = new Font("Segoe UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(4), RowCount = 2, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        title = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 13, FontStyle.Bold), Text = "Select an enhancement set", AutoEllipsis = true };
        subtitle = new Label { Dock = DockStyle.Fill };
        var identity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        identity.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        identity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        setIcon = new PictureBox { Name = "catalogSetIcon", Dock = DockStyle.Fill, Margin = new Padding(5) };
        setIcon.Paint += (_, e) =>
        {
            if (setIndex < 0) return;
            var size = Math.Min(setIcon.ClientSize.Width, setIcon.ClientSize.Height);
            Mids_Reborn.Core.AssetManager.DrawEnhancementSet(e.Graphics, new Rectangle(0, 0, size, size), setIndex);
        };
        identity.Controls.Add(setIcon, 0, 0);
        identity.SetRowSpan(setIcon, 2);
        identity.Controls.Add(title, 1, 0);
        identity.Controls.Add(subtitle, 1, 1);
        var identityBand = new MidsCardPanel { Name = "inspectorSetIdentity", Dock = DockStyle.Fill, CornerRadius = 2, Padding = new Padding(5, 1, 5, 1), Margin = Padding.Empty };
        identityBand.Controls.Add(identity);
        layout.Controls.Add(identityBand, 0, 0);
        enhancements = new DataGridView { Name = "enhancementVariants", Dock = DockStyle.Top };
        bonuses = new DataGridView { Name = "setBonusDetails", Dock = DockStyle.Top };
        foreach (var grid in new[] { enhancements, bonuses })
        {
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            grid.ColumnHeadersHeight = 30;
            grid.BorderStyle = BorderStyle.None;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.ScrollBars = ScrollBars.None;
            var lastWidth = -1;
            grid.Resize += (_, _) =>
            {
                if (grid.Width == lastWidth) return;
                lastWidth = grid.Width;
                ResizeGridToRows(grid);
            };
        }
        enhancements.Columns.Add(new DataGridViewImageColumn { Name = "icon", HeaderText = "", Width = 34, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ImageLayout = DataGridViewImageCellLayout.Zoom });
        enhancements.Columns.Add("enhancement", "Enhancement");
        enhancements.Columns[0].DefaultCellStyle.Padding = new Padding(2);
        enhancements.Columns[1].FillWeight = 100;
        bonuses.Columns.Add("pieces", "Pieces");
        bonuses.Columns.Add("bonus", "Bonus");
        bonuses.Columns[0].FillWeight = 18;
        bonuses.Columns[1].FillWeight = 82;
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var enhancementScroll = new MidsVScrollPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        enhancementScroll.ContentPanel.Controls.Add(enhancements);
        var bonusScroll = new MidsVScrollPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        bonusScroll.ContentPanel.Controls.Add(bonuses);
        details.Controls.Add(ThemeManager.ToolSection(enhancementScroll, "Enhancements"), 0, 0);
        details.Controls.Add(ThemeManager.ToolSection(bonusScroll, "Set bonuses"), 1, 0);
        layout.Controls.Add(details, 0, 1);
        Controls.Add(layout);
        Disposed += (_, _) => DisposePieceImages();
        ApplyTheme((ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView);
    }

    public void ApplyTheme(DataViewTheme theme)
    {
        ThemeManager.ApplyToolColors(this, theme);
        foreach (var grid in new[] { enhancements, bonuses })
            foreach (DataGridViewColumn column in grid.Columns)
            {
                column.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                column.DefaultCellStyle.Padding = new Padding(4);
            }
    }

    public void SetInfo(SetData data)
    {
        setIndex = data.SetIndex;
        setIcon.Invalidate();
        title.Text = data.Set;
        subtitle.Text = $"{data.SetType} · Levels {data.LevelRange} · {data.SetRarity}\n{data.SetVariantText} · {data.EnhCount} pieces";
        enhancements.Rows.Clear();
        bonuses.Rows.Clear();
        DisposePieceImages();
        for (var i = 0; i < data.Enhancements.Count; i++)
        {
            Bitmap? icon = null;
            if (i < data.EnhancementIds.Count && data.EnhancementIds[i] is var enhancementId &&
                enhancementId >= 0 && enhancementId < DatabaseAPI.Database.Enhancements.Length)
            {
                var enhancement = DatabaseAPI.Database.Enhancements[enhancementId];
                icon = new Bitmap(28, 28);
                using var graphics = Graphics.FromImage(icon);
                graphics.Clear(Color.Transparent);
                AssetManager.DrawEnhancementAt(graphics, new Rectangle(0, 0, 28, 28), enhancement.ImageIdx, enhancementId, enhancement.TypeID, eEnhGrade.None);
                pieceImages.Add(icon);
            }

            var rowIndex = enhancements.Rows.Add(icon, data.Enhancements[i]);
            if (i < data.EnhancementVariants.Count)
                enhancements.Rows[rowIndex].Cells[1].ToolTipText = data.EnhancementVariants[i];
        }
        foreach (var bonus in data.Bonuses)
        {
            var prefix = Regex.Match(bonus, @"^\((\d+|Enh)\)\s*");
            var row = bonuses.Rows[bonuses.Rows.Add(prefix.Success ? prefix.Groups[1].Value : "—", prefix.Success ? bonus[prefix.Length..] : bonus)];
            if (data.SelectedBonuses.Any(value => !string.IsNullOrWhiteSpace(value) && bonus.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
                !string.IsNullOrWhiteSpace(data.Selected) && bonus.Contains(data.Selected, StringComparison.OrdinalIgnoreCase))
            {
                var theme = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
                row.DefaultCellStyle.ForeColor = theme.Accent;
                row.DefaultCellStyle.BackColor = theme.TabActiveBottom;
            }
        }
        enhancements.ClearSelection();
        bonuses.ClearSelection();
        ResizeGridToRows(enhancements);
        ResizeGridToRows(bonuses);
    }

    public void Clear()
    {
        enhancements.Rows.Clear();
        bonuses.Rows.Clear();
        DisposePieceImages();
        setIndex = -1;
        setIcon.Invalidate();
        title.Text = "Select an enhancement set";
        subtitle.Text = "Catalog reference — no enhancements are slotted here.";
        ResizeGridToRows(enhancements);
        ResizeGridToRows(bonuses);
    }

    private static void ResizeGridToRows(DataGridView grid)
    {
        if (grid.Width > 0 && grid.Columns.Count > 0) grid.AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells);
        var requiredHeight = grid.ColumnHeadersHeight + grid.Rows.Cast<DataGridViewRow>().Sum(row => row.Height) + 2;
        if (grid.Height != requiredHeight) grid.Height = requiredHeight;
    }

    private void DisposePieceImages()
    {
        foreach (var image in pieceImages) image.Dispose();
        pieceImages.Clear();
    }

    public class SetData
    {
        public int SetIndex { get; init; } = -1;
        public string Set { get; init; } = string.Empty;
        public string SetRarity { get; init; } = string.Empty;
        public string SetType { get; init; } = string.Empty;
        public string LevelRange { get; init; } = string.Empty;
        public string EnhCount { get; set; } = string.Empty;
        public string SetVariantText { get; init; } = string.Empty;
        public List<string> Enhancements { get; set; } = new();
        public List<int> EnhancementIds { get; set; } = new();
        public List<string> EnhancementVariants { get; set; } = new();
        public List<string> Bonuses { get; set; } = new();
        public string Selected { get; set; } = string.Empty;
        public List<string> SelectedBonuses { get; set; } = new();
    }
}
