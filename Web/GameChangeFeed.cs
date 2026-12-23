using System.Threading.Channels;

namespace ChessGame.Web;

/// <summary>
/// 1 対局の変更番号を購読者へ配る。中身は番号だけで、盤面は受け手が取りに行く。
/// 受け手が遅れたときは最新の番号だけを残す。
/// </summary>
public sealed class GameChangeFeed
{
    private readonly object _sync = new();
    private readonly List<Channel<long>> _subscribers = new();
    private bool _closed;

    public int SubscriberCount
    {
        get
        {
            lock (_sync)
            {
                return _subscribers.Count;
            }
        }
    }

    public void Publish(long version)
    {
        lock (_sync)
        {
            foreach (Channel<long> subscriber in _subscribers)
            {
                subscriber.Writer.TryWrite(version);
            }
        }
    }

    /// <summary>対局が消えたときに呼ぶ。購読はすべて終わる。</summary>
    public void Close()
    {
        lock (_sync)
        {
            _closed = true;
            foreach (Channel<long> subscriber in _subscribers)
            {
                subscriber.Writer.TryComplete();
            }

            _subscribers.Clear();
        }
    }

    /// <summary>購読を始める。最初に <paramref name="currentVersion"/> が届く。</summary>
    public Subscription Subscribe(long currentVersion)
    {
        var channel = Channel.CreateBounded<long>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
        channel.Writer.TryWrite(currentVersion);

        lock (_sync)
        {
            if (_closed)
            {
                channel.Writer.TryComplete();
            }
            else
            {
                _subscribers.Add(channel);
            }
        }

        return new Subscription(this, channel);
    }

    private void Remove(Channel<long> channel)
    {
        lock (_sync)
        {
            _subscribers.Remove(channel);
        }
    }

    public sealed class Subscription(GameChangeFeed feed, Channel<long> channel) : IDisposable
    {
        public ChannelReader<long> Reader => channel.Reader;

        public void Dispose() => feed.Remove(channel);
    }
}
