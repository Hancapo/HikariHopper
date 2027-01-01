using System.Numerics;
using CommonFury;

namespace HikariHopper.Rendering.World;

/// <summary>Time-archetype availability for <see cref="WorldLodGraph.Select"/>. A timed entity follows its hour bit, except
/// that one without <see cref="WorldTimeFlags.FlipWhileVisible"/> keeps its state while <see cref="InView"/> reports it on screen.</summary>
/// <remarks>Not thread-safe. Call <see cref="BeginSelection"/> before each selection and pass <see cref="IsActive"/> as its
/// predicate; budget planning uses the view-independent <see cref="ActiveAt"/>.</remarks>
internal sealed class WorldTimeFilter
{
    private readonly Dictionary<WorldEntityId, (bool Shown, long Selection)> states = [];
    private readonly HashSet<WorldEntityId> held = [];
    private long selection;
    private int hour = 12;
    /// <summary>Hour of the day, 0 through 23.</summary>
    public int Hour { get => hour; set { ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)value, 23u, nameof(value)); hour = value; } }
    /// <summary>Sphere-on-screen test for entities that may not switch while visible; null treats every entity as out of view.</summary>
    public Func<Vector3, float, bool>? InView { get; set; }
    /// <summary>The maps that aren't there now, whole (<see cref="WorldMapSchedule"/>). They come and go at once, in view or not.</summary>
    public IReadOnlySet<uint>? Closed { get; set; }
    /// <summary>True when the latest selection kept an on-screen entity in its old state; select again after the view changes.</summary>
    public bool HasPendingSwitches => held.Count != 0;
    /// <summary>Entities not evaluated by the previous selection keep no state, so they enter in their current-hour state.</summary>
    public void BeginSelection() { selection++; held.Clear(); }
    public bool IsActive(WorldLodNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (IsClosed(node, Closed)) return false;
        if (!node.IsTimed) return true;
        bool wanted = WorldTimeFlags.ActiveAt(node.TimeFlags, hour);
        if (states.TryGetValue(node.Id, out var state) && state.Selection >= selection - 1 && state.Shown != wanted
            && (node.TimeFlags & WorldTimeFlags.FlipWhileVisible) == 0 && InView?.Invoke(node.Center, node.Radius) == true)
        { held.Add(node.Id); wanted = state.Shown; }
        states[node.Id] = (wanted, selection);
        return wanted;
    }
    /// <summary>View-independent availability at <paramref name="hour"/> (0 through 23).</summary>
    public static bool ActiveAt(WorldLodNode node, int hour, IReadOnlySet<uint>? closed = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        return !IsClosed(node, closed) && (!node.IsTimed || WorldTimeFlags.ActiveAt(node.TimeFlags, hour));
    }

    // What's placed in the session is the user's, whichever map it's in.
    private static bool IsClosed(WorldLodNode node, IReadOnlySet<uint>? closed) => closed is { Count: > 0 } && !node.Placed && closed.Contains(node.Id.Map);
}
