using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class DashboardOperationTracker
{
    private readonly object _gate = new();
    private readonly Func<DashboardOperationState, Task> _publish;
    private DashboardOperationState? _current;
    private Action? _cancel;

    public DashboardOperationTracker(Func<DashboardOperationState, Task> publish) =>
        _publish = publish ?? throw new ArgumentNullException(nameof(publish));

    public DashboardOperationState? Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public bool IsBusy
    {
        get
        {
            lock (_gate) return _current?.Status is DashboardOperationStatus.Running or DashboardOperationStatus.Cancelling;
        }
    }

    public async Task<string> BeginAsync(
        DashboardOperationKind kind,
        string requestId,
        IEnumerable<ProviderId> providers,
        string title,
        string stage,
        string detail,
        DashboardProgressMode progressMode = DashboardProgressMode.Indeterminate,
        bool canCancel = false,
        Action? cancel = null)
    {
        var now = DateTimeOffset.UtcNow;
        DashboardOperationState state;
        lock (_gate)
        {
            if (_current?.Status is DashboardOperationStatus.Running or DashboardOperationStatus.Cancelling)
                throw new InvalidOperationException("Another Database Builder operation is already running.");

            state = new DashboardOperationState
            {
                OperationId = Guid.NewGuid().ToString("N"),
                RequestId = requestId,
                Kind = kind,
                Status = DashboardOperationStatus.Running,
                Title = title,
                Stage = stage,
                Detail = detail,
                Providers = providers.Where(provider => provider != ProviderId.Unknown).Distinct().ToArray(),
                CurrentProvider = null,
                ProviderIndex = 0,
                ProgressMode = progressMode,
                Progress = progressMode == DashboardProgressMode.Determinate ? 0 : null,
                StartedAtUtc = now,
                UpdatedAtUtc = now,
                CanCancel = canCancel
            };
            _current = state;
            _cancel = canCancel ? cancel : null;
        }

        await _publish(state).ConfigureAwait(false);
        return state.OperationId;
    }

    public Task ReportAsync(
        string operationId,
        string stage,
        string detail,
        DashboardProgressMode progressMode,
        double? progress = null,
        ProviderId? currentProvider = null,
        int? providerIndex = null,
        bool? canCancel = null)
    {
        DashboardOperationState? state;
        lock (_gate)
        {
            if (_current?.OperationId != operationId || _current.Status != DashboardOperationStatus.Running)
                return Task.CompletedTask;
            var cancelAllowed = canCancel ?? _current.CanCancel;
            var nextProgress = progressMode == DashboardProgressMode.Determinate
                ? Math.Clamp(progress ?? _current.Progress ?? 0, 0, 1)
                : (double?)null;
            if (progressMode == DashboardProgressMode.Determinate &&
                _current.ProgressMode == DashboardProgressMode.Determinate &&
                string.Equals(_current.Stage, stage, StringComparison.Ordinal) &&
                _current.Progress.HasValue)
            {
                nextProgress = Math.Max(_current.Progress.Value, nextProgress ?? 0);
            }
            state = _current with
            {
                Stage = stage,
                Detail = detail,
                ProgressMode = progressMode,
                Progress = nextProgress,
                CurrentProvider = currentProvider ?? _current.CurrentProvider,
                ProviderIndex = providerIndex ?? _current.ProviderIndex,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                CanCancel = cancelAllowed
            };
            _current = state;
        }
        return _publish(state);
    }

    public Task CompleteAsync(string operationId, string stage, string detail) =>
        FinishAsync(operationId, DashboardOperationStatus.Succeeded, stage, detail);

    public Task FailAsync(string operationId, string stage, string detail) =>
        FinishAsync(operationId, DashboardOperationStatus.Failed, stage, detail);

    public Task CancelledAsync(string operationId, string detail) =>
        FinishAsync(operationId, DashboardOperationStatus.Cancelled, "Cancelled", detail);

    public async Task<bool> RequestCancelAsync()
    {
        DashboardOperationState? state;
        Action? cancel;
        lock (_gate)
        {
            if (_current?.Status != DashboardOperationStatus.Running || !_current.CanCancel || _cancel is null)
                return false;
            cancel = _cancel;
            _cancel = null;
            state = _current with
            {
                Status = DashboardOperationStatus.Cancelling,
                Stage = "Cancelling safely",
                Detail = "Finishing the current safe boundary before stopping.",
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                CanCancel = false
            };
            _current = state;
        }

        cancel();
        await _publish(state).ConfigureAwait(false);
        return true;
    }

    private Task FinishAsync(
        string operationId,
        DashboardOperationStatus status,
        string stage,
        string detail)
    {
        DashboardOperationState? state;
        lock (_gate)
        {
            if (_current?.OperationId != operationId) return Task.CompletedTask;
            state = _current with
            {
                Status = status,
                Stage = stage,
                Detail = detail,
                ProgressMode = status == DashboardOperationStatus.Succeeded
                    ? DashboardProgressMode.Determinate
                    : DashboardProgressMode.None,
                Progress = status == DashboardOperationStatus.Succeeded ? 1 : null,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                CanCancel = false
            };
            _current = state;
            _cancel = null;
        }
        return _publish(state);
    }
}
