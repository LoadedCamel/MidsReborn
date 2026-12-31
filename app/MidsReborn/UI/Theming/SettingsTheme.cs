using System.Text.Json.Serialization;

namespace Mids_Reborn.UI.Theming;

public sealed class SettingsTheme
{
    [JsonConverter(typeof(ColorJsonConverter))] public Color Page { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Card { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color CardRaised { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Input { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Navigation { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color NavigationSelectedTop { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color NavigationSelectedBottom { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Border { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Focus { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Accent { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color AccentStrong { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Text { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color MutedText { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color DisabledText { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Success { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Warning { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color Error { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color TrustOfficial { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color TrustCustom { get; set; }
    [JsonConverter(typeof(ColorJsonConverter))] public Color TrustDevelopment { get; set; }
}
