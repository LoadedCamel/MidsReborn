using Mids_Reborn.Core.Theming;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls
{
    public partial class MidsMenuStrip : MenuStrip
    {
        private MenuStripTheme CurrentTheme => DesignMode
            ? ThemeManager.DesignTime.MenuStrip
            : (ThemeManager.CurrentTheme?.MenuStrip ?? ThemeManager.DesignTime.MenuStrip);

        public MidsMenuStrip()
        {
            InitializeComponent();
            ApplyTheme();

            if (!DesignMode)
            {
                ThemeManager.ThemeChanged += OnThemeChanged;
                Disposed += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
            }
        }

        private void ApplyTheme()
        {
            // Create a new renderer with the current theme's colors
            Renderer = new MidsMenuStripRenderer(CurrentTheme);
        }

        private void OnThemeChanged()
        {
            ApplyTheme();
            Invalidate();
        }

        protected override void OnItemAdded(ToolStripItemEventArgs e)
        {
            base.OnItemAdded(e);

            e.Item.MouseEnter += OnMenuItemMouseEnter;

            // Check if the item is a dropdown item and attach handlers to its children
            if (e.Item is not ToolStripMenuItem { HasDropDownItems: true } menuItem) return;
            foreach (ToolStripItem subItem in menuItem.DropDownItems)
            {
                subItem.MouseEnter += OnMenuItemMouseEnter;
            }
        }

        private void OnMenuItemMouseEnter(object? sender, EventArgs e)
        {
            Invalidate();
        }
    }

    internal class MidsMenuColorTable : ProfessionalColorTable
    {
        private readonly MenuStripTheme _theme;

        public MidsMenuColorTable(MenuStripTheme theme)
        {
            _theme = theme;
        }

        public override Color MenuItemSelected => _theme.ItemSelectedColor;
        public override Color MenuItemSelectedGradientBegin => _theme.ItemSelectedColor;
        public override Color MenuItemSelectedGradientEnd => _theme.ItemSelectedColor;
        public override Color MenuItemBorder => _theme.ItemSelectedColor;
        public override Color MenuItemPressedGradientBegin => _theme.ItemSelectedColor;
        public override Color MenuItemPressedGradientEnd => _theme.ItemSelectedColor;
        public override Color ButtonSelectedGradientBegin => _theme.ItemSelectedColor;
        public override Color ButtonSelectedGradientEnd => _theme.ItemSelectedColor;
        public override Color ButtonSelectedBorder => _theme.ItemSelectedColor;
        public override Color ButtonPressedGradientBegin => _theme.ItemSelectedColor;
        public override Color ButtonPressedGradientEnd => _theme.ItemSelectedColor;
        public override Color CheckSelectedBackground => _theme.ItemSelectedColor;
        public override Color CheckPressedBackground => _theme.ItemSelectedColor;
        public override Color SeparatorDark => _theme.AccentColor;
        public override Color GripDark => _theme.AccentColor;
        public override Color SeparatorLight => _theme.AccentLightColor;
        public override Color GripLight => _theme.AccentLightColor;

        public override Color MenuStripGradientBegin => _theme.Background;
        public override Color MenuStripGradientEnd => _theme.Background;
        public override Color ToolStripDropDownBackground => _theme.DropDownBackground;
        public override Color CheckBackground => _theme.DropDownBackground;
        public override Color OverflowButtonGradientBegin => _theme.Background;
        public override Color OverflowButtonGradientEnd => _theme.Background;
        public override Color ImageMarginGradientBegin => _theme.DropDownBackground;
        public override Color ImageMarginGradientMiddle => _theme.DropDownBackground;
        public override Color ImageMarginGradientEnd => _theme.DropDownBackground;
        public override Color StatusStripGradientBegin => _theme.Background;
        public override Color StatusStripGradientEnd => _theme.Background;
    }

    public class MidsMenuStripRenderer : ToolStripProfessionalRenderer
    {
        public MidsMenuStripRenderer(MenuStripTheme theme) : base(new MidsMenuColorTable(theme)) { }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).MenuStrip;
            using var brush = new SolidBrush(e.ToolStrip is ToolStripDropDown ? palette.DropDownBackground : palette.Background);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings;
            e.TextColor = e.Item.Enabled ? palette.Text : palette.DisabledText;
            // Preserve WinForms' mnemonic, clipping and right-aligned shortcut layout.
            base.OnRenderItemText(e);
        }

        // Override sub-menu arrow color
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item is ToolStripMenuItem)
            {
                var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings;
                e.ArrowColor = e.Item.Enabled ? palette.Text : palette.DisabledText;
            }

            base.OnRenderArrow(e);
        }
    }
}
