using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// A Z-up camera that orbits a centre and zooms towards it (after RedFury's), or flies freely: then it turns about
/// its eye and moves, and its centre is the point a fixed distance ahead, which it orbits again once back. System.Numerics matrices are row-vector
/// and upload as-is: HLSL uses row-major matrices and <c>mul(vector, matrix)</c>.
/// </summary>
internal sealed class OrbitCamera
{
    /// <summary>How much a camera takes in from top to bottom unless it's told otherwise, in degrees.</summary>
    public const float UsualFieldOfView = 55;

    /// <summary>How much it takes in from top to bottom, in degrees.</summary>
    public float FieldOfView
    {
        get => fieldOfView;
        set
        {
            fieldOfView = Math.Clamp(value, 5, 150);
            TanHalf = Slope(fieldOfView);
        }
    }

    private float fieldOfView = UsualFieldOfView;

    /// <summary>How far up the top of its view is, a unit ahead.</summary>
    public float TanHalf { get; private set; } = UsualTanHalf;

    /// <summary><see cref="TanHalf"/> at <see cref="UsualFieldOfView"/>.</summary>
    public static readonly float UsualTanHalf = Slope(UsualFieldOfView);

    private static float Slope(float degrees) => MathF.Tan(float.DegreesToRadians(degrees) / 2);

    /// <summary>The furthest the near plane is, in metres.</summary>
    public const float NearPlane = .005f;

    /// <summary>The near plane for the camera as it is: closer the closer it orbits, at most <see cref="NearPlane"/>.</summary>
    public float Near => Math.Clamp(Distance * .002f, .0001f, NearPlane);

    public Vector3 Center { get; private set; }

    /// <summary>The size of what is framed, which sets the zoom limits and how fast the free camera flies.</summary>
    public float Radius { get; private set; } = 1;

    public float Distance { get; private set; } = 3;

    /// <summary>Azimuth in radians.</summary>
    public float Yaw { get; private set; } = -1;

    /// <summary>Elevation in radians, kept a hair from the poles (<see cref="MaxPitch"/>).</summary>
    public float Pitch { get; private set; } = .35f;

    public Vector3 Eye => Center - Forward * Distance;

