using Mids_Reborn.Core;
using System.Drawing;

namespace Mids_Reborn.UI.Renderer;

internal enum RendererFallbackReason
{
    None,
    InsufficientViewportWidth
}

internal readonly record struct RendererLayoutRequest(
    int RequestedColumns,
    Enums.eColumnStacking RequestedStackingMode,
    int AvailableViewportWidth,
    int Dpi,
    float MasterScale);

internal readonly record struct RendererLayoutFitCandidate(
    int Columns,
    Enums.eColumnStacking StackingMode,
    int RequiredMinimumWidth);

internal readonly record struct RendererLayoutResolution(
    int RequestedColumns,
    Enums.eColumnStacking RequestedStackingMode,
    int EffectiveColumns,
    Enums.eColumnStacking EffectiveStackingMode,
    int AvailableViewportWidth,
    int RequiredMinimumWidth,
    int Dpi,
    float MasterScale,
    RendererFallbackReason FallbackReason)
{
    internal bool IsFallback => FallbackReason != RendererFallbackReason.None;
}

internal readonly record struct BuildRendererLayoutKey(
    int ViewportWidth,
    int Columns,
    Enums.eColumnStacking StackingMode,
    int Dpi,
    float MasterScale);

internal readonly record struct BuildRendererLayoutDiagnostics(
    int LayoutGeneration,
    int GeometryViewportWidth,
    Size BackingBufferSize,
    int RequestedColumns,
    Enums.eColumnStacking RequestedStackingMode,
    int EffectiveColumns,
    Enums.eColumnStacking EffectiveStackingMode,
    RendererFallbackReason FallbackReason);

internal static class RendererLayoutNotice
{
    internal static string CreateText(int requestedColumns, int effectiveColumns)
        => $"{requestedColumns}-column view does not fit at this window size/DPI; showing {effectiveColumns} columns.";
}

internal static class RendererLayoutResolver
{
    internal static RendererLayoutResolution Resolve(
        RendererLayoutRequest request,
        IReadOnlyList<RendererLayoutFitCandidate> candidates,
        int previousEffectiveColumns,
        int restorationMargin)
    {
        if (candidates.Count == 0)
        {
            throw new ArgumentException("At least one renderer layout candidate is required.", nameof(candidates));
        }

        int availableWidth = Math.Max(1, request.AvailableViewportWidth);
        int safeRestorationMargin = Math.Max(0, restorationMargin);
        RendererLayoutFitCandidate selected = candidates[^1];

        foreach (var candidate in candidates)
        {
            bool restoresMoreColumns = previousEffectiveColumns > 0 &&
                                       candidate.Columns > previousEffectiveColumns;
            int fitThreshold = candidate.RequiredMinimumWidth +
                               (restoresMoreColumns ? safeRestorationMargin : 0);
            if (availableWidth >= fitThreshold)
            {
                selected = candidate;
                break;
            }
        }

        bool isFallback = selected.Columns != request.RequestedColumns ||
                          selected.StackingMode != request.RequestedStackingMode;
        return new RendererLayoutResolution(
            request.RequestedColumns,
            request.RequestedStackingMode,
            selected.Columns,
            selected.StackingMode,
            availableWidth,
            selected.RequiredMinimumWidth,
            request.Dpi,
            request.MasterScale,
            isFallback
                ? RendererFallbackReason.InsufficientViewportWidth
                : RendererFallbackReason.None);
    }
}
