namespace Mids_Reborn.Core;

[Flags]
internal enum BuildMutationKind
{
    None = 0,
    StatToggle = 1,
    ProcToggle = 2,
    Enhancement = 4,
    Power = 8,
    Slot = 16,
    BuildLoad = 32,
    DerivedRefresh = 64
}

internal readonly record struct BuildRevision(long Value);

internal readonly record struct BuildMutationBatch(
    BuildRevision Revision,
    BuildMutationKind Kind,
    bool RequiresValidation,
    bool RefreshHover);

/// <summary>
/// Coalesces rapid UI mutations into one exact validation/calculation pass.
/// This class is UI-framework agnostic so its latest-revision behavior is testable.
/// </summary>
internal sealed class BuildMutationCoordinator
{
    private long _revision;
    private BuildMutationKind _pendingKind;
    private bool _requiresValidation;
    private bool _refreshHover;

    public BuildRevision Revision => new(_revision);
    public bool HasPending => _pendingKind != BuildMutationKind.None;

    public BuildRevision Record(BuildMutationKind kind, bool requiresValidation, bool refreshHover)
    {
        _revision++;
        _pendingKind |= kind;
        _requiresValidation |= requiresValidation;
        _refreshHover |= refreshHover;
        return new BuildRevision(_revision);
    }

    public BuildMutationBatch Drain()
    {
        var batch = new BuildMutationBatch(new BuildRevision(_revision), _pendingKind, _requiresValidation, _refreshHover);
        _pendingKind = BuildMutationKind.None;
        _requiresValidation = false;
        _refreshHover = false;
        return batch;
    }

    public void Clear()
    {
        _pendingKind = BuildMutationKind.None;
        _requiresValidation = false;
        _refreshHover = false;
    }

    public bool IsCurrent(BuildRevision revision)
    {
        return revision.Value == _revision;
    }
}
