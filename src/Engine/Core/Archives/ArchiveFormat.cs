namespace HikariHopper.Core;

/// <summary>
/// A game's archive format, as its module gives it (<see cref="GameModule.Archives"/>): the four bytes every root
/// archive of it starts with, read as a little-endian number; how one opens, with the keys it's given when they're the
/// format's own, else the ones it finds without a game (<see cref="ArchiveNode.OpenRoot"/> picks the format); and how
/// one is written, null while HikariHopper can't write them.
/// </summary>
public sealed record ArchiveFormat(uint Magic, Func<string, ArchiveKeys?, ArchiveNode> Open, ArchiveWriting? Writing = null)
{
    /// <summary>The format of the root archive at <paramref name="path"/>, by its first four bytes.</summary>
    /// <exception cref="InvalidDataException">No game's archives start as it does.</exception>
    public static ArchiveFormat Of(string path)
    {
        Span<byte> start = stackalloc byte[4];
        uint magic = 0;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            if (stream.ReadAtLeast(start, 4, throwOnEndOfStream: false) == 4)
                magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(start);
        return GameCatalog.Modules.Select(module => module.Archives).FirstOrDefault(format => format.Magic == magic)
            ?? throw new InvalidDataException($"{Path.GetFileName(path)} isn't an archive of a game HikariHopper reads");
    }
}
