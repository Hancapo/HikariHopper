using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>Several hashes being named at once, a row each: the hash, its likeliest name and where that came from.</summary>
public partial class HashBatchList : UserControl
{
    /// <summary>How wide the hashes are: 64-bit ones need more room.</summary>
    public static readonly StyledProperty<double> HashWidthProperty =
        AvaloniaProperty.Register<HashBatchList, double>(nameof(HashWidth), NarrowHash);

    public static readonly StyledProperty<double> HeaderWidthProperty =
        AvaloniaProperty.Register<HashBatchList, double>(nameof(HeaderWidth), NarrowHash + Ui.Theme.ListInset);

    /// <summary>The ink of a count that opens the other names.</summary>
    public static readonly IImmutableSolidColorBrush MoreInk = ObjectFilterButton.Ink;

    private const double NarrowHash = 118;
    private const double WideHash = 176;

    private List<HashEntry> entries = [];
    private readonly Dictionary<ulong, HashEntry> byTarget = [];
    private readonly ItemCollection<object> rows = [];

    public HashBatchList()
    {
        InitializeComponent();
        Rows.ItemsSource = rows;
        SmoothScrolling.Attach(Scroller);
        foreach (EntryTableHeaderCell header in new[] { HashHeader, NameHeader, SourceHeader })
            header.Clicked += (_, _) => Sort(header);
    }

    /// <summary>Hashes or names were added or removed.</summary>
    internal event Action? Changed;

    /// <summary>A row was clicked, to copy this.</summary>
    internal event Action<string>? CopyAsked;

    public double HashWidth
    {
        get => GetValue(HashWidthProperty);
        private set => SetValue(HashWidthProperty, value);
    }

    public double HeaderWidth
    {
        get => GetValue(HeaderWidthProperty);
        private set => SetValue(HeaderWidthProperty, value);
    }

    internal IReadOnlyList<HashEntry> Entries => entries;

    internal int Found => entries.Count(entry => entry.Found);

    /// <summary>A line per hash with a name, its likeliest: <c>0xB779A091 = adder</c>.</summary>
    internal string Text => string.Join(Environment.NewLine, entries.Where(entry => entry.Found).Select(entry => $"{entry.Hash} = {entry.Name}"));

    internal void Add(IEnumerable<ulong> hashes)
    {
        var added = new List<HashEntry>();
        foreach (ulong hash in hashes)
        {
            var entry = new HashEntry(hash);
            if (byTarget.TryAdd(hash, entry))
                added.Add(entry);
        }
        entries.AddRange(added);
        rows.InsertRange(rows.Count, added);
        Fit();
        Changed?.Invoke();
    }

    internal void Clear()
    {
        entries.Clear();
        byTarget.Clear();
        rows.Clear();
        foreach (EntryTableHeaderCell header in new[] { HashHeader, NameHeader, SourceHeader })
            header.SortActive = false;
        Changed?.Invoke();
    }

    /// <summary>Keeps the hashes and lets go of their names.</summary>
    internal void Reset()
    {
        foreach (HashEntry entry in entries)
        {
            entry.Names.Clear();
            entry.Open = false;
            entry.Say("");
        }
        rows.ResetItems(entries);
        Changed?.Invoke();
    }

    /// <summary>The hashes an algorithm can have made; the others say which one they need.</summary>
    internal ulong[] Targets(bool wide)
    {
        foreach (HashEntry entry in entries)
            entry.Say(!wide && entry.Target > uint.MaxValue ? "Needs Murmur64" : "");
        return [.. entries.Select(entry => entry.Target).Where(target => wide || target <= uint.MaxValue)];
    }

    internal void AddNames(IEnumerable<(ulong Target, HashResult Name)> names)
    {
        var changed = new HashSet<HashEntry>();
        foreach (var (target, name) in names)
        {
            // It may have been removed since.
            if (!byTarget.TryGetValue(target, out HashEntry? entry))
                continue;
            entry.Names.Add(name);
            changed.Add(entry);
            if (entry.Open && entry.HasMore)
                rows.Insert(rows.IndexOf(entry) + entry.Names.Count - 1, new HashAlternative(entry, name));
        }
        foreach (HashEntry entry in changed)
            entry.Refresh();
        Changed?.Invoke();
    }

    /// <summary>The search went through everything: what has no name won't get one.</summary>
    internal void Finish()
    {
        foreach (HashEntry entry in entries.Where(entry => !entry.Found && entry.Note.Length == 0))
            entry.Say("Not found");
    }

    private void Fit()
    {
        HashWidth = entries.Any(entry => entry.Target > uint.MaxValue) ? WideHash : NarrowHash;
        HeaderWidth = HashWidth + Ui.Theme.ListInset;
    }

    private void Sort(EntryTableHeaderCell header)
    {
        header.SortAscending = !header.SortActive || !header.SortAscending;
        foreach (EntryTableHeaderCell each in new[] { HashHeader, NameHeader, SourceHeader })
            each.SortActive = each == header;
        // Those with no name stay last either way.
        var named = header == HashHeader ? entries.OrderBy(_ => 0) : entries.OrderBy(entry => !entry.Found);
        string Key(HashEntry entry) => header == HashHeader ? entry.Target.ToString("X16") : header == NameHeader ? entry.Name : entry.Source;
        entries = [.. header.SortAscending ? named.ThenBy(Key, StringComparer.OrdinalIgnoreCase) : named.ThenByDescending(Key, StringComparer.OrdinalIgnoreCase)];
        rows.ResetItems(entries.SelectMany(entry => entry.Open ? [entry, .. Others(entry)] : new object[] { entry }));
        Scroller.ScrollToHome();
    }

    private static IEnumerable<HashAlternative> Others(HashEntry entry) => entry.Names.Skip(1).Select(name => new HashAlternative(entry, name));

    private void ToggleMore(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HashEntry entry })
            return;
        int at = rows.IndexOf(entry) + 1;
        if (entry.Open)
            rows.RemoveRange(at, entry.Names.Count - 1);
        else
            rows.InsertRange(at, [.. Others(entry)]);
        entry.Open = !entry.Open;
    }

    private void CopyRow(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: { } row })
            CopyAsked?.Invoke(row is HashAlternative other ? other.Result.Value : row is HashEntry { Found: true } named ? named.Name : ((HashEntry)row).Hash);
    }

    private void RemoveRow(object? sender, RoutedEventArgs e)
    {
        switch ((sender as Button)?.DataContext)
        {
            case HashAlternative other:
                other.Entry.Names.Remove(other.Result);
                rows.Remove(other);
                if (!other.Entry.HasMore)
                    other.Entry.Open = false;
                other.Entry.Refresh();
                break;
            case HashEntry entry:
                rows.RemoveRange(rows.IndexOf(entry), entry.Open ? entry.Names.Count : 1);
                entries.Remove(entry);
                byTarget.Remove(entry.Target);
                Fit();
                break;
        }
        Changed?.Invoke();
    }
}
