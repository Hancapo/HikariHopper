using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using CommonFury.Hashing;
using HikariHopper.Core;
using HikariHopper.Core.Search;

namespace HikariHopper.ViewModels;

internal sealed record HashOptions(int MaxBytes = 64, int MaxResults = HashOptions.DefaultResults, bool Collisions = false)
{
    internal const int DefaultResults = 5;
    public IReadOnlyList<HashDictionary> Dictionaries { get; init; } = HashSearch.BuiltIns();
}

internal sealed record HashDictionary(string Name, Func<IEnumerable<string>> Words, string? FilePath = null)
{
    private const string SettingsKey = "hashCollider/dictionaries";

    public bool Enabled { get; set; } = true;
    public bool Custom => FilePath != null;
    public string Label => !Custom && Name == "Japanese" ? "Japanese (romaji)" : Name;
    public bool Missing => FilePath != null && !File.Exists(FilePath);

    // Store the paths in search order. Built-ins can be disabled, but always come after the user's files.
    internal static void Save(IEnumerable<HashDictionary> lists) =>
        AppSettings.SetStringList(SettingsKey, lists.Select(list => $"{(list.Enabled ? 1 : 0)}\t{list.FilePath ?? list.Name}"));

    internal static IReadOnlyList<HashDictionary> Load()
    {
        var builtIns = HashSearch.BuiltIns();
        var custom = new List<HashDictionary>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string value in AppSettings.GetStringList(SettingsKey))
        {
            if (value.Split('\t') is not [var flag, var id] || flag is not ("0" or "1") || !seen.Add(id))
                continue;
            if (Path.IsPathFullyQualified(id) && Path.GetFileName(id).Length > 0)
                custom.Add(HashSearch.FromFile(id) with { Enabled = flag == "1" });
            else if (builtIns.FirstOrDefault(list => list.Name == id) is { } list)
                list.Enabled = flag == "1";
        }
        return [.. custom, .. builtIns];
    }
}

internal sealed record HashResult(string Value, string Source);

