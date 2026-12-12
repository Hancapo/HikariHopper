using FiveFury;
using FiveFury.Cryptography;
using HikariHopper.Games.Gta5;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.Files;

/// <summary>What a loaded game (<see cref="LoadedGame"/>) is as GTA V: its edition as FiveFury takes it, and its keys.</summary>
public static class LoadedGta5
{
    extension(LoadedGame)
    {
        /// <summary>A GTA V installation, its edition from <paramref name="target"/>.</summary>
        public static LoadedGame Gta5(string root, GameTarget target, GameCrypto crypto) =>
            new(root, Gta5Game.EditionOf(target), new Rpf7Keys(crypto));
    }

    extension(LoadedGame game)
    {
        /// <summary>Whether it's GTA V, whose texture tables, models and texture editor are GTA V's only so far.</summary>
        public bool IsGtaV => game.Keys is Rpf7Keys;

        /// <summary>GTA V's edition as FiveFury takes it; GTA V's only.</summary>
        public GameTarget Target => game.IsGtaV
            ? Gta5Game.TargetOf(game.Edition)
            : throw new InvalidOperationException($"{game.Edition} isn't GTA V");

        /// <summary>GTA V's keys; GTA V's only.</summary>
        public GameCrypto Crypto => game.Keys is Rpf7Keys gta ? gta.Crypto : throw new InvalidOperationException($"{game.Edition} isn't GTA V");
    }
}
