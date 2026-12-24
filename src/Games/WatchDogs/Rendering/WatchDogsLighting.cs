using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsLighting(ViewportRenderer renderer) : GameLighting
{
    private const int CityLights = 6 + WatchDogsEnvironment.AtmosphereVectors;
    internal const int Bytes = (CityLights + 1) * 16;
    private readonly Vector4[] values = new Vector4[Bytes / 16];
    private Buffer? buffer;
    private WatchDogsEnvironment? environment;
    private float hour = float.NaN;
    private bool world;

    internal Buffer For(WatchDogsEnvironment? preset)
    {
        buffer ??= renderer.Device.CreateBuffer(new BufferDescriptor { Size = Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        if (preset != environment)
        {
            environment = preset;
            hour = float.NaN;
        }
        Update();
        return buffer;
    }

    internal override void BeginFrame(CommandEncoder encoder)
    {
        if (buffer is null)
            return;
        Update();
        values[3].W = (float)renderer.SceneTime.TotalSeconds;
        renderer.Queue.WriteBuffer<Vector4>(buffer, 3 * 16, values.AsSpan(3, 1));
    }

    private void Update()
    {
        if (buffer is null || (hour == renderer.Hours && world == renderer.WorldShown))
            return;
        world = renderer.WorldShown;
        hour = renderer.Hours;
        Array.Clear(values);
        float night = Math.Clamp((MathF.Abs(hour - 12) - 5) / 2, 0, 1);
        values[4] = new(DayCycle.SunDirection(hour, renderer.Sky), DayCycle.Wrap(hour));
        values[5] = new(DayCycle.MoonDirection(hour, renderer.Sky), night);
        values[CityLights] = world ? environment?.CityLights(hour) ?? new Vector4(night) : Vector4.One;
        if (environment?.At(hour) is { } sample)
        {
            var fades = DayCycle.Fades(hour, renderer.Sky);
            values[0] = new(renderer.Key.Sun ? sample.SunFront * fades.Sun : sample.Moon * fades.Moon, 0);
            values[1] = new(sample.AmbientSky, 0);
            values[2] = new(sample.AmbientGround, 0);
            float contribution = Math.Clamp(sample.ShadowContribution, 0, 1);
            values[3] = new(sample.ExposureScale, contribution, 1 - contribution, 0);
            if (world)
                environment.Atmosphere(hour, sample.ExposureScale, values.AsSpan(6, WatchDogsEnvironment.AtmosphereVectors));
        }
        else
        {
            values[0] = Vector4.One;
            values[1] = new(.3f);
            values[2] = new(.15f);
            values[3] = new(1, 1, 0, 0);
        }
        renderer.Queue.WriteBuffer(buffer, 0, values);
    }

    // Its world is exposed and tone-mapped as its own post-process does it (exposure.wgsl, tonemap.wgsl).
    internal override string ToneMapModule => "watchdogs/tonemap";
    internal override string ExposureModule => "watchdogs/exposure";
    internal override bool PostShown => renderer.ShownPasses is WatchDogsSky;

    public override void Dispose() => buffer?.Destroy();
}
