using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Cloth;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// GTA V's sky around its world, with its cloud hat, the lens flare over it, its lights' coronas and the LOD lights near
/// the camera, each read from the game's files as the streaming starts.
/// </summary>
internal sealed class GtaWorldEnvironment : WorldEnvironment
{
    private readonly Task<GtaSkyDome?> sky;
    private readonly Task<GtaLensFlare?> lensFlare;
    private readonly Task<GtaCloudHats?> cloudHats;
    // What the lights' coronas are drawn with; and what they were last made for: the cut's lights with coronas and where
    // its lights are, the camera and the hour.
    private Task<GtaCoronaData?> coronas;
    // Those of the maps shown now, while they're read, and the groups of maps the last ones asked for are of.
    private Task<GtaCoronaData?>? coronasNext;
    private IReadOnlySet<string> coronasOf;
    private IReadOnlyList<WorldCoronaLight> coronaLights = [];
    private IReadOnlyList<Vector3> coronaScene = [];
    private Vector3 coronaEye = new(float.NaN);
    private int coronaHour = -1;
    private bool coronasShown, coronasDue;
    private readonly List<GtaCoronaInstance> coronaBuffer = [];

    // The LOD lights in reach: chosen again as the camera moves or the minutes pass.
    private readonly List<LocalLight> lodLights = [];
    private Vector3 lodEye = new(float.NaN);
    private float lodHours = float.NaN;
    // Where the lights of what the session moved were, by the map.
    private IReadOnlyList<Vector3> movedFrom = [];
    private Vector2 lodMultipliers = new(float.NaN);

    // The weathers asked for, each read once, and what the view was last given: the clouds, and the passes and weather its
    // water is set for.
    private readonly GtaWorldIndex index;
    private readonly Dictionary<string, Task<GtaWeather?>> weathers = new(StringComparer.OrdinalIgnoreCase);
    private string? weather;
    private GtaCloudHats? hatsShown;
    private (GtaWorldPasses Passes, GtaWeather? Weather)? watered;
    // The one shown: the last asked for that's read. None for the one the world starts with.
    private GtaWeather? shown;

    public GtaWorldEnvironment(GtaWorldIndex index)
    {
        this.index = index;
        sky = Task.Run(index.LoadSky);
        lensFlare = Task.Run(index.LoadLensFlare);
        cloudHats = Task.Run(index.LoadCloudHats);
        coronasOf = index.ShownMaps;
        coronas = Task.Run(index.LoadCoronas);
    }

    public override bool Reading => !sky.IsCompleted || !lensFlare.IsCompleted || !cloudHats.IsCompleted || Asked is { IsCompleted: false };

    public override Task Read => Task.WhenAll([sky, lensFlare, cloudHats, coronas, coronasNext ?? Task.CompletedTask, .. weathers.Values]);

    public override string? Weather
    {
        get => weather;
        set
        {
            weather = value is null || string.Equals(value, index.Weather?.Id, StringComparison.OrdinalIgnoreCase) ? null : value;
            if (weather is not null && !weathers.ContainsKey(weather))
                weathers[weather] = Task.Run(() => index.LoadWeather(value!));
        }
    }

    public override TimecycleWeather? WeatherLight => shown?.Light;

    private Task<GtaWeather?>? Asked => weather is null ? null : weathers[weather];

