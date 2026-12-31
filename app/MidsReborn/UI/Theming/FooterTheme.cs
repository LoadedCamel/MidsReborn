using System.Text.Json.Serialization;

namespace Mids_Reborn.UI.Theming;

public sealed class FooterTheme
{
    [JsonConverter(typeof(ColorJsonConverter))] public Color Background { get; set; } = Color.FromArgb(6, 17, 35);
    [JsonConverter(typeof(ColorJsonConverter))] public Color SummaryText { get; set; } = Color.WhiteSmoke;
    [JsonConverter(typeof(ColorJsonConverter))] public Color BuildFileText { get; set; } = Color.FromArgb(170, 190, 210);
    [JsonConverter(typeof(ColorJsonConverter))] public Color TotalSlotsText { get; set; } = Color.WhiteSmoke;
    [JsonConverter(typeof(ColorJsonConverter))] public Color SlotsLeftText { get; set; } = Color.FromArgb(115, 255, 110);
    [JsonConverter(typeof(ColorJsonConverter))] public Color SlotsOverLimitText { get; set; } = Color.FromArgb(255, 120, 120);
}
