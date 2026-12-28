using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

public sealed class StarMapSnapshotQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false
    });

    private readonly ConcurrentDictionary<Guid, byte> _queuedIds = new();

    public ChannelReader<Guid> Reader => _channel.Reader;

    public bool Enqueue(Guid snapshotId)
    {
        if (!_queuedIds.TryAdd(snapshotId, 0))
        {
            return false;
        }

        return _channel.Writer.TryWrite(snapshotId);
    }

    public void MarkDequeued(Guid snapshotId)
    {
        _queuedIds.TryRemove(snapshotId, out _);
    }
}