    public override bool DrawsCoronas => coronas.IsCompletedSuccessfully && coronas.Result is not null;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        // The game's passes on a viewport that hasn't them (a new one, or one whose world was cleared); then the sky as
        // soon as it's read, and again for passes that haven't it.
        if (viewport.WorldPasses is not GtaWorldPasses passes)
            viewport.ShowWorldPasses(passes = new GtaWorldPasses(viewport));
        if (sky.IsCompletedSuccessfully && sky.Result is { } dome && !passes.HasWorldSky)
        {
            passes.ShowWorldSky(dome);
            watered = null;
        }
        if (lensFlare.IsCompletedSuccessfully && lensFlare.Result is { } flare && !passes.HasWorldLensFlare)
            passes.ShowWorldLensFlare(flare);
        ShowWeather(passes, viewport);
        ReadCoronasAgain();
        bool bindAgain = UpdateCoronas(passes, viewport, hours);
        UpdateLodLights(viewport, hours);
        return bindAgain;
    }

    // The LOD lights again when other groups of maps are shown: until theirs are read, the ones before stay.
    private void ReadCoronasAgain()
    {
        if (!ReferenceEquals(coronasOf, index.ShownMaps))
        {
            coronasOf = index.ShownMaps;
            coronasNext = (coronasNext ?? coronas).ContinueWith(_ => index.LoadCoronas(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        if (coronasNext is not { IsCompleted: true } read)
            return;
        (coronas, coronasNext, coronasShown) = (read, null, false);
        lodEye = new(float.NaN);
    }

    // The weather asked for once it's read, whole: until then the one before stays. Its light is taken with the camera's
    // place (WeatherLight).
    private void ShowWeather(GtaWorldPasses passes, ViewportRenderer viewport)
    {
        if (Asked is not { } asked)
            shown = null;
        else if (asked.IsCompleted)
            shown = asked.IsCompletedSuccessfully ? asked.Result : null;
        GtaCloudHats? hats = shown is not null ? shown.Hats : cloudHats.IsCompletedSuccessfully ? cloudHats.Result : null;
        if (hats != hatsShown || hats is not null && !passes.HasWorldCloudHats)
        {
            passes.ShowWorldCloudHats(hats);
            hatsShown = hats;
        }
        if (passes.HasWorldSky && watered != (passes, shown) && (shown?.Water ?? index.StartingWater) is { } water)
        {
            passes.SetWorldWeather(water, starting: shown?.Water is null);
            viewport.WorldWind = ClothWind.Heading * GtaCloudHats.GroundWind(water.WindMin, water.WindMax);
            watered = (passes, shown);
        }
    }

    public override void LightsBound(WorldLightBinding lighting)
    {
        coronaLights = lighting.Coronas;
        // The LOD lights of what's moved are where it was: neither their coronas nor their light, with its own shown.
        coronaScene = [.. lighting.Positions, .. lighting.MovedFrom];
        coronasDue = true;
        if (!movedFrom.SequenceEqual(lighting.MovedFrom))
        {
            movedFrom = lighting.MovedFrom;
            lodEye = new(float.NaN);
        }
    }

    // How far the camera goes, and how long passes, before the LOD lights are chosen again: they fade by distance and
    // turn on and off over a minute.
    private const float LodLightMove = 2, LodLightMinutes = 1f / 60;

    // The LOD lights near the camera that light the world (GtaLodLightSelection), once the coronas' data is read.
    private void UpdateLodLights(ViewportRenderer viewport, float hours)
    {
        if (!coronas.IsCompletedSuccessfully || coronas.Result is not { } data)
            return;
        Vector3 eye = viewport.Camera.Eye;
        // The timecycle at the camera's place, with its area's modifiers, as the rest of the view is lit.
        TimecycleSample sample = viewport.TimecycleSample;
        var multipliers = new Vector2(sample.GetOr("light_falloff_mult", 1), sample.GetOr("lodlight_range_mult", 1));
        if (MathF.Abs(hours - lodHours) < LodLightMinutes && Vector3.DistanceSquared(eye, lodEye) < LodLightMove * LodLightMove
            && multipliers == lodMultipliers)
            return;
        (lodEye, lodHours, lodMultipliers) = (eye, hours, multipliers);
        float ground = data.HeightMap?.MinimumInterpolated(eye.X, eye.Y) ?? 0;
        GtaLodLightSelection.Select(lodLights, data.LodLights, data.Visuals, eye, hours, MathF.Max(0, eye.Z - ground),
            multipliers.X, multipliers.Y);
        if (movedFrom.Count > 0)
        {
            var taken = GtaCoronas.SceneLightKeys(movedFrom);
            lodLights.RemoveAll(light => GtaCoronas.IsSceneLight(taken, light.Position));
        }
        viewport.Lighting<GtaLighting>().SetLodLights(lodLights);
    }

    // How far past their reach the LOD lights near the camera are taken, and how far the camera goes before they're
    // taken again.
    private const float CoronaMargin = 100, CoronaMove = 50;

    // The coronas' textures once they're read, and their lights again when the cut's lights were bound again, the hour
    // changed, or the camera went far enough for other LOD lights to be in reach. True when they're first shown: the
    // cut's lights are bound again, with their coronas this time.
    private bool UpdateCoronas(GtaWorldPasses passes, ViewportRenderer viewport, float hours)
    {
        if (!coronas.IsCompletedSuccessfully || coronas.Result is not { } data)
            return false;
        bool bindAgain = false;
        if (!coronasShown || !passes.HasWorldCoronas)
        {
            passes.ShowWorldCoronas(data);
            coronasShown = true;
            coronasDue = true;
            bindAgain = true;
        }
        int hour = Math.Clamp((int)hours, 0, 23);
        Vector3 eye = viewport.Camera.Eye;
        if (!coronasDue && hour == coronaHour && Vector3.DistanceSquared(eye, coronaEye) < CoronaMove * CoronaMove)
            return bindAgain;
        coronasDue = false;
        coronaHour = hour;
        coronaEye = eye;
        GtaCoronas.Build(coronaBuffer, coronaLights, coronaScene, data.LodLights, data.Visuals, eye, hour, CoronaMargin);
        passes.SetWorldCoronas(coronaBuffer);
        return bindAgain;
    }
}
