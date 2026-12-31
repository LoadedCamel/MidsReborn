namespace Mids_Reborn.UI.Forms;

internal sealed class PlannerToggleDiagnostics
{
    public int StateResolutionPasses { get; private set; }
    public int TotalsPasses { get; private set; }
    public int RepaintPasses { get; private set; }

    internal void RecordStateResolutions(int count) => StateResolutionPasses += Math.Max(0, count);
    internal void RecordTotalsPass() => TotalsPasses++;
    internal void RecordRepaint() => RepaintPasses++;
    internal void Reset() => (StateResolutionPasses, TotalsPasses, RepaintPasses) = (0, 0, 0);
}
