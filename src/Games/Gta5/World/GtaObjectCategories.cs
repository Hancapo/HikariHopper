using System.IO.Compression;
using System.Text;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// What each of GTA V's objects is, whatever file it's from: worked out once, outside the app, from pictures of all of
/// them (SigLIP 2), their names and their shaders, and kept as a table (Assets/object-categories.bin).
/// </summary>
/// <remarks>
/// The table is compressed: how many categories there are and the group and name of each with the names of its kinds, how
/// many objects, their hashes in order, each as what it adds to the one before, seven bits a byte, and then the category
/// of each, the kind of each, and what the model of each is like: 1 for lights, 2 for its own collision, and from 4 up its
/// size, from one on (<see cref="WorldObjectFilter.SizeOf"/>), nought for one whose model isn't there.
/// </remarks>
internal sealed class GtaObjectCategories
{
    private const string Resource = "HikariHopper.object-categories.bin";

    private readonly uint[] hashes;
    private readonly byte[] categories, kinds, models;

    private GtaObjectCategories(BinaryReader reader)
    {
        var names = new (string, string, string[])[reader.ReadByte()];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = (reader.ReadString(), reader.ReadString(), new string[reader.ReadByte()]);
            for (int j = 0; j < names[i].Item3.Length; j++)
                names[i].Item3[j] = reader.ReadString();
        }
        Names = names;
        hashes = new uint[reader.ReadInt32()];
        uint last = 0;
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = last += (uint)reader.Read7BitEncodedInt();
        categories = reader.ReadBytes(hashes.Length);
        kinds = reader.ReadBytes(hashes.Length);
        models = reader.ReadBytes(hashes.Length);
    }

    /// <summary>Reads the table: a few milliseconds, for whoever files the objects to keep only as long as it takes.</summary>
    public static GtaObjectCategories Read()
    {
        using Stream table = typeof(GtaObjectCategories).Assembly.GetManifestResourceStream(Resource)!;
        using var brotli = new BrotliStream(table, CompressionMode.Decompress);
        // Whole first: byte by byte from what's compressed is slow.
        using var whole = new MemoryStream();
        brotli.CopyTo(whole);
        whole.Position = 0;
        using var reader = new BinaryReader(whole, Encoding.UTF8);
        return new GtaObjectCategories(reader);
    }

    /// <summary>
    /// The categories, in the order they're shown: the group each is in, its name, and the kinds of thing in it (the doors,
    /// the gates and the garage doors); none if they're all of one.
    /// </summary>
    public IReadOnlyList<(string Group, string Name, string[] Kinds)> Names { get; }

    /// <summary>How many objects it knows.</summary>
    public int Count => hashes.Length;

    /// <summary>
    /// Which of <see cref="Names"/> an object is and which of its kinds, by its name's hash; none for one it doesn't know, a
    /// mod's or a newer update's.
    /// </summary>
    public (int Category, int Kind)? Of(uint hash) => Array.BinarySearch(hashes, hash) is >= 0 and var at ? (categories[at], kinds[at]) : null;

    /// <summary>How large an object's model is and what it has, by its name's hash; none for one it doesn't know, or with no model.</summary>
    public (int Size, ObjectTraits Traits)? ModelOf(uint hash) => Array.BinarySearch(hashes, hash) is >= 0 and var at && models[at] >> 2 is > 0 and var size
        ? (size - 1, (ObjectTraits)(models[at] & 3)) : null;
}
