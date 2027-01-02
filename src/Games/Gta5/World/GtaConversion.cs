using System.IO.Compression;
using CommonFury;
using FiveFury;
using FiveFury.Assets;
using FiveFury.Resources;
using FiveFury.Ydd;
using FiveFury.Ydr;
using FiveFury.Yft;
using FiveFury.Ypt;
using FiveFury.Ytd;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// The files GTA V's editions have each in its own way: models, textures and particles, told by the version of the
/// resource they're in, and made for the other. Either edition reads the other's maps, object types, collisions,
/// navmeshes and animations.
/// </summary>
internal static class GtaConversion
{
    private static (uint Legacy, uint[] Enhanced) VersionsOf(string extension) => extension switch
    {
        ".ydr" => (165, [154, 159]),
        ".ydd" => (165, [159]),
        ".yft" => (162, [171]),
        ".ytd" => (13, [5]),
        ".ypt" => (68, [71]),
        _ => (0, []),
    };

    /// <summary>Whether files of an extension, in lower case and with the dot, are other files in each edition.</summary>
    public static bool Differs(string extension) => VersionsOf(extension).Legacy != 0;

    /// <summary>The edition a file is for, by its extension and how it starts; null when it doesn't say, or is the same for both.</summary>
    public static GameTarget? TargetOf(string extension, ReadOnlySpan<byte> start)
    {
        if (!Differs(extension) || start.Length < ResourceHeader.ByteSize || BitConverter.ToUInt32(start) != ResourceHeader.Magic)
            return null;
        (uint legacy, uint[] enhanced) = VersionsOf(extension);
        uint version = ResourceHeader.Read(start).Version;
        return version == legacy ? GameTarget.Legacy : enhanced.Contains(version) ? GameTarget.Enhanced : null;
    }

    /// <summary>A file made for an edition; null for one that's for it already. What an exporter got wrong in a model is put right.</summary>
    /// <exception cref="InvalidDataException">It can't be read.</exception>
    /// <exception cref="ValidationException">It has something wrong that can't be put right.</exception>
    /// <exception cref="NotSupportedException">The edition has nothing like something in it.</exception>
    public static byte[]? Convert(string name, byte[] data, GameTarget target)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (TargetOf(extension, data) is not { } own)
            throw new InvalidDataException(data.Length >= 4 && data.AsSpan(0, 4).SequenceEqual("FXAP"u8) ? "Encrypted" : "Not a resource of either edition");
        if (own == target)
            return null;
        return extension switch
        {
            ".ydr" => Model(data, bytes => Ydr.Read(bytes), model => AssetRepair.Repair(model, options: GtaModelFormat.Exported), (model, level) => AssetRepair.Write(model, level), model => model.ConvertTo(target).Write()),
            ".ydd" => Model(data, bytes => Ydd.Read(bytes), model => AssetRepair.Repair(model, options: GtaModelFormat.Exported), (model, level) => AssetRepair.Write(model, level), model => model.ConvertTo(target).Write()),
            ".yft" => Model(data, bytes => Yft.Read(bytes), model => AssetRepair.Repair(model, options: GtaModelFormat.Exported), (model, level) => AssetRepair.Write(model, level), model => model.ConvertTo(target).Write()),
            ".ytd" => Textures(data, target),
            _ => Ypt.Read(data).ConvertTo(target).Write(),
        };
    }

    private static byte[] Model<T>(byte[] data, Func<byte[], T> read, Func<T, AssetRepairReport> repair, Func<T, CompressionLevel, byte[]> write, Func<T, byte[]> convert)
    {
        T model = read(data);
        repair(model);
        try
        {
            return convert(model);
        }
        catch (ValidationException)
        {
            // Bytes an exporter left that nothing refers to keep it from being converted: written again, it's without them.
            model = read(write(model, CompressionLevel.Fastest));
            repair(model);
            return convert(model);
        }
    }

    private static byte[] Textures(byte[] data, GameTarget target)
    {
        Ytd textures = Ytd.Read(data);
        AssetRepair.Repair(textures);
        return textures.Write(target);
    }
}
