namespace Mids_Reborn.UI.Controls.Test.EnhSelector;

using Mids_Reborn.UI.Theming;

internal readonly record struct EnhSelectorVisualPalette
{
    public Color BackgroundTop { get; init; }
    public Color BackgroundBottom { get; init; }

    public Color OuterBorder { get; init; }
    public Color InnerHighlight { get; init; }

    public Color TitleTop { get; init; }
    public Color TitleBottom { get; init; }

    public Color PanelTop { get; init; }
    public Color PanelBottom { get; init; }
    public Color PanelBorder { get; init; }

    public Color TabTop { get; init; }
    public Color TabBottom { get; init; }
    public Color TabHoverTop { get; init; }
    public Color TabHoverBottom { get; init; }
    public Color TabSelectedTop { get; init; }
    public Color TabSelectedBottom { get; init; }
    public Color TabBorder { get; init; }

    public Color CardTop { get; init; }
    public Color CardBottom { get; init; }
    public Color CardHoverTop { get; init; }
    public Color CardHoverBottom { get; init; }
    public Color CardSelectedTop { get; init; }
    public Color CardSelectedBottom { get; init; }
    public Color CardBorder { get; init; }
    public Color CardInnerBorder { get; init; }
    public Color CardDisabledOverlay { get; init; }

    public Color ButtonTop { get; init; }
    public Color ButtonBottom { get; init; }
    public Color ButtonHoverTop { get; init; }
    public Color ButtonHoverBottom { get; init; }
    public Color ButtonPressedBottom { get; init; }
    public Color ButtonBorder { get; init; }
    public Color ButtonDisabledTop { get; init; }
    public Color ButtonDisabledBottom { get; init; }
    public Color ButtonDisabledBorder { get; init; }

    public Color SelectionGlow { get; init; }
    public Color SelectionBorder { get; init; }

    public Color Text { get; init; }
    public Color MutedText { get; init; }
    public Color HeaderText { get; init; }
    public Color SectionText { get; init; }
    public Color AccentText { get; init; }
    public Color Divider { get; init; }
    public Color WarningText { get; init; }
    public Color SuccessText { get; init; }
    public Color ValueHighlightText { get; init; }

    public static EnhSelectorVisualPalette Default => new()
    {
        BackgroundTop = Color.FromArgb(8, 26, 43),
        BackgroundBottom = Color.FromArgb(2, 7, 13),

        OuterBorder = Color.FromArgb(116, 63, 124, 176),
        InnerHighlight = Color.FromArgb(24, 130, 190, 230),

        TitleTop = Color.FromArgb(22, 70, 105),
        TitleBottom = Color.FromArgb(6, 22, 38),

        PanelTop = Color.FromArgb(4, 24, 39),
        PanelBottom = Color.FromArgb(3, 12, 22),
        PanelBorder = Color.FromArgb(104, 62, 118, 168),

        TabTop = Color.FromArgb(18, 22, 30),
        TabBottom = Color.FromArgb(8, 13, 21),
        TabHoverTop = Color.FromArgb(22, 62, 94),
        TabHoverBottom = Color.FromArgb(9, 28, 48),
        TabSelectedTop = Color.FromArgb(26, 102, 184),
        TabSelectedBottom = Color.FromArgb(12, 64, 120),
        TabBorder = Color.FromArgb(116, 84, 142, 194),

        CardTop = Color.FromArgb(11, 35, 56),
        CardBottom = Color.FromArgb(4, 15, 28),
        CardHoverTop = Color.FromArgb(19, 56, 86),
        CardHoverBottom = Color.FromArgb(8, 26, 43),
        CardSelectedTop = Color.FromArgb(28, 88, 144),
        CardSelectedBottom = Color.FromArgb(12, 50, 90),
        CardBorder = Color.FromArgb(98, 72, 128, 178),
        CardInnerBorder = Color.FromArgb(18, 115, 166, 208),
        CardDisabledOverlay = Color.FromArgb(84, 0, 0, 0),

        ButtonTop = Color.FromArgb(19, 53, 83),
        ButtonBottom = Color.FromArgb(8, 24, 41),
        ButtonHoverTop = Color.FromArgb(28, 72, 108),
        ButtonHoverBottom = Color.FromArgb(12, 32, 54),
        ButtonPressedBottom = Color.FromArgb(3, 13, 26),
        ButtonBorder = Color.FromArgb(122, 82, 146, 200),
        ButtonDisabledTop = Color.FromArgb(15, 28, 39),
        ButtonDisabledBottom = Color.FromArgb(7, 12, 19),
        ButtonDisabledBorder = Color.FromArgb(76, 58, 82, 96),

        SelectionGlow = Color.FromArgb(255, 213, 75),
        SelectionBorder = Color.FromArgb(255, 213, 75),

        Text = Color.FromArgb(236, 246, 255),
        MutedText = Color.FromArgb(145, 166, 182),
        HeaderText = Color.FromArgb(234, 248, 255),
        SectionText = Color.FromArgb(124, 210, 255),
        AccentText = Color.FromArgb(39, 218, 255),
        Divider = Color.FromArgb(112, 76, 148, 200),
        WarningText = Color.FromArgb(255, 194, 102),
        SuccessText = Color.FromArgb(118, 255, 164),
        ValueHighlightText = Color.FromArgb(255, 224, 92)
    };

    public static EnhSelectorVisualPalette FromTheme(ApplicationTheme? theme)
    {
        if (theme?.Settings is not { } settings) return Default;
        var data = theme.DataView;
        var button = theme.Button;
        static Color Shade(Color first, Color second, float weight) => Color.FromArgb(
            (int)(first.R * (1 - weight) + second.R * weight),
            (int)(first.G * (1 - weight) + second.G * weight),
            (int)(first.B * (1 - weight) + second.B * weight));
        var accent = settings.AccentStrong;
        var active = data.TabActiveTop;
        var low = Math.Min(active.R, Math.Min(active.G, active.B)) * .7f;
        var high = Math.Max(active.R, Math.Max(active.G, active.B));
        var factor = high / Math.Max(1f, high - low);
        var selection = Color.FromArgb((int)((active.R - low) * factor),
            (int)((active.G - low) * factor), (int)((active.B - low) * factor));
        return new EnhSelectorVisualPalette
        {
            BackgroundTop = Shade(accent, data.Background, .87f),
            BackgroundBottom = Shade(accent, data.Background, .95f),
            OuterBorder = Shade(accent, data.Background, .4f),
            InnerHighlight = Color.FromArgb(55, accent),
            TitleTop = settings.CardRaised,
            TitleBottom = settings.Navigation,
            PanelTop = Shade(accent, data.Background, .87f),
            PanelBottom = Shade(accent, data.Background, .96f),
            PanelBorder = Shade(accent, data.Background, .45f),
            TabTop = data.TabInactiveTop,
            TabBottom = data.TabInactiveBottom,
            TabHoverTop = button.HoverGradientTop,
            TabHoverBottom = button.HoverGradientBottom,
            TabSelectedTop = selection,
            TabSelectedBottom = Shade(selection, Color.Black, .48f),
            TabBorder = data.TabBorder,
            CardTop = settings.Card,
            CardBottom = settings.Page,
            CardHoverTop = settings.CardRaised,
            CardHoverBottom = settings.Card,
            CardSelectedTop = selection,
            CardSelectedBottom = Shade(selection, Color.Black, .58f),
            CardBorder = settings.Border,
            CardInnerBorder = Color.FromArgb(70, settings.Focus),
            CardDisabledOverlay = Color.FromArgb(84, settings.Page),
            ButtonTop = selection,
            ButtonBottom = Shade(selection, Color.Black, .6f),
            ButtonHoverTop = button.HoverGradientTop,
            ButtonHoverBottom = button.HoverGradientBottom,
            ButtonPressedBottom = button.PressedGradientBottom,
            ButtonBorder = Shade(accent, Color.White, .20f),
            ButtonDisabledTop = settings.Card,
            ButtonDisabledBottom = settings.Page,
            ButtonDisabledBorder = settings.Border,
            SelectionGlow = button.ToggledBorderColor,
            SelectionBorder = button.ToggledBorderColor,
            Text = Color.WhiteSmoke,
            MutedText = settings.MutedText,
            HeaderText = Color.WhiteSmoke,
            SectionText = Color.FromArgb(0, 232, 255),
            AccentText = settings.AccentStrong,
            Divider = settings.Border,
            WarningText = settings.Warning,
            SuccessText = settings.Success,
            ValueHighlightText = button.ToggledBorderColor
        };
    }
}
