using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// How a light flashes by its flashiness (<see cref="LocalLight.Flashiness"/>), as GTA V flashes its light entities': how much of its intensity is on at a time, nought
/// for off. The time is the game's clock in milliseconds, a frame every 33 of them. Lights of a kind flash together:
/// the candles and fires take one random number a frame between them; only the electric and threshold flicker take
/// one of their own. With no weather or radio here, a light on only in the rain stays off, one forced on when the road
/// is wet flickers as it does when dry, and a disco light flashes once a second as with no music playing.
/// </summary>
internal static class LightFlash
{
    public const byte Constant = 0, Random = 1, RandomOverrideIfWet = 2, OnceSecond = 3, TwiceSecond = 4, FiveSecond = 5,
        RandomFlashiness = 6, Off = 7, Unused = 8, Alarm = 9, OnWhenRaining = 10, Cycle1 = 11, Cycle2 = 12, Cycle3 = 13,
        Disco = 14, Candle = 15, Plane = 16, Fire = 17, Threshold = 18, Electric = 19, Strobe = 20;

    // A cycling light's cycle, in milliseconds: on over its first four ninths, the three cycles a third apart.
    private const int CycleTime = 10000;

    /// <summary>
    /// How much of a light of <paramref name="flashiness"/> at <paramref name="position"/> is on at
    /// <paramref name="milliseconds"/>: 1 for all of it, nought for off.
    /// </summary>
    public static float Multiplier(byte flashiness, uint milliseconds, Vector3 position)
    {
        uint time = milliseconds;
        switch (flashiness)
        {
            case Constant:
                return 1;
            case Alarm:
                return (time & 511) < 60 ? 1 : 0;
            case Cycle1 or Cycle2 or Cycle3:
            {
                // Where the light is moves it along its cycle.
                int inCycle = unchecked((int)time + (flashiness - Cycle1) * (CycleTime / 3) + (int)(position.X * 20) + (int)(position.Y * 10)) % CycleTime;
                int zone = inCycle * 9 / CycleTime;
                float within = (inCycle - zone * (CycleTime / 9)) / (float)(CycleTime / 9);
                return zone switch
                {
                    0 => within,
                    1 or 2 => 1,
                    3 => 1 - within,
                    _ => 0,
                };
            }
        }
        uint frame = time / 33;
        switch (flashiness)
        {
            case Random or RandomOverrideIfWet or RandomFlashiness:
                return FlickersOn(time) ? 1 : 0;
            case OnceSecond or Disco:
                return (time & 512) != 0 ? 1 : 0;
            case TwiceSecond:
                return (time & 1024) != 0 ? 1 : 0;
            case FiveSecond:
                return (time & 2048) != 0 ? 1 : 0;
            case Candle:
                return new GameRandom(frame).NextFloat() * (1 - .85f) + .85f;
            case Fire:
                return new GameRandom(frame).NextFloat() * (1 - .5f) + .5f;
            case Threshold:
            {
                // Its threshold at the middle (-(1 + 1/8) + .5 (2 + 2/8)), so half on, half off, steeply between.
                float sign = (frame & 1) != 0 ? -1 : 1;
                float r = sign * (Own(frame, position).NextFloat() * 2 - 1);
                return Math.Clamp(r * 8, -1, 1) * .5f + .5f;
            }
            case Electric:
                return 1 - .012f * (Own(frame, position).NextInt() & 31);
            case Strobe:
                return (frame & 3) != 0 ? 0 : 1;
            default:
                // Off, unused, on in the rain, a plane's (whose flash never turns it on) and any unknown.
                return 0;
        }
    }

    // A flickering light: off now and then over a few frames, but never for long.
    internal static bool FlickersOn(uint milliseconds) => ((milliseconds / 33) & 96) != 0 || ((milliseconds >> 11) & 3) != 0;

    // A light's own random numbers this frame, the same for it and its corona.
    private static GameRandom Own(uint frame, Vector3 position)
    {
        uint hash = frame * 0x9E3779B1u;
        hash = (hash ^ BitConverter.SingleToUInt32Bits(position.X)) * 0x85EBCA77u;
        hash = (hash ^ BitConverter.SingleToUInt32Bits(position.Y)) * 0xC2B2AE3Du;
        hash = (hash ^ BitConverter.SingleToUInt32Bits(position.Z)) * 0x27D4EB2Fu;
        return new GameRandom(hash ^ hash >> 15);
    }
}

/// <summary>The game's random numbers: a multiply-with-carry generator, reset from a seed.</summary>
internal struct GameRandom
{
    private uint seed0, seed1;

    public GameRandom(uint seed)
    {
        seed0 = seed + (seed == 0 ? 1u : 0);
        seed1 = (seed << 16 | seed >> 16) ^ seed;
    }

    /// <summary>The next number, 0 to 2^31 - 1.</summary>
    public int NextInt()
    {
        ulong next = 1557985959ul * seed0 + seed1;
        seed0 = (uint)next;
        seed1 = (uint)(next >> 32);
        return (int)(seed0 & 0x7FFFFFFF);
    }

    /// <summary>The next number from 0 to just under 1, its low 23 bits.</summary>
    public float NextFloat() => (NextInt() & 0x7FFFFF) * (1f / (1 << 23));
}
