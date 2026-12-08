namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class BoundedTerminalCache
{
    private readonly int _capacity;
    private readonly TimeSpan _ttl;
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _lru = new();

    public BoundedTerminalCache(int capacity = 2048, TimeSpan? ttl = null)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }
        _capacity = capacity;
        _ttl = ttl ?? TimeSpan.FromMinutes(15);
        if (_ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl));
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                Trim(DateTimeOffset.UtcNow);
                return _entries.Count;
            }
        }
    }

    public bool TryMarkTerminal(string requestId, DateTimeOffset? nowUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            Trim(now);
            if (_entries.ContainsKey(requestId))
            {
                return false;
            }

            var node = _lru.AddLast(new Entry(requestId, now));
            _entries.Add(requestId, node);
            Trim(now);
            return true;
        }
    }

    public bool Contains(string requestId, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            Trim(now);
            if (!_entries.TryGetValue(requestId, out var node))
            {
                return false;
            }

            _lru.Remove(node);
            _lru.AddLast(node);
            return true;
        }
    }

    private void Trim(DateTimeOffset now)
    {
        var cursor = _lru.First;
        while (cursor is not null)
        {
            var next = cursor.Next;
            if (now - cursor.Value.CreatedAtUtc > _ttl)
            {
                _lru.Remove(cursor);
                _entries.Remove(cursor.Value.RequestId);
            }
            cursor = next;
        }

        while (_lru.First is { } first && _entries.Count > _capacity)
        {
            _lru.RemoveFirst();
            _entries.Remove(first.Value.RequestId);
        }
    }

    private sealed record Entry(string RequestId, DateTimeOffset CreatedAtUtc);
}
