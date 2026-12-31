namespace Mids_Reborn.UI.Controls;

internal readonly record struct PopupLineLayoutDiagnostics(
    string Text,
    string ColumnText,
    Rectangle TextBounds,
    Rectangle ColumnBounds,
    int VisualLineCount);

internal sealed record PopupLayoutDiagnostics(
    int FinalWidth,
    IReadOnlyList<PopupLineLayoutDiagnostics> Lines)
{
    internal static readonly PopupLayoutDiagnostics Empty =
        new(0, Array.Empty<PopupLineLayoutDiagnostics>());
}
