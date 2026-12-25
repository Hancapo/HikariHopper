namespace HikariHopper.Core;

/// <summary>
/// What was read lately, kept by its key for whoever asks for it next: up to <paramref name="budget"/> bytes of it, the
/// least recently used let go of first. On any thread: two asking at once for the same thing read it once.
/// </summary>
/// <remarks>What is kept is shared by everyone who asks for it, so it is only ever read.</remarks>
internal sealed class RecentReads<TKey, TValue>(long budget, IEqualityComparer<TKey>? comparer = null) where TKey : notnull
{
    private sealed class Entry(TKey key, Lazy<(TValue Value, long Bytes)> read)
    {
        public TKey Key { get; } = key;
        public Lazy<(TValue Value, long Bytes)> Read { get; } = read;
        // Counted once it's read; nothing until then.
        public long Bytes { get; set; }
    }

    private readonly Lock gate = new();
    private readonly Dictionary<TKey, LinkedListNode<Entry>> known = new(comparer);
    // Most recently used first.
    private readonly LinkedList<Entry> order = new();
    private long held;

    /// <summary>
    /// What is kept under <paramref name="key"/>, or what <paramref name="read"/> gives, kept from now on, with how many
    /// bytes it holds. A read that fails keeps nothing.
    /// </summary>
    public TValue Get(TKey key, Func<(TValue Value, long Bytes)> read)
    {
        LinkedListNode<Entry>? node;
        lock (gate)
        {
            if (known.TryGetValue(key, out node))
            {
                order.Remove(node);
                order.AddFirst(node);
            }
            else
            {
                known.Add(key, node = order.AddFirst(new Entry(key, new(read))));
            }
        }
        (TValue Value, long Bytes) found;
        try
        {
            found = node.Value.Read.Value;
        }
        catch
        {
            lock (gate)
                Remove(node);
            throw;
        }
        lock (gate)
        {
            if (node.Value.Bytes == 0 && node.List is not null)
                held += node.Value.Bytes = Math.Max(1, found.Bytes);
            Trim();
        }
        return found.Value;
    }

    // Lets go of the least recently used until what is kept fits; one being read now is left to its reader.
    private void Trim()
    {
        LinkedListNode<Entry>? last = order.Last;
        while (held > budget && last is not null && last != order.First)
        {
            LinkedListNode<Entry>? before = last.Previous;
            if (last.Value.Bytes > 0)
                Remove(last);
            last = before;
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        if (node.List is null)
            return;
        order.Remove(node);
        known.Remove(node.Value.Key);
        held -= node.Value.Bytes;
    }
}
