using System.Buffers;
using System.Globalization;
using Avalonia.Media;
using CommonFury.Hashing;
using CommunityToolkit.Mvvm.ComponentModel;

namespace HikariHopper.ViewModels;

/// <summary>One hash of several searched at once, and the names found for it, the likeliest first.</summary>
internal sealed class HashEntry(ulong target) : ObservableObject
{
    private bool open;
    private string note = "";

    public ulong Target => target;

    public string Hash { get; } = target > uint.MaxValue ? $"0x{target:X16}" : $"0x{target:X8}";

    public List<HashResult> Names { get; } = [];

    public bool Found => Names.Count > 0;

    public string Name => Found ? Names[0].Value : "";

    /// <summary>What's said where its name would be: that there is none, or why it wasn't looked for.</summary>
    public string Note => Found ? "" : note;

    public string Source => Found ? Names[0].Source : "";

    public string Icon => Found ? Names[0].Icon : "";

    public IBrush Ink => Found ? Names[0].Ink : Hikari.Theme.TextDim;

    public IBrush HashInk => Note.Length > 0 ? Hikari.Theme.TextFaint : Hikari.Theme.TextRow;

    public bool HasMore => Names.Count > 1;

    public string More => $"+{Names.Count - 1}";

    public string Chevron => open ? "chevron-up" : "chevron-down";

    /// <summary>Whether its other names are shown under it.</summary>
    public bool Open
    {
        get => open;
        set
        {
            open = value;
            Refresh();
        }
    }

    internal void Say(string text)
    {
        note = text;
        Refresh();
    }

    internal void Refresh() => OnPropertyChanged("");
}

/// <summary>Another name of a hash, shown under it.</summary>
internal sealed record HashAlternative(HashEntry Entry, HashResult Result);

/// <summary>The hashes of one search still to be named, and how many names each has.</summary>
internal sealed class HashTargets(IEnumerable<ulong> targets, int limit)
{
    private readonly Dictionary<ulong, int> named = [];
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);

    /// <summary>Those that can take more names. A query is made for what is left here.</summary>
    public HashSet<ulong> Left { get; } = [.. targets];

    public bool Done => Left.Count == 0;

    /// <summary>Counts a name once across the whole search; false for one not to show.</summary>
    public bool Take(HashMatch hit)
    {
        if (!Left.Contains(hit.Hash) || !seen.Add(hit.Name))
            return false;
        int count = named[hit.Hash] = named.GetValueOrDefault(hit.Hash) + 1;
        if (count >= limit)
            Left.Remove(hit.Hash);
        return true;
    }

    /// <summary>Goes on with only the hashes that have no name yet.</summary>
    public void DropNamed() => Left.ExceptWith(named.Keys);
}

internal static class HashList
{
    private static readonly SearchValues<char> Breaks = SearchValues.Create(" \t,;|=:\"'()[]{}<>");

    /// <summary>The hashes in a pasted text, in order and once each, and how many of its lines have none.</summary>
    /// <remarks>A hash of the other width is kept: the list says which algorithm it needs.</remarks>
    internal static (List<ulong> Hashes, int Skipped) Parse(string text, bool wide)
    {
        string[][] lines = [.. text.Split('\n', '\r').Select(Tokens).Where(line => line.Length > 0)];
        // Eight digits are a decimal number on their own, but one more bare hash in a list of them.
        bool bare = lines.Any(line => line.Any(IsBare));
        var hashes = new List<ulong>();
        var seen = new HashSet<ulong>();
        int skipped = 0;
        foreach (string[] line in lines)
        {
            bool hex = line.Any(IsHex);
            bool any = false;
            foreach (string token in line)
            {
                string value = bare && token.Length is 8 or 16 && token.All(char.IsAsciiDigit) ? "0x" + token : token;
                if (!TryHash(value, wide, out ulong hash) && !TryHash(value, !wide, out hash))
                    continue;
                // "1) 0xB779A091": a small number beside a hash numbers the line.
                if (hex && !IsHex(value) && hash <= ushort.MaxValue)
                    continue;
                any = true;
                if (seen.Add(hash))
                    hashes.Add(hash);
            }
            if (!any)
                skipped++;
        }
        return (hashes, skipped);
    }

    private static string[] Tokens(string line)
    {
        var tokens = new List<string>();
        for (int start = 0; start < line.Length;)
        {
            int length = line.AsSpan(start).IndexOfAny(Breaks);
            if (length < 0)
                length = line.Length - start;
            if (length > 0)
                tokens.Add(line.Substring(start, length));
            start += length + 1;
        }
        return [.. tokens];
    }

    private static bool IsBare(string token) => token.Length is 8 or 16 && token.All(char.IsAsciiHexDigit) && !token.All(char.IsAsciiDigit);

    private static bool IsHex(string token) => IsBare(token) || token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        || token.StartsWith("hash_", StringComparison.OrdinalIgnoreCase);

    private static bool TryHash(string token, bool wide, out ulong hash)
    {
        try
        {
            return HashSearch.TryTarget(token, wide, out hash);
        }
        catch (FormatException)
        {
            hash = 0;
            return false;
        }
    }
}
