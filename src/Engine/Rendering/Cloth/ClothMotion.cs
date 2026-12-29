using System.Numerics;

namespace HikariHopper.Rendering.Cloth;

/// <summary>
/// One copy of a cloth as it moves: its particles carried by their own speed, their weight and the wind on their
/// triangles, then its edges set right a few times a step (Verlet's, with constraints). It goes in steps of its own, the
/// same however often it's drawn, and what's drawn is between the last two.
/// </summary>
internal sealed class ClothMotion
{
    /// <summary>How long a step is, in seconds.</summary>
    internal const double Step = 1 / 120.0;

    // The most a frame catches up with: a long one leaves the cloth where it was, not steps to do in the next.
    private const int StepsAtOnce = 12;

    // How many times a step sets the edges right.
    private const int Rounds = 3;

    private const float Gravity = 9.81f;

    // How far a step takes a cloth's first ripples, in metres.
    private const float Ripple = .0015f;

    // What a square metre of cloth of weight one takes of the wind against it, over its mass: about 300 grams a square metre.
    private const float Pressure = 2.4f;

    // How soon what slides along the cloth drags it along, a second; how hard the wind fills one that's blown up, and an
    // air dancer's fan it; how much still air holds back what swings slowly in it; how much heavier than a flag an air dancer
    // and canvas are to the wind; and how an air dancer dances.
    private const float Friction = .8f, Filling = .7f, Fan = 25, Still = 1, Fanned = 5, Canvas = 4, Hung = 14, Caught = .25f, Dance = 5;

    // In still air it swings for so many steps, then loses more of its speed with each, up to so much of it.
    private const int CalmSteps = 360;
    private const float CalmLoss = 1e-4f, CalmMost = 1;

    // Faster than this a particle isn't carried, in metres a second.
    private const float Fastest = 8;

    // How little it moves in a step to be at rest, and for how many of them before it's left alone.
    private const float RestSquared = 2.5e-5f * 2.5e-5f;
    private const int RestSteps = 90;

    private readonly ClothSheet sheet;
    private readonly Vector3[] now, before, air, push, drawn, normals, along;
    private readonly float[] share;

    // How many times a flag's weight it is to the wind, as it's placed.
    private float toWind = 1;
    private double pending;
    private int quiet, calm;
    private bool settled, posed;
    private Matrix4x4 placed = Matrix4x4.Identity;
    private Matrix4x4 inverse = Matrix4x4.Identity;
    private bool begun;
    private ClothWind wind;

    public ClothMotion(ClothSheet sheet)
    {
        this.sheet = sheet;
        int count = sheet.Rest.Length;
        now = [.. sheet.Rest];
        before = [.. sheet.Rest];
        drawn = [.. sheet.Rest];
        air = new Vector3[count];
        push = new Vector3[count];
        normals = [.. sheet.RestNormal];
        along = [.. sheet.RestAlong];
        // The least of ripples to begin with: a cloth modelled flat would hold itself out stiff, as nothing would take it
        // out of its own plane to fold.
        for (int i = sheet.Pins; i < count; i++)
            before[i] += sheet.RestNormal[i] * (Ripple * MathF.Sin(Vector3.Dot(sheet.Rest[i], new Vector3(7, 9, 11))));
        // A particle has a share of the wind on each of its triangles.
        share = new float[count];
        foreach (int corner in sheet.Triangles)
            share[corner]++;
        for (int i = 0; i < count; i++)
            share[i] = share[i] > 0 ? 1 / share[i] : 0;
    }

    /// <summary>The particles as drawn, where the scene's vertices are.</summary>
    public ReadOnlySpan<Vector3> Particles => drawn;

    /// <summary>Whether it hangs still, and nothing blows on it: it's not worked out again until something does.</summary>
    public bool Settled => settled;

