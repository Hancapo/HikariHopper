using RedFury.Hashing;
using RedFury.Rpf;

namespace HikariHopper.Games.Rdr2.Files;

/// <summary>
/// The names Red Dead Redemption 2's archives are shown with, which store only their hashes: RedFury's list of the
/// game's, and the ones HikariHopper wrote into archives, kept in a file of the user's so a file added to an archive is
/// shown by its name when the archive is read again.
/// </summary>
internal static class Rdr2Names
{
    private static readonly Lock Gate = new();
    private static RpfNameIndex? index;

    /// <summary>The file the names HikariHopper wrote are kept in; tests point it elsewhere.</summary>
    public static string File
    {
        get;
        set
        {
            lock (Gate)
            {
                field = value;
                index = null;
            }
        }
    } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikariHopper", "rdr2-names.txt");

    /// <summary>Every name known, the game's and the ones written.</summary>
    public static RpfNameIndex Index
    {
        get
        {
            lock (Gate)
                return index ??= Load();
        }
    }

    /// <summary>Keeps <paramref name="names"/>, as archives hash them, that aren't known yet.</summary>
    public static void Learn(IEnumerable<string> names)
    {
        lock (Gate)
        {
            RpfNameIndex known = index ??= Load();
            RpfNameRecord[] added = [.. names.Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(name => name.Length > 0 && !known.Resolve(Jenkins.Hash(name)).Any(record => string.Equals(record.Name, name, StringComparison.OrdinalIgnoreCase)))
                .Select(name => new RpfNameRecord(Jenkins.Hash(name), name, Source))];
            if (added.Length == 0)
                return;
            // The archive has already been written. Keep the names for this session even
            // when the local name list cannot be updated.
            index = new RpfNameIndex(known.Records.Concat(added));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                System.IO.File.AppendAllLines(File, added.Select(record => $"{record.Hash:X8}\t{record.Name}"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Serilog.Log.Warning(error, "Could not save the RDR2 archive name list");
            }
        }
    }

    private const string Source = "hikarihopper";

    // A list that can't be read leaves the game's names.
    private static RpfNameIndex Load()
    {
        if (!System.IO.File.Exists(File))
            return RpfNameIndex.Default;
        try
        {
            using StreamReader reader = System.IO.File.OpenText(File);
            return new RpfNameIndex(RpfNameIndex.Default.Records.Concat(RpfNameIndex.Read(reader, Source).Records));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return RpfNameIndex.Default;
        }
    }
}
