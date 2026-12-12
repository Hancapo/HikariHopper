using FiveFury.Cryptography;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>GTA V's keys, for its RPF7 archives.</summary>
public sealed record Rpf7Keys(GameCrypto Crypto) : ArchiveKeys
{
    /// <summary>The keys of any installation whose key is already cached, for archives opened without a game; null when none is.</summary>
    public static Rpf7Keys? Default() => GameKeys.TryLoadDefault() is { } crypto ? new(crypto) : null;
}
