using System.Text;

namespace HikariHopper.Rendering.World;

/// <summary>
/// The objects' pictures kept on disk between runs, compressed, one after the other in a file that only grows: its
/// heading says what they were made from, and a file made from anything else is started again.
/// </summary>
/// <remarks>
/// On any thread. The file is only open while it's read or written, so the settings can delete it at any time; a picture
/// that can't be read or kept is just made again.
/// </remarks>
internal sealed class ObjectPictureStore(string path, string fingerprint)
{
    private const uint Magic = 0x504F4848; // "HHOP"
    private const int RecordBytes = 17;
    private const int MostBytes = 16 << 20;

    private readonly Lock gate = new();
    // Where each picture is in the file, and where the last one ends; null until the file is read, and again once it
    // turns out not to be as it was left.
    private Dictionary<WorldAssetKey, (long At, int Bytes)>? places;
    private long end;

    private byte[] Heading()
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(fingerprint);
        }
        return memory.ToArray();
    }

    /// <summary>A picture as it was kept; null when there is none.</summary>
    public byte[]? Read(WorldAssetKey key)
    {
        lock (gate)
        {
            try
            {
                if (!Places().TryGetValue(key, out (long At, int Bytes) place))
                    return null;
                using FileStream file = Open();
                file.Position = place.At;
                var bytes = new byte[place.Bytes];
                file.ReadExactly(bytes);
                return bytes;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                places = null;
                return null;
            }
        }
    }

    /// <summary>Keeps a picture, unless the file can't be written now (another HikariHopper is writing it, say).</summary>
    public void Write(WorldAssetKey key, ReadOnlySpan<byte> picture)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, 1);
                // Deleted, or written by another HikariHopper, since it was last read.
                if (places is null || file.Length != end)
                    Scan(file);
                if (places!.ContainsKey(key))
                    return;
                if (end == 0)
                {
                    byte[] heading = Heading();
                    file.SetLength(0);
                    file.Write(heading);
                    end = heading.Length;
                }
                var record = new byte[RecordBytes + picture.Length];
                BitConverter.TryWriteBytes(record.AsSpan(0), key.Hash);
                record[4] = key.Extension;
                BitConverter.TryWriteBytes(record.AsSpan(5), key.Member);
                BitConverter.TryWriteBytes(record.AsSpan(9), key.TextureDictionary);
                BitConverter.TryWriteBytes(record.AsSpan(13), picture.Length);
                picture.CopyTo(record.AsSpan(RecordBytes));
                // Over what a write that was cut short left after the last whole picture.
                file.SetLength(end);
                file.Position = end;
                file.Write(record);
                places[key] = (end + RecordBytes, picture.Length);
                end += record.Length;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                places = null;
            }
        }
    }

    private FileStream Open() => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

    private Dictionary<WorldAssetKey, (long At, int Bytes)> Places()
    {
        if (places is not null)
            return places;
        if (!File.Exists(path))
        {
            end = 0;
            return places = [];
        }
        using FileStream file = Open();
        Scan(file);
        return places!;
    }

    // Finds the pictures by their records alone, up to the first that isn't whole. None, to start again from the
    // beginning (an end of 0), when it was made from something else.
    private void Scan(FileStream file)
    {
        places = [];
        end = 0;
        byte[] heading = Heading();
        var read = new byte[heading.Length];
        file.Position = 0;
        if (file.ReadAtLeast(read, read.Length, throwOnEndOfStream: false) < read.Length || !read.AsSpan().SequenceEqual(heading))
            return;
        long length = file.Length, at = heading.Length;
        Span<byte> record = stackalloc byte[RecordBytes];
        while (at + RecordBytes <= length)
        {
            file.Position = at;
            file.ReadExactly(record);
            int bytes = BitConverter.ToInt32(record[13..]);
            if (bytes is <= 0 or > MostBytes || at + RecordBytes + bytes > length)
                break;
            places[new WorldAssetKey(BitConverter.ToUInt32(record), record[4], BitConverter.ToUInt32(record[5..]), BitConverter.ToUInt32(record[9..]))] =
                (at + RecordBytes, bytes);
            at += RecordBytes + bytes;
        }
        end = at;
    }
}
