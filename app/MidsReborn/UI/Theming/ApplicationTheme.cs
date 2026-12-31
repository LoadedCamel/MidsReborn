namespace Mids_Reborn.UI.Theming;

public class ApplicationTheme
{
    public required string Name { get; set; }
    public required ButtonTheme Button { get; set; }
    public required DropDownListTheme DropDownList { get; set; }
    public required HeaderTheme Header { get; set; }
    public required ListViewTheme ListView { get; set; }
    public FooterTheme? Footer { get; set; }
    public required MenuStripTheme MenuStrip { get; set; }
    public SegmentedToggleTheme? SegmentedToggle { get; set; }
    public required PowerSlotTheme PowerSlot { get; set; }
    public required ScrollPanelTheme ScrollPanel { get; set; }
    public required DataViewTheme DataView { get; set; }
    public SettingsTheme? Settings { get; set; }
}
