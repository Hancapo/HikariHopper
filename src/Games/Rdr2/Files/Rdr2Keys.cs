using RedFury.Rpf;
using HikariHopper.Core;

namespace HikariHopper.Games.Rdr2.Files;

/// <summary>Red Dead Redemption 2's keys, for its RPF8 archives, read through RedFury.</summary>
public sealed record Rdr2Keys(Rdr2Crypto Crypto) : ArchiveKeys
{
    private static readonly Lazy<Rdr2Keys> Shipped = new(() =>
    {
        using Stream stream = typeof(Rdr2Keys).Assembly.GetManifestResourceStream("HikariHopper.rpf8.dat")
            ?? throw new InvalidOperationException("The RDR2 key tables aren't in this build");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new Rdr2Keys(Rdr2Crypto.Read(copy.ToArray()));
    });

    /// <summary>The tables HikariHopper ships, for <see cref="Games.Rdr2.Rdr2Game.SupportedBuild"/> of the game.</summary>
    public static Rdr2Keys Bundled => Shipped.Value;
}
