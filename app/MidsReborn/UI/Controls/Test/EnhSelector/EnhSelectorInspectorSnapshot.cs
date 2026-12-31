namespace Mids_Reborn.UI.Controls.Test.EnhSelector;

internal enum EnhSelectorChipStyle
{
    Default,
    RarityCommon,
    RarityUncommon,
    RarityRare,
    RarityUltraRare
}

internal sealed class EnhSelectorChip
{
    public string Text { get; init; } = string.Empty;
    public EnhSelectorChipStyle Style { get; init; }
    public bool Emphasized { get; init; }
}

internal sealed class EnhSelectorInspectorSnapshot
{
    public Color? TitleColor { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string AccentLine { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public IReadOnlyList<EnhSelectorChip> Tags { get; init; } = [];
    public IReadOnlyList<EnhSelectorInspectorSection> Sections { get; init; } = [];
}

internal sealed class EnhSelectorInspectorSection
{
    public int VariantSetId { get; init; } = -1;
    public IReadOnlyList<(string Label, string Value)> Values { get; init; } = [];
    public string Context { get; init; } = string.Empty;
    public Mids_Reborn.Core.Base.Display.PopUp.Section? PopupSection { get; init; }
    public string Heading { get; init; } = string.Empty;
    public IReadOnlyList<string> Lines { get; init; } = [];
    public IReadOnlySet<int> SuccessLineIndexes { get; init; } = new HashSet<int>();
    public bool IsWarning { get; init; }
}