internal static class HashSearch
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // Quoting a name forces the text path even when the name itself looks like a number.
    internal static bool TryTarget(string text, bool wide, out ulong target)
    {
        target = 0;
        int prefix = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 2
            : text.StartsWith("hash_", StringComparison.OrdinalIgnoreCase) ? 5 : 0;
        ReadOnlySpan<char> digits = text.AsSpan(prefix);
        bool negative = text.StartsWith('-');
        if (prefix == 0 && !text.AsSpan(negative ? 1 : 0).IsEmpty &&
            text.AsSpan(negative ? 1 : 0).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            if (negative && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long signed)
                && (wide || signed >= int.MinValue))
            {
                target = wide ? unchecked((ulong)signed) : unchecked((uint)signed);
                return true;
            }
            if (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out target) && (wide || target <= uint.MaxValue))
                return true;
        }
        else
        {
            if (prefix == 0 && (text.Length != (wide ? 16 : 8) || !text.All(char.IsAsciiHexDigit)))
                return false;
            if (digits.Length <= (wide ? 16 : 8) && ulong.TryParse(digits, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out target))
                return true;
        }
        throw new FormatException(wide ? "Enter a valid 64-bit hash." : "Enter a valid 32-bit hash.");
    }

    internal static string HashName(string name, bool wide)
    {
        // Use the collider's literal slash and quote rules. Only the 64-bit mode folds non-ASCII letters.
        if (wide)
            return $"0x{MurmurHash3.Hash64(Utf8.GetBytes(name.ToLowerInvariant())):X16}";
        string folded = string.Create(name.Length, name, static (span, value) =>
        {
            for (int i = 0; i < value.Length; i++)
                span[i] = value[i] is >= 'A' and <= 'Z' ? char.ToLowerInvariant(value[i]) : value[i];
        });
        return $"0x{Jenkins.HashCaseSensitive(folded):X8}";
    }

    internal static async IAsyncEnumerable<HashResult> Run(string text, bool wide, HashOptions options, string root,
        [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        text = text.Trim();
        if (!TryTarget(text, wide, out ulong target))
        {
            string name = text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
            if (name.Length == 0 || name.Contains('\0'))
                throw new FormatException("Enter a hash or name.");
            yield return new(HashName(name, wide), wide ? "Murmur64" : "JOAAT");
            yield break;
        }

        using var engine = new HashCollider(wide ? ColliderAlgorithm.Murmur64 : ColliderAlgorithm.Joaat);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Retain a sample per vocabulary, not a second copy of the entire game index.
        const int batchSize = 65536;
        var samples = new List<IReadOnlyList<string>>();
        int remaining = 2 * batchSize;
        int sourcesLeft = options.Dictionaries.Count(list => list.Enabled) + (root.Length == 0 ? 0 : 1);
        foreach (var (source, names) in Dictionaries(root, options.Dictionaries))
        {
            var sample = new List<string>();
            // Reserve room for later languages and give unused space from short lists to the rest.
            int capacity = Math.Min(batchSize, remaining / sourcesLeft--);
            foreach (string[] batch in Filter(names, options.MaxBytes, sample, capacity, token).Chunk(batchSize))
            {
                var query = new HashQuery
                {
                    Targets = [target], Dictionaries = [batch], MaxLength = options.MaxBytes, MaxResults = options.MaxResults
                };
                await foreach (HashMatch hit in engine.SearchAsync(query, token))
                {
                    if (seen.Add(hit.Name))
                        yield return new(hit.Name, source);
                    if (seen.Count >= options.MaxResults)
                        yield break;
                }
            }
            if (sample.Count > 0)
            {
                samples.Add(sample);
                remaining -= sample.Count;
            }
        }

        // Keep a direct lookup concise unless the user explicitly requests more alternatives.
        if (seen.Count != 0 && (wide || options.MaxResults <= HashOptions.DefaultResults))
            yield break;

        var examples = samples.SelectMany(group => group)
            .Where(name => name.AsSpan().IndexOfAny("_./\\-0123456789") >= 0).Take(batchSize).ToArray();
        if (examples.Length > 0)
        {
            var patterns = new HashQuery
            {
                Targets = [target], Dictionaries = [examples], PatternRounds = 1,
                MaxLength = options.MaxBytes, MaxResults = options.MaxResults
            };
            await foreach (HashMatch hit in engine.SearchAsync(patterns, token))
            {
                if (seen.Add(hit.Name))
                    yield return new(hit.Name, "Inferred");
                if (seen.Count >= options.MaxResults)
                    yield break;
            }
        }

        // The same spelling can be found by several masks. Count it once across the entire search.
        foreach (var query in HashNameParts.Queries(samples, target, wide, options, token))
        {
            await foreach (HashMatch hit in engine.SearchAsync(query, token))
            {
                if (seen.Add(hit.Name))
                    yield return new(hit.Name, "Combined");
                if (seen.Count >= options.MaxResults)
                    yield break;
            }
        }

        if (seen.Count != 0 || !options.Collisions)
            yield break;
        var generate = new HashQuery { Targets = [target], MaxLength = options.MaxBytes, MaxResults = options.MaxResults };
        await foreach (HashMatch hit in engine.SearchAsync(generate, token))
            yield return new(hit.Name, "Collision");
    }

    // Share the word data across searches. Each settings draft gets its own checkboxes.
    private static readonly HashDictionary[] Catalog =
    [
        Cached("Shader names", () => GameCatalog.Modules.SelectMany(game => game.ShaderIdentifiers).Distinct(StringComparer.OrdinalIgnoreCase)),
        Cached("Technical terms", () => TechnicalNames().Distinct(StringComparer.Ordinal)),
        Cached("Ambient audio", () => WordList("AmbientAudio")),
        Cached("Common words", () => WordList("CommonWords")),
        Cached("English", () => WordList("English").Concat(WordList("EnglishForms"))),
        Cached("Spanish", () => WordList("Spanish")),
        Cached("Portuguese", () => WordList("Portuguese")),
        Cached("Italian", () => WordList("Italian")),
        Cached("Japanese", () => WordList("Japanese"))
    ];

    private static HashDictionary Cached(string name, Func<IEnumerable<string>> load)
    {
        var words = new Lazy<string[]>(() => [.. load()]);
        return new(name, () => words.Value);
    }

    internal static HashDictionary[] BuiltIns() => [.. Catalog.Select(list => list with { })];

    internal static HashDictionary FromFile(string path) =>
        new(Path.GetFileName(path), () => File.ReadLines(path, Utf8), path);

    private static IEnumerable<(string Source, IEnumerable<string> Names)> Dictionaries(string root, IReadOnlyList<HashDictionary> lists)
    {
        foreach (HashDictionary list in lists)
            if (list.Enabled && !list.Missing)
                yield return (list.Name, list.Words());
        if (root.Length != 0)
            yield return ("File index", SearchIndex.KnownGroups(root).SelectMany(group => group.Files)
                .Select(file => Path.GetFileNameWithoutExtension(file.Name)));
    }

    private static IEnumerable<string> WordList(string resource)
    {
        using var stream = typeof(HashSearch).Assembly.GetManifestResourceStream($"Hashing.{resource}.br")
            ?? throw new InvalidDataException($"Missing {resource} dictionary.");
        using var decompressed = new BrotliStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(decompressed, Utf8);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#')
                yield return line;
    }

    private static IEnumerable<string> TechnicalNames()
    {
        foreach (string term in WordList("Technical"))
        {
            yield return term;
            // A folded camel-case identifier has no word separators.
            if (term.Contains('_'))
                yield return term.Replace("_", "");
        }
    }

    private static IEnumerable<string> Filter(IEnumerable<string> names, int maxBytes, List<string> sample,
        int capacity, CancellationToken token)
    {
        foreach (string word in names)
        {
            token.ThrowIfCancellationRequested();
            string name = word.Trim();
            if (name.Length == 0 || name.Contains('\0'))
                continue;
            int bytes = Utf8.GetByteCount(name);
            if (sample.Count < capacity && bytes <= 4096)
                sample.Add(name);
            if (bytes <= maxBytes)
                yield return name;
        }
    }
}
