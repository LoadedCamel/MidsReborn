using System.Text.Json.Serialization;

namespace Mids_Reborn.UI.Theming;

public class PowerSlotTheme : ControlThemeBase
{
    [JsonConverter(typeof(ColorJsonConverter))]
    public Color OpenBorder { get; set; }

    [JsonConverter(typeof(ColorJsonConverter))]
    public Color EmptyFill { get; set; }

    [JsonConverter(typeof(ColorJsonConverter))]
    public Color DisabledFill { get; set; }

    // Enhancement sockets are distinct from the empty power-icon circle.
    [JsonConverter(typeof(ColorJsonConverter))]
    public Color EmptySocketRim { get; set; }

    [JsonConverter(typeof(ColorJsonConverter))]
    public Color EmptySocketFillTop { get; set; }

    [JsonConverter(typeof(ColorJsonConverter))]
    public Color EmptySocketFillBottom { get; set; }

    [JsonConverter(typeof(ColorJsonConverter))]
    public Color EmptySocketHighlight { get; set; }
}