    /// <summary>
    /// Moves it on by <paramref name="seconds"/>, up to <paramref name="time"/>, in <paramref name="wind"/>; whether it's
    /// drawn anywhere else than before. A model moved since takes it by its pins, the rest left behind to follow.
    /// </summary>
    /// <param name="placement">From the scene's vertices to the world.</param>
    public bool Advance(double seconds, double time, in Matrix4x4 placement, ClothWind wind)
    {
        if (!sheet.Moves)
            return false;
        if (sheet.Traits.Sheltered)
            wind = default;
        if (!begun || placed != placement)
        {
            if (!Matrix4x4.Invert(placement, out Matrix4x4 back))
                return false;
            if (begun)
                LeaveBehind(placement, back);
            (placed, inverse, begun) = (placement, back, true);
            toWind = sheet.Traits.Rises ? Fanned : sheet.Hangs(Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitZ, back))) ? Hung
                : sheet.Covers && !sheet.Traits.Light ? Canvas : sheet.Traits.Tube ? Caught : 1;
            Wake();
        }
        if (this.wind != wind)
        {
            this.wind = wind;
            Wake();
        }
        if (settled)
            return false;
        pending += Math.Max(0, seconds);
        int steps = (int)(pending / Step);
        pending -= steps * Step;
        if (steps > StepsAtOnce)
            steps = StepsAtOnce;
        for (int i = steps - 1; i >= 0 && !settled; i--)
            Move(time - pending - i * Step);
        if (settled)
            pending = 0;
        float between = settled ? 1 : (float)(pending / Step);
        for (int i = 0; i < drawn.Length; i++)
            drawn[i] = Vector3.Lerp(before[i], now[i], between);
        sheet.Frames(drawn, normals, along);
        posed = true;
        return true;
    }

    private void Wake() => (settled, quiet, calm) = (false, 0, 0);

    // What isn't pinned stays where it was in the world as its model goes: but for a move further than the cloth is long,
    // which takes it along.
    private void LeaveBehind(in Matrix4x4 placement, in Matrix4x4 back)
    {
        Matrix4x4 was = placed;
        Vector3 middle = sheet.Rest[0];
        if (Vector3.Distance(Vector3.Transform(middle, was), Vector3.Transform(middle, placement)) > Math.Max(sheet.Spread, .5f))
            return;
        Matrix4x4 moved = was * back;
        for (int i = sheet.Pins; i < now.Length; i++)
        {
            now[i] = Vector3.Transform(now[i], moved);
            before[i] = Vector3.Transform(before[i], moved);
        }
    }

    private void Move(double time)
    {
        const float dt = (float)Step;
        ClothTraits traits = sheet.Traits;
        // What the wind makes of it, by what it is: full of a fan's air, an air dancer leans rather than lie down; what hangs
        // sways about where it hangs; what covers a frame is canvas, several times a flag's weight; a windsock catches it.
        float weight = Math.Max(traits.Weight, .1f) * toWind;
        ClothWind.Gust gust = wind.At(time);
        Vector3 fall = Vector3.TransformNormal(new Vector3(0, 0, traits.Rises ? Gravity : -Gravity) + traits.Force, inverse);
        Matrix4x4 to = placed, from = inverse;
        if (gust.Calm)
            Array.Clear(air);
        else
            for (int i = 0; i < air.Length; i++)
                air[i] = Vector3.TransformNormal(gust.At(Vector3.Transform(now[i], to)), from);

        // The wind on each triangle, by what of it goes through it: no more in a step than has it go with the wind.
        Array.Clear(push);
        int[] triangles = sheet.Triangles;
        float pressure = Pressure / weight * dt, friction = Friction / weight * dt;
        // A fan fills an air dancer, whatever the wind.
        float filling = sheet.Blown is null ? 0 : Filling * Math.Max(gust.Speed, traits.Rises ? Fan : 0) * sheet.Facing * dt;
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            Vector3 face = Vector3.Cross(now[b] - now[a], now[c] - now[a]);
            float size = face.Length();
            if (size < 1e-10f)
                continue;
            face /= size;
            Vector3 past = (air[a] + air[b] + air[c]) / 3 - (now[a] - before[a] + now[b] - before[b] + (now[c] - before[c])) / (3 * dt);
            float through = Vector3.Dot(past, face);
            Vector3 given = face * (through * Math.Min(.6f, pressure * (MathF.Abs(through) + Still))) + (past - face * through) * Math.Min(.6f, friction);
            if (filling != 0)
                given += face * (filling * (sheet.Blown![a] + sheet.Blown[b] + sheet.Blown[c]) / 3);
            push[a] += given;
            push[b] += given;
            push[c] += given;
        }

        // The fan's air goes up it in waves, which throw it about: an air dancer dances.
        bool dances = traits.Rises && sheet.Blown is not null;
        Vector3 up = dances ? Vector3.Normalize(fall) : default, one = dances ? Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < .9f ? Vector3.UnitX : Vector3.UnitY)) : default;
        Vector3 other = Vector3.Cross(up, one);
        float first = (float)(time * 4.7 % Math.Tau), second = (float)(time * 3.1 % Math.Tau);

        // Left in still air it comes to rest, whatever the rounding would have it turn about its pole by for ever.
        calm = gust.Calm && !dances ? calm + 1 : 0;
        float kept = 1 - Math.Clamp((calm - CalmSteps) * CalmLoss, 0, CalmMost);

        int pins = sheet.Pins;
        for (int i = pins; i < now.Length; i++)
        {
            Vector3 pull = fall;
            if (dances)
            {
                float height = Vector3.Dot(now[i] - now[0], up);
                pull += (one * MathF.Sin(first - height * 1.5f) + other * MathF.Sin(second - height * 2.1f)) * Dance;
            }
            Vector3 step = (now[i] - before[i]) * kept + (push[i] * share[i] + pull * dt) * dt;
            float far = step.LengthSquared();
            if (far > Fastest * dt * (Fastest * dt))
                step *= Fastest * dt / MathF.Sqrt(far);
            before[i] = now[i];
            now[i] += step;
        }
        for (int i = 0; i < pins; i++)
            before[i] = now[i] = sheet.Rest[i];

        for (int round = 0; round < Rounds; round++)
            foreach (ref readonly ClothEdge edge in sheet.Edges.AsSpan())
            {
                Vector3 across = now[edge.B] - now[edge.A];
                float length = across.Length();
                if (length < 1e-9f)
                    continue;
                float wrong = (length - edge.Length) / length;
                if (wrong < 0)
                    wrong *= edge.Compression;
                across *= wrong;
                if (edge.A >= pins)
                    now[edge.A] += across * (edge.B < pins ? 1 : edge.Share);
                if (edge.B >= pins)
                    now[edge.B] -= across * (edge.A < pins ? 1 : 1 - edge.Share);
            }

        // Never further from its pin than the cloth there is between them; and whether anything moved.
        float most = 0;
        for (int i = pins; i < now.Length; i++)
        {
            float reach = sheet.Reach[i] * 1.02f;
            Vector3 pin = sheet.Rest[sheet.Anchor[i]], out_ = now[i] - pin;
            float far = out_.LengthSquared();
            if (reach > 0 && far > reach * reach)
                now[i] = pin + out_ * (reach / MathF.Sqrt(far));
            most = Math.Max(most, Vector3.DistanceSquared(now[i], before[i]));
        }
        if (!float.IsFinite(most))
        {
            // Never drawn from a number that isn't one: from its shape at rest again.
            sheet.Rest.CopyTo(now, 0);
            sheet.Rest.CopyTo(before, 0);
            most = 1;
        }
        quiet = most < RestSquared && gust.Calm ? quiet + 1 : 0;
        settled = quiet >= RestSteps;
    }

    /// <summary>Where a vertex that follows the cloth is now, and which way it faces.</summary>
    public void Pose(in ClothFollow follow, out Vector3 position, out Vector3 normal, out Vector3 tangent)
    {
        Vector3 up = normals[follow.By], across = along[follow.By], side = Vector3.Cross(up, across);
        Vector3 Out(Vector3 value) => across * value.X + side * value.Y + up * value.Z;
        position = drawn[follow.A] * follow.WeightA + drawn[follow.B] * follow.WeightB + drawn[follow.C] * (1 - follow.WeightA - follow.WeightB)
            + Out(follow.Offset);
        normal = Out(follow.Normal);
        tangent = Out(follow.Tangent);
    }

    /// <summary>Whether it was ever moved: until then it's drawn as its model is.</summary>
    public bool Posed => posed;
}
