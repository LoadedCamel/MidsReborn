using System.Threading.Channels;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class BuilderEventBatcher : IAsyncDisposable, IProgress<BuilderEvent>
{
    private readonly Channel<BuilderEvent> _channel = Channel.CreateBounded<BuilderEvent>(new BoundedChannelOptions(4096)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false
    });
    private readonly Func<IReadOnlyList<BuilderEvent>, Task> _publish;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _pump;

    public BuilderEventBatcher(Func<IReadOnlyList<BuilderEvent>, Task> publish)
    {
        _publish = publish;
        _pump = PumpAsync(_cancellation.Token);
    }

    public void Report(BuilderEvent value)
    {
        if (!_channel.Writer.TryWrite(value))
        {
            _ = _channel.Writer.WriteAsync(value, _cancellation.Token);
        }
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        var batch = new List<BuilderEvent>(128);
        while (await _channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            batch.Clear();
            var deadline = Task.Delay(150, cancellationToken);
            while (batch.Count < 250)
            {
                while (batch.Count < 250 && _channel.Reader.TryRead(out var item))
                {
                    batch.Add(item);
                }

                if (batch.Count >= 250 || deadline.IsCompleted)
                {
                    break;
                }

                var available = _channel.Reader.WaitToReadAsync(cancellationToken).AsTask();
                await Task.WhenAny(available, deadline).ConfigureAwait(false);
                if (deadline.IsCompleted) break;
            }

            if (batch.Count > 0)
            {
                await _publish(batch.ToArray()).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Writer.TryComplete();
        _cancellation.Cancel();
        try { await _pump.ConfigureAwait(false); } catch (OperationCanceledException) { }
        _cancellation.Dispose();
    }
}
