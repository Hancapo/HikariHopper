using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.World;

/// <summary>
/// What a game draws around its world (its sky, and what it draws over it), read from its files as the streaming starts
/// and given to the view as it comes. Each game has its own (WorldIndex.CreateEnvironment); the streamer updates it on the
/// UI thread every frame.
/// </summary>
internal abstract class WorldEnvironment
{
    /// <summary>Nothing around the world: for one whose game draws nothing there.</summary>
    public static WorldEnvironment None { get; } = new Empty();

    /// <summary>Whether what the view waits for is still being read.</summary>
    public abstract bool Reading { get; }

    /// <summary>Done once all it reads is read, or failed: what the streamer waits for before letting go of the world.</summary>
    public abstract Task Read { get; }

    /// <summary>Whether the cut's lights are to be bound with their coronas: once it can draw them.</summary>
    public virtual bool DrawsCoronas => false;

    /// <summary>The weather it's shown in, by its name in the game's files; null for the one it starts with (<see cref="WorldIndex.Weather"/>).</summary>
    public virtual string? Weather { get; set; }

    /// <summary>The light of its weather, once it's read; null for the timecycle every view is lit with.</summary>
    public virtual TimecycleWeather? WeatherLight => null;

    /// <summary>For worlds with independent light placements. Null uses the lights attached to the visible models.</summary>
    public virtual IReadOnlyList<LocalLight>? LightsNear(Vector3 eye) => null;

    /// <summary>
    /// Gives <paramref name="viewport"/> what is read and it hasn't (a viewport made again has nothing), and what changes
    /// with the camera and <paramref name="hours"/>. True when the cut's lights are to be bound again: it can draw their
    /// coronas now.
    /// </summary>
    public abstract bool Update(ViewportRenderer viewport, float hours);

    /// <summary>The cut's lights, bound with their coronas (<see cref="DrawsCoronas"/>).</summary>
    public virtual void LightsBound(WorldLightBinding lighting)
    {
    }

    private sealed class Empty : WorldEnvironment
    {
        public override bool Reading => false;

        public override Task Read => Task.CompletedTask;

        public override bool Update(ViewportRenderer viewport, float hours) => false;
    }
}
