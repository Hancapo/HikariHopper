using System.Buffers.Binary;

namespace HikariHopper.Core;

/// <summary>
/// A game's archive extension (including the dot), optional little-endian signature and reader.
/// Formats sharing an extension must have distinct signatures. A reader without a signature validates the file itself.
/// </summary>
public sealed record ArchiveFormat(string Extension, uint? Magic, Func<string, ArchiveKeys?, ArchiveNode> Open, ArchiveWriting? Writing = null)
{
    /// <summary>
    /// The name of an archive with another extension, one too common to claim every file of: The Witness' data-pc.zip.
    /// </summary>
    public string? FileName { get; init; }

    internal static bool IsArchive(string path)
    {
        ReadOnlySpan<char> extension = Path.GetExtension(path.AsSpan());
        foreach (string candidate in GameCatalog.ArchiveExtensions)
            if (extension.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        ReadOnlySpan<char> name = Path.GetFileName(path.AsSpan());
        foreach (string candidate in GameCatalog.ArchiveFileNames)
            if (name.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>Chooses a reader by extension and, where present, the first four bytes.</summary>
    public static ArchiveFormat Of(string path)
    {
        string extension = Path.GetExtension(path);
        uint? magic = null;
        foreach (GameModule module in GameCatalog.Modules)
        {
            ArchiveFormat format = module.Archives;
            if (!extension.Equals(format.Extension, StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(path).Equals(format.FileName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (format.Magic is null)
                return format;
            magic ??= ReadMagic(path);
            if (format.Magic == magic)
                return format;
        }
        throw new InvalidDataException($"{Path.GetFileName(path)} isn't an archive of a game HikariHopper reads");
    }

    private static uint ReadMagic(string path)
    {
        Span<byte> start = stackalloc byte[4];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.ReadAtLeast(start, 4, throwOnEndOfStream: false) < 4)
            throw new InvalidDataException($"{Path.GetFileName(path)} isn't an archive of a game HikariHopper reads");
        return BinaryPrimitives.ReadUInt32LittleEndian(start);
    }
}
