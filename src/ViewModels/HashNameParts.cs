using System.Text;
using CommonFury.Hashing;

namespace HikariHopper.ViewModels;

/// <summary>Build small vocabularies on the CPU. DirectCompute joins their parts without expanding every name in memory.</summary>
internal static class HashNameParts
{
    private const int MaxTripleTerms = 2048;

    internal static IEnumerable<HashQuery> Queries(IReadOnlyList<IReadOnlyList<string>> samples, IReadOnlyCollection<ulong> targets,
        bool wide, HashOptions options, CancellationToken token)
    {
        // Names were cut into parts first: "song2_sparrow" still gives "sparrow" when digits are excluded.
        var allowed = options.Allowed();
        foreach (var (words, mask) in Joins(samples, wide, options, token))
        {
            if (!Possible(mask, allowed))
                continue;
            string[] usable = options.Exclude.Length == 0 ? words : [.. words.Where(allowed)];
            if (usable.Length > 0)
                yield return options.Query(targets, [usable], mask);
        }
    }

    // Whether a mask can give a name at all: its own separators are allowed, and some digit or letter where it has one.
    private static bool Possible(string mask, Func<string, bool> allowed)
    {
        string fixedText = mask.Replace("?w", "").Replace("?d", "").Replace("?l", "");
        return allowed(fixedText)
            && (!mask.Contains("?d") || "0123456789".Any(digit => allowed(digit.ToString())))
            && (!mask.Contains("?l") || "abcdefghijklmnopqrstuvwxyz".Any(letter => allowed(letter.ToString())));
    }

    private static IEnumerable<(string[] Words, string Mask)> Joins(IReadOnlyList<IReadOnlyList<string>> samples,
        bool wide, HashOptions options, CancellationToken token)
    {
        // Try related fragments together before mixing unrelated dictionaries. A large Cartesian
        // product of English words produces plenty of coincidental 32-bit matches.
        var comparer = options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var mixed = new HashSet<string>(comparer);
        var terms = new HashSet<string>(comparer);
        int samplesLeft = samples.Count;
        foreach (var sample in samples)
        {
            token.ThrowIfCancellationRequested();
            var words = new HashSet<string>(comparer);
            foreach (string name in sample)
            {
                token.ThrowIfCancellationRequested();
                words.Add(name);
                AddParts(name, words);
                if (words.Count >= 65536)
                    break;
            }

            int share = (65536 - mixed.Count) / samplesLeft--;
            mixed.UnionWith(words.Take(share));

            // Avoid bias towards the first letters of large alphabetical dictionaries.
            if (!wide && terms.Count < MaxTripleTerms)
            {
                var compact = words.Where(word => word.Length is >= 2 and <= 12 && word.All(char.IsAsciiLetter))
                    .Take(MaxTripleTerms + 1).ToArray();
                if (compact.Length <= MaxTripleTerms)
                    terms.UnionWith(compact);
            }

            if (words.Count > 4096)
            {
                // The language lists are frequency ordered. Try common pairs in the same
                // language before broad cross-list joins can use up the result limit.
                string[] common = [.. sample.Take(4096)];
                yield return Query(common, "?w_?w");
                yield return Query(common, "?w?w");
            }
            else
            {
                foreach (var query in Combinations([.. words]))
                    yield return query;

                // Short forms such as tex, norm and spec may occur only inside longer names.
                int originalCount = words.Count;
                foreach (string word in words.ToArray())
                {
                    if (word.Length < 5 || !word.All(char.IsAsciiLetter))
                        continue;
                    words.Add(word[..3]);
                    words.Add(word[..4]);
                    words.Add(word[^3..]);
                    words.Add(word[^4..]);
                }
                if (words.Count != originalCount)
                    foreach (var query in Combinations([.. words], shortForms: true))
                        yield return query;
            }
        }

        // JOAAT supports GPU joins. Keep the 64-bit forward scan on the smaller masks.
        if (terms.Count > 512)
        {
            string[] compact = [.. terms.Take(MaxTripleTerms)];
            yield return Query(compact, "?w_?w_?w");
            yield return Query(compact, "?w_#?w_?w");
        }
        if (samples.Count > 1 || mixed.Count > 4096)
            foreach (var query in Combinations([.. mixed]))
                yield return query;

        // Broaden the search only after the more specific patterns have been exhausted.
        // Four-word JOAAT joins split into two pairs. A 64-bit forward scan would visit
        // every tuple, so it must stay on the smaller vocabularies above.
        if (!wide && options.MaxResults > HashOptions.DefaultResults)
        {
            foreach (int size in new[] { 512, 1024, 1536 })
            foreach (var sample in samples)
            {
                token.ThrowIfCancellationRequested();
                if (sample.Count < size)
                    continue;
                string[] words = [.. sample.Where(word => word.Length is >= 2 and <= 12 && word.All(char.IsLetter))
                    .Distinct(comparer).Take(size)];
                if (words.Length == size)
                    yield return Query(words, "?w_?w_?w_?w");
            }

            if (mixed.Count > 512)
            {
                string[] words = [.. mixed];
                yield return Query(words, "?w_?w_?d?d");
                yield return Query(words, "?w_?w?d?d");
                yield return Query(words, "?w_?w_?d?d?d");
            }
        }

        static (string[] Words, string Mask) Query(string[] words, string mask) => (words, mask);

        IEnumerable<(string[] Words, string Mask)> Combinations(string[] words, bool shortForms = false)
        {
            foreach (string mask in Masks(words.Length, shortForms, wide))
            {
                token.ThrowIfCancellationRequested();
                yield return Query(words, mask);
            }
        }
    }

    private static IEnumerable<string> Masks(int count, bool shortForms, bool wide)
    {
        yield return "?w";
        yield return "?w_?w";
        yield return "?w?w";
        if (shortForms)
            yield break;
        yield return "?w_?d?d";
        yield return "?w_?d";
        yield return "?w?d";
        yield return "?w?d?d";
        yield return "?w_?l";
        if (wide && count > 4096)
            yield break;
        yield return "?w-?w";
        yield return "?w.?w";
        yield return "?w_#?w";
        yield return "?w_?w_?d";
        yield return "?w_?w?d";
        // Only combine three or four pieces from small vocabularies.
        if (count > 512)
            yield break;
        yield return "?w_?w_?w";
        yield return "?w_#?w_?w";
        yield return "?w_?w_?d?d";
        yield return "?w_?w_?l";
        yield return "?w?w?w";
        if (count <= 128)
            yield return "?w_?w_?w_?w";
    }

    private static void AddParts(string name, HashSet<string> words)
    {
        // Retain adjacent pairs: "ar_birds_owl_night" gives both "ar_birds" and "owl".
        string? previous = null;
        int start = 0;
        for (int i = 0; i <= name.Length; i++)
        {
            bool separator = i == name.Length || name[i] is '_' or '-' or '.' or '/' or '\\' or '#' or ' ';
            if (!separator && !(i > start && char.IsAsciiLetterUpper(name[i]) && char.IsAsciiLetterLower(name[i - 1])))
                continue;
            if (i > start)
            {
                string part = name[start..i];
                words.Add(part);
                if (previous != null)
                {
                    string pair = previous + "_" + part;
                    if (Encoding.UTF8.GetByteCount(pair) <= 4096)
                        words.Add(pair);
                }
                previous = part;
            }
            start = separator ? i + 1 : i;
        }
    }
}
