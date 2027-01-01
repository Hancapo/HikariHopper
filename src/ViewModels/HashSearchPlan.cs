using System.Text;
using CommonFury.Hashing;

namespace HikariHopper.ViewModels;

internal enum HashMode { Automatic, Words, Characters }

// CommonFury reports synchronously between GPU tiles. Holding the producer here keeps its
// current mask, GPU buffers and enumeration position intact until Resume or cancellation.
internal sealed class HashSearchControl(CancellationToken token, Action<string>? progress = null) : IProgress<HashProgress>, IDisposable
{
    private readonly ManualResetEventSlim running = new(true);
    private long nextUpdate;
    public int WordCount { get; set; }
    public bool Paused => !running.IsSet;
    public void Pause() => running.Reset();
    public void Resume() => running.Set();
    public void Checkpoint() => running.Wait(token);
    public void Report(HashProgress value)
    {
        Checkpoint();
        if (progress == null || WordCount == 0 && value.Generated == 0 || Environment.TickCount64 < nextUpdate)
            return;
        nextUpdate = Environment.TickCount64 + 200;
        string stage = WordCount == 0 ? value.Generated == 1 ? "1 character" : $"{value.Generated} characters"
            : WordCount == 1 ? "1 word" : $"{WordCount} words";
        double percent = (int)(value.Completed * 10000 / value.Total) / 100.0;
        progress($"{stage} · {percent:0.##}% of pattern");
    }
    public void Dispose() => running.Dispose();
}

internal static class HashSearchPlan
{
    public static IEnumerable<HashQuery> Queries(IReadOnlyCollection<ulong> targets, HashOptions options, bool wide, CancellationToken token,
        HashSearchControl? control = null)
    {
        int Bytes(string text) => Encoding.UTF8.GetByteCount(wide && !options.CaseSensitive ? text.ToLowerInvariant() : text);
        // One query tries all the affixes side by side, so none waits for another to be exhausted.
        var prefixes = Affixes(options.Prefixes, options.PrefixOptional);
        var suffixes = Affixes(options.Suffixes, options.SuffixOptional);
        if (options.Mode == HashMode.Characters)
        {
            yield return options.Query(targets, prefixes: prefixes, suffixes: suffixes);
            yield break;
        }

        // A user-specified word range is exhaustive. No file index or automatic sampling.
        var allowed = options.Allowed();
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in options.Dictionaries)
        {
            if (!list.Enabled || list.Missing)
                continue;
            foreach (string raw in list.Words())
            {
                token.ThrowIfCancellationRequested();
                string word = raw.Trim();
                if (word.Length > 0 && !word.Contains('\0'))
                    words.Add(word);
            }
        }
        var first = Vocabulary(options.FirstWord);
        var next = options.NextWords == options.FirstWord || !options.CaseSensitive ? first : Vocabulary(options.NextWords);
        if (first.Words.Length == 0 || next.Words.Length == 0 && options.MinWords > 1)
            throw new InvalidOperationException("No usable words in the selected dictionaries.");
        var separators = Parts(options.Separators);
        if (options.AlsoJoined && !separators.Contains(""))
            separators = [.. separators, ""];

        // Prune impossible separator layouts before submitting a GPU search. In particular,
        // ten one-byte words at exactly ten bytes can only be joined without separators.
        var gaps = separators.Select(text => (Mask: text.Replace("?", "??") + "?w", Bytes: Bytes(text))).ToArray();
        int minGap = gaps.Min(g => g.Bytes), maxGap = gaps.Max(g => g.Bytes);
        int minAffixes = prefixes.Min(Bytes) + suffixes.Min(Bytes), maxAffixes = prefixes.Max(Bytes) + suffixes.Max(Bytes);
        int maxWords = next.Words.Length == 0 ? 1 : Math.Min(options.MaxWords, options.MaxBytes);
        for (int count = options.MinWords; count <= maxWords; count++)
        {
            int min = options.MinBytes - maxAffixes - first.Longest - (count - 1) * next.Longest;
            int max = options.MaxBytes - minAffixes - first.Shortest - (count - 1) * next.Shortest;
            string[][] dictionaries = ReferenceEquals(first.Words, next.Words) || count == 1 ? [first.Words]
                : [first.Words, .. Enumerable.Repeat(next.Words, count - 1)];
            foreach (string mask in Masks("?w", count - 1, min, max))
            {
                if (control != null)
                    control.WordCount = count;
                yield return options.Query(targets, dictionaries, mask, prefixes, suffixes);
            }
        }

        // The words in every case asked for. What is too long or excluded depends on how each ends up written.
        (string[] Words, int Shortest, int Longest) Vocabulary(WordCases cases)
        {
            int shortest = int.MaxValue, longest = 0;
            var usable = new HashSet<string>(StringComparer.Ordinal);
            foreach (string word in words)
            foreach (string form in options.CaseSensitive ? Forms(word, cases) : [word])
            {
                token.ThrowIfCancellationRequested();
                int bytes = Bytes(form);
                if (bytes > options.MaxBytes || !allowed(form) || !usable.Add(form))
                    continue;
                shortest = Math.Min(shortest, bytes);
                longest = Math.Max(longest, bytes);
            }
            return ([.. usable], shortest, longest);
        }

        IEnumerable<string> Masks(string mask, int left, int min, int max)
        {
            token.ThrowIfCancellationRequested();
            if (left * minGap > max || left * maxGap < min)
                yield break;
            if (left == 0)
            {
                yield return mask;
                yield break;
            }
            foreach (var gap in gaps)
            foreach (string next in Masks(mask + gap.Mask, left - 1, min - gap.Bytes, max - gap.Bytes))
                yield return next;
        }
    }

    private static string[] Parts(string text) => [.. text.Split(',').Distinct(StringComparer.Ordinal)];

    // "veh_, prop_" is two prefixes, not one that starts with a space. Only a separator can be a space.
    private static string[] Affixes(string text, bool optional) =>
        [.. text.Split(',', StringSplitOptions.TrimEntries).Concat(optional ? [""] : []).Distinct(StringComparer.Ordinal)];

    private static IEnumerable<string> Forms(string word, WordCases cases)
    {
        if (cases.HasFlag(WordCases.AsIs))
            yield return word;
        if (cases.HasFlag(WordCases.Lower))
            yield return word.ToLowerInvariant();
        if (cases.HasFlag(WordCases.First))
            yield return char.ToUpperInvariant(word[0]) + word[1..];
        if (cases.HasFlag(WordCases.Upper))
            yield return word.ToUpperInvariant();
    }
}
