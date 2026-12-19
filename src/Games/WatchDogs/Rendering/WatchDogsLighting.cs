using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsLighting(ViewportRenderer renderer) : GameLighting
{
    internal const int Bytes = 64;
    private Buffer? buffer;
    private WatchDogsEnvironment? environment;
    private float hour = float.NaN;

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

    internal override void BeginFrame(CommandEncoder encoder) => Update();

    private void Update()
    {
        if (buffer is null || hour == renderer.Hours)
            return;
        hour = renderer.Hours;
        Span<float> values = stackalloc float[Bytes / sizeof(float)];
        values.Clear();
        if (environment?.At(hour) is { } sample)
        {
            sample.SunFront.CopyTo(values[0..3]);
            sample.AmbientSky.CopyTo(values[4..7]);
            sample.AmbientGround.CopyTo(values[8..11]);
            float contribution = Math.Clamp(sample.ShadowContribution, 0, 1);
            values[12] = sample.ExposureScale;
            values[13] = contribution;
            values[14] = 1 - contribution;
        }
        else
        {
            values[0] = values[1] = values[2] = 1;
            values[4] = values[5] = values[6] = .3f;
            values[8] = values[9] = values[10] = .15f;
            values[12] = 1;
            values[13] = 1;
        }
        renderer.Queue.WriteBuffer(buffer, 0, (ReadOnlySpan<float>)values);
    }

    public override void Dispose() => buffer?.Destroy();
}
