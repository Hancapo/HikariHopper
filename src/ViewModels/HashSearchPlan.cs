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
        var prefixes = Affixes(options.Prefixes);
        var suffixes = Affixes(options.Suffixes);
        if (options.Mode == HashMode.Characters)
        {
            yield return options.Query(targets, prefixes: prefixes, suffixes: suffixes);
            yield break;
        }

        // A user-specified word range is exhaustive. No file index or automatic sampling.
        var allowed = options.Allowed();
        int shortest = int.MaxValue, longest = 0;
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in options.Dictionaries)
        {
            if (!list.Enabled || list.Missing)
                continue;
            foreach (string raw in list.Words())
            {
                token.ThrowIfCancellationRequested();
                string word = raw.Trim();
                int bytes = Bytes(word);
                if (bytes == 0 || bytes > options.MaxBytes || word.Contains('\0') || !allowed(word))
                    continue;
                words.Add(word);
                shortest = Math.Min(shortest, bytes);
                longest = Math.Max(longest, bytes);
            }
        }
        if (words.Count == 0)
            throw new InvalidOperationException("No usable words in the selected dictionaries.");
        string[] vocabulary = [.. words];
        var separators = Parts(options.Separators);
        if (options.AlsoJoined && !separators.Contains(""))
            separators = [.. separators, ""];

        // Prune impossible separator layouts before submitting a GPU search. In particular,
        // ten one-byte words at exactly ten bytes can only be joined without separators.
        var gaps = separators.Select(text => (Mask: text.Replace("?", "??") + "?w", Bytes: Bytes(text))).ToArray();
        int minGap = gaps.Min(g => g.Bytes), maxGap = gaps.Max(g => g.Bytes);
        int minAffixes = prefixes.Min(Bytes) + suffixes.Min(Bytes), maxAffixes = prefixes.Max(Bytes) + suffixes.Max(Bytes);
        for (int count = options.MinWords; count <= Math.Min(options.MaxWords, options.MaxBytes); count++)
        {
            int min = options.MinBytes - maxAffixes - count * longest;
            int max = options.MaxBytes - minAffixes - count * shortest;
            foreach (string mask in Masks("?w", count - 1, min, max))
            {
                if (control != null)
                    control.WordCount = count;
                yield return options.Query(targets, vocabulary, mask, prefixes, suffixes);
            }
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
    private static string[] Affixes(string text) => [.. text.Split(',', StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
}