    /// <summary>
    /// Where it looks, from its yaw and pitch alone: taking it from the centre and the eye would lose the level part far
    /// from the origin near the poles, and leave no right.
    /// </summary>
    public Vector3 Forward => -new Vector3(MathF.Cos(Pitch) * MathF.Cos(Yaw), MathF.Cos(Pitch) * MathF.Sin(Yaw), MathF.Sin(Pitch));

    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitZ));

    public Vector3 Up => Vector3.Cross(Right, Forward);

    /// <summary>Whether it flies: a drag turns it about its eye, and it moves at <see cref="Speed"/>.</summary>
    public bool Free { get; set; }

    /// <summary>How fast it flies, in metres a second; set from what is framed, and by the wheel while it flies.</summary>
    public float Speed { get; private set; } = 2;

    /// <summary>Looks at a sphere around <paramref name="center"/> from a distance that shows it whole.</summary>
    public void Frame(Vector3 center, float radius)
    {
        if (!float.IsFinite(radius) || radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(radius));
        Center = center;
        Radius = radius;
        Distance = radius * 2.8f;
        Speed = Math.Max(radius, .5f) * 1.5f;
    }

    /// <summary>
    /// Puts the eye at <paramref name="eye"/>, looking along <paramref name="yaw"/> and <paramref name="pitch"/>, at the
    /// distance it is at: a camera spot kept and come back to.
    /// </summary>
    public void Place(Vector3 eye, float yaw, float pitch)
    {
        Yaw = MathF.IEEERemainder(yaw, MathF.Tau);
        Pitch = Math.Clamp(pitch, -MaxPitch, MaxPitch);
        Center = eye + Forward * Distance;
    }

    /// <summary>Where the camera is and how it moves, all of it, for another to take up (<see cref="Restore"/>).</summary>
    public readonly record struct State(Vector3 Center, float Radius, float Distance, float Yaw, float Pitch, float Speed);

    public State Current => new(Center, Radius, Distance, Yaw, Pitch, Speed);

    /// <summary>As another camera was.</summary>
    public void Restore(State state) =>
        (Center, Radius, Distance, Yaw, Pitch, Speed) = (state.Center, state.Radius, state.Distance, state.Yaw, state.Pitch, state.Speed);

    /// <summary>Turns about the eye by a drag in pixels, as <see cref="Orbit"/> turns about the centre: dragging right looks right.</summary>
    public void Look(float dx, float dy)
    {
        Vector3 eye = Eye;
        Orbit(dx, dy);
        Center += eye - Eye;
    }

    /// <summary>
    /// Flies for <paramref name="seconds"/> at <see cref="Speed"/> (times <paramref name="boost"/>): forward along the
    /// view, right, and up in the world, each -1 to 1.
    /// </summary>
    public void Fly(float forward, float right, float up, float seconds, float boost = 1)
    {
        Vector3 direction = Forward * forward + Right * right + Vector3.UnitZ * up;
        if (direction.LengthSquared() > 1)
            direction = Vector3.Normalize(direction);
        Center += direction * (Speed * boost * seconds);
    }

    /// <summary>Flies faster for positive wheel steps, slower for negative.</summary>
    public void Accelerate(float steps) => FlyAt(Speed * MathF.Exp(steps * .2f));

    /// <summary>Flies at this speed from now, in metres a second, within what suits the size of what is framed.</summary>
    public void FlyAt(float speed) => Speed = Math.Clamp(speed, Radius * .02f, Math.Max(Radius, 1) * 200);

    /// <summary>Turns around the centre by a drag in pixels; dragging up raises the camera.</summary>
    public void Orbit(float dx, float dy)
    {
        Yaw = MathF.IEEERemainder(Yaw - dx * .006f, MathF.Tau);
        Pitch = Math.Clamp(Pitch + dy * .006f, -MaxPitch, MaxPitch);
    }

    /// <summary>
    /// The furthest the camera tilts up or down: all but straight, so the view keeps a right and an up (a hair from the
    /// pole, which no one sees).
    /// </summary>
    public const float MaxPitch = MathF.PI / 2 - .001f;

    /// <summary>
    /// Turns to look from along a world axis (+X, -Y, +Z…), as a 3D tool's axis gizmo does: from the side, level; from
    /// above or below, straight down or up, with +Y up the screen (so from below +X is on the left). It looks at the centre from there, at the distance it
    /// is at; the viewer frames what it shows first, so a click shows it whole from that side.
    /// </summary>
    public void LookFrom(Vector3 axis)
    {
        if (MathF.Abs(axis.Z) > MathF.Abs(axis.X) && MathF.Abs(axis.Z) > MathF.Abs(axis.Y))
        {
            Yaw = -MathF.Sign(axis.Z) * MathF.PI / 2;
            Pitch = MathF.Sign(axis.Z) * MaxPitch;
        }
        else
        {
            Yaw = MathF.Atan2(axis.Y, axis.X);
            Pitch = 0;
        }
    }

    /// <summary>
    /// The ray from the eye through a pixel of a view <paramref name="width"/> by <paramref name="height"/> pixels, in
    /// the world, for picking what is under the pointer.
    /// </summary>
    public (Vector3 Origin, Vector3 Direction) Ray(float x, float y, float width, float height)
    {
        float aspect = width / Math.Max(height, 1);
        float across = (2 * (x + .5f) / Math.Max(width, 1) - 1) * TanHalf * aspect;
        float up = (1 - 2 * (y + .5f) / Math.Max(height, 1)) * TanHalf;
        return (Eye, Vector3.Normalize(Forward + Right * across + Up * up));
    }

    /// <summary>Moves closer for positive wheel steps, further for negative.</summary>
    public void Zoom(float steps) => Distance = Math.Clamp(Distance * MathF.Exp(-steps * .12f), Radius * .02f, Radius * 200);

    /// <summary>
    /// The view and an infinite reversed-Z projection (depth is near over distance, zero at infinity), for positions
    /// relative to <paramref name="origin"/>: content far out in the world stays precise. The near plane is a few
    /// millimetres whatever the size of what is framed, so the camera can come right up to a surface; reversed Z in a
    /// 32-bit float depth keeps the rest precise. It is closer still when the camera is that close to the centre.
    /// </summary>
    public Matrix4x4 ViewProjection(float aspect, Vector3 origin = default)
    {
        Vector3 eye = Eye - origin;
        float near = Near;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(float.DegreesToRadians(FieldOfView), aspect, near, near * 2);
        projection.M33 = 0;
        projection.M43 = near;
        return Matrix4x4.CreateLookAt(eye, eye + Forward, Up) * projection;
    }
}
