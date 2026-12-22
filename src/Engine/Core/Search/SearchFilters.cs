namespace HikariHopper.Core.Search;

internal enum SearchSizeUnit { KB = 1024, MB = 1024 * 1024, GB = 1024 * 1024 * 1024 }

internal readonly record struct SearchSize(decimal Value, SearchSizeUnit Unit)
{
    public decimal Bytes => Value * (int)Unit;
}

/// <summary>One search's choices, copied before a background search can see them.</summary>
internal sealed class SearchFilters(IEnumerable<string> extensions, SearchSize? minimum = null, SearchSize? maximum = null)
{
    public static readonly SearchFilters None = new([]);

    private readonly HashSet<string> types = new(extensions, StringComparer.OrdinalIgnoreCase);
    private readonly long minBytes = minimum is { } min ? (long)decimal.Ceiling(min.Bytes) : 0;
    private readonly long maxBytes = maximum is { } max ? (long)decimal.Floor(max.Bytes) : long.MaxValue;

    public IReadOnlySet<string> Extensions => types;
    public SearchSize? Minimum => minimum;
    public SearchSize? Maximum => maximum;
    public bool Active => types.Count > 0 || minimum.HasValue || maximum.HasValue;

    public bool Matches(string name, long size, SearchCounts? counts)
    {
        bool inRange = size >= minBytes && size <= maxBytes;
        if (counts is null && (!inRange || types.Count == 0))
            return inRange;
        ReadOnlySpan<char> extension = Path.GetExtension(name.AsSpan());
        bool match = inRange && (types.Count == 0 || types.GetAlternateLookup<ReadOnlySpan<char>>().Contains(extension));
        counts?.Add(extension, inRange, match);
        return match;
    }
}

/// <summary>Collected only while the filter sheet is open. A type's count ignores which types are checked.</summary>
internal sealed class SearchCounts
{
    public int Total { get; private set; }
    public int Matching { get; private set; }
    public Dictionary<string, int> ByType { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Add(ReadOnlySpan<char> extension, bool inRange, bool match)
    {
        Total++;
        if (match)
            Matching++;
        var counts = ByType.GetAlternateLookup<ReadOnlySpan<char>>();
        counts.TryGetValue(extension, out int count);
        counts[extension] = inRange ? count + 1 : count;
    }
}
