
namespace HikariHopper.Rendering;

/// <summary>
/// An interior room the view takes its timecycle from: its modifiers, the secondary's values over the primary's (none
/// for the outside seen through an opening), how strongly the room applies them, and how much of the view it takes.
/// </summary>
internal readonly record struct TimecycleRoom(TimecycleModifier? Primary, TimecycleModifier? Secondary, float Strength, float Weight)
{
    /// <summary>A field's values: the secondary modifier's, else the primary's.</summary>
    public bool TryGet(string name, out (float A, float B) values)
    {
        values = default;
        return Secondary?.Fields.TryGetValue(name, out values) == true || Primary?.Fields.TryGetValue(name, out values) == true;
    }

    internal bool Same(in TimecycleRoom other) => ReferenceEquals(Primary, other.Primary) && ReferenceEquals(Secondary, other.Secondary);
}

/// <summary>
/// Where in GTA V's world the timecycle is taken, as the game works it out from the camera's position each frame:
/// how strongly the weather's second region (URBAN) is blended over GLOBAL, and the box
/// modifiers in force there, each with its strength, in the order the game applies them. No place, as in the model
/// viewer, is GLOBAL alone, as the game would have it with no position.
/// </summary>
internal sealed class TimecyclePlace
{
    /// <summary>The weather the world is shown in; none for the timecycle every view is lit with.</summary>
    public TimecycleWeather? Weather { get; set; }

    /// <summary>The strength of the weather's second region, 0 to 1.</summary>
    public float Region { get; set; }

    /// <summary>The box modifiers in force, by their order among the game's modifiers, each with its strength.</summary>
    public List<(TimecycleModifier Modifier, float Strength)> Modifiers { get; } = [];

    /// <summary>
    /// The interior rooms the view takes its timecycle from, over all that, in the order they're blended: the one the
    /// camera is in first, then those (and the outside) seen through its openings. None outside, away from one.
    /// </summary>
    public List<TimecycleRoom> Rooms { get; } = [];

    /// <summary>The box modifiers in force that only interiors take, applied after the rooms', by how far inside the view is.</summary>
    public List<(TimecycleModifier Modifier, float Strength)> InteriorModifiers { get; } = [];

    /// <summary>Whether the camera is in a room, and whether it's one the sun doesn't light what's seen from.</summary>
    public bool InRoom { get; set; }

    public bool NoSun { get; set; }

    /// <summary>Whether this is GLOBAL alone: no weather of its own, no region, no modifier and no room.</summary>
    public bool IsGlobal => Weather is null && Region <= 0 && Modifiers.Count == 0 && Rooms.Count == 0;

    /// <summary>Whether <paramref name="other"/> is the same place to the timecycle.</summary>
    public bool Matches(TimecyclePlace other)
    {
        if (Weather != other.Weather || Region != other.Region || Rooms.Count != other.Rooms.Count || InRoom != other.InRoom || NoSun != other.NoSun)
            return false;
        for (int i = 0; i < Rooms.Count; i++)
            if (!Rooms[i].Same(other.Rooms[i]) || Rooms[i].Strength != other.Rooms[i].Strength || Rooms[i].Weight != other.Rooms[i].Weight)
                return false;
        return Same(Modifiers, other.Modifiers) && Same(InteriorModifiers, other.InteriorModifiers);

        static bool Same(List<(TimecycleModifier Modifier, float Strength)> a, List<(TimecycleModifier Modifier, float Strength)> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (!ReferenceEquals(a[i].Modifier, b[i].Modifier) || a[i].Strength != b[i].Strength)
                    return false;
            return true;
        }
    }

    /// <summary>
    /// The largest change in a region's or a modifier's strength from <paramref name="other"/>; one where they differ in
    /// modifiers, or in the rooms seen. A room's share of the view, which any turn of the camera changes, counts for an
    /// eighth of that.
    /// </summary>
    public float Distance(TimecyclePlace other)
    {
        if (Weather != other.Weather || Modifiers.Count != other.Modifiers.Count || Rooms.Count != other.Rooms.Count || InRoom != other.InRoom || NoSun != other.NoSun)
            return 1;
        float distance = MathF.Abs(Region - other.Region);
        for (int i = 0; i < Modifiers.Count; i++)
        {
            if (!ReferenceEquals(Modifiers[i].Modifier, other.Modifiers[i].Modifier))
                return 1;
            distance = MathF.Max(distance, MathF.Abs(Modifiers[i].Strength - other.Modifiers[i].Strength));
        }
        for (int i = 0; i < Rooms.Count; i++)
        {
            if (!Rooms[i].Same(other.Rooms[i]))
                return 1;
            distance = MathF.Max(distance, MathF.Abs(Rooms[i].Weight - other.Rooms[i].Weight) / 8);
        }
        return distance;
    }

    public void CopyFrom(TimecyclePlace other)
    {
        (Weather, Region) = (other.Weather, other.Region);
        Modifiers.Clear();
        Modifiers.AddRange(other.Modifiers);
        Rooms.Clear();
        Rooms.AddRange(other.Rooms);
        InteriorModifiers.Clear();
        InteriorModifiers.AddRange(other.InteriorModifiers);
        (InRoom, NoSun) = (other.InRoom, other.NoSun);
    }

    public void Clear()
    {
        (Weather, Region) = (null, 0);
        Modifiers.Clear();
        ClearRooms();
    }

    /// <summary>Outside, away from any interior.</summary>
    public void ClearRooms()
    {
        Rooms.Clear();
        InteriorModifiers.Clear();
        InRoom = NoSun = false;
    }
}

/// <summary>
/// The timecycle's keyframe at one time and place, every field worked out once (the region blend, then the
/// box modifiers over it) and read from then on: made again only when the hour or the place changes.
/// </summary>
internal sealed class TimecycleFrame
{
    private readonly Dictionary<string, float> values = [];

    internal Dictionary<string, float> Values => values;

    /// <summary>The timecycle the fields were worked out from: another one starts them again.</summary>
    internal object? Source { get; set; }

    /// <summary>The field's value, nought where the timecycle hasn't it.</summary>
    public float Get(string name) => values.TryGetValue(name, out float value) ? value : 0;
}

/// <summary>
/// How a timecycle modifier changes each field it sets, as the game's variable table gives each field its
/// kind of change and the game applies it: in the game's code, not its data files. Fields not listed interpolate.
/// </summary>
internal static class TimecycleModifierBlend
{
    internal enum Kind : byte { Interpolate, None, InterpolateMultiplied, Clamp, Max }

    private static readonly Dictionary<string, Kind> Kinds = Build();

    internal static Kind Of(string name) => Kinds.GetValueOrDefault(name);

    /// <summary>A field's value with a modifier's values (<paramref name="a"/>, <paramref name="b"/>) applied at strength <paramref name="t"/>.</summary>
    internal static float Apply(Kind kind, float value, float a, float b, float t)
    {
        float inverse = 1 - t;
        switch (kind)
        {
            case Kind.Interpolate:
                return inverse * value + t * a;
            case Kind.InterpolateMultiplied:
                float local = b * t;
                return (1 - local) * value + local * a;
            case Kind.Clamp:
                // Both against the value before: the second, where both hold, wins.
                float result = value;
                if (value < a)
                    result = inverse * value + t * a;
                if (value > b)
                    result = inverse * value + t * b;
                return result;
            case Kind.Max:
                return MathF.Max(inverse * value, t * a);
            default:
                return value;
        }
    }

    /// <summary>
    /// A field's value with the rooms the view is in and sees applied over it, as the game blends them: each room's own
    /// value over the outside's by its strength, those together by how much of the view each takes, and that over the
    /// outside's by <paramref name="inside"/>, how far inside the view is.
    /// </summary>
    internal static float ApplyRooms(string name, float value, List<TimecycleRoom> rooms, float inside)
    {
        Kind kind = Of(name);
        if (kind == Kind.None)
            return value;
        (float A, float B) start = (value, kind == Kind.InterpolateMultiplied ? 1 : kind == Kind.Clamp ? value : 0), blended = start;
        bool any = false;
        foreach (TimecycleRoom room in rooms)
        {
            if (room.Primary is null)
                continue;
            (float A, float B) own = start;
            if (room.TryGet(name, out var values))
            {
                own = Mix(kind, own, values, room.Strength);
                any = true;
            }
            blended = Mix(kind, blended, own, room.Weight);
        }
        return any ? Apply(kind, value, blended.A, blended.B, inside) : value;
    }

    // One modifier's two values towards another's.
    private static (float A, float B) Mix(Kind kind, (float A, float B) from, (float A, float B) to, float t)
    {
        if (kind == Kind.Max)
            return (MathF.Max((1 - t) * from.A, t * to.A), MathF.Max((1 - t) * from.B, t * to.B));
        if (kind == Kind.InterpolateMultiplied)
            t *= to.B;
        return (from.A + (to.A - from.A) * t, from.B + (to.B - from.B) * t);
    }

    private static Dictionary<string, Kind> Build()
    {
        var kinds = new Dictionary<string, Kind>();
        void Add(Kind kind, params string[] names)
        {
            foreach (string name in names)
                kinds[name] = kind;
        }
        Add(Kind.None,
            "sky_zenith_transition_position", "sky_zenith_transition_east_blend", "sky_zenith_transition_west_blend",
            "sky_zenith_blend_start", "sky_zenith_col_r", "sky_zenith_col_g", "sky_zenith_col_b", "sky_zenith_col_inten",
            "sky_zenith_transition_col_r", "sky_zenith_transition_col_g", "sky_zenith_transition_col_b",
            "sky_zenith_transition_col_inten", "sky_azimuth_transition_position", "sky_azimuth_east_col_r",
            "sky_azimuth_east_col_g", "sky_azimuth_east_col_b", "sky_azimuth_east_col_inten",
            "sky_azimuth_transition_col_r", "sky_azimuth_transition_col_g", "sky_azimuth_transition_col_b",
            "sky_azimuth_transition_col_inten", "sky_azimuth_west_col_r", "sky_azimuth_west_col_g",
            "sky_azimuth_west_col_b", "sky_azimuth_west_col_inten", "sky_hdr", "sky_sun_col_r", "sky_sun_col_g",
            "sky_sun_col_b", "sky_sun_disc_col_r", "sky_sun_disc_col_g", "sky_sun_disc_col_b", "sky_sun_disc_size",
            "sky_sun_hdr", "sky_sun_miephase", "sky_sun_miescatter", "sky_sun_mie_intensity_mult",
            "sky_sun_influence_radius", "sky_sun_scatter_inten", "sky_moon_col_r", "sky_moon_col_g", "sky_moon_col_b",
            "sky_moon_disc_size", "sky_moon_iten", "sky_stars_iten", "sky_moon_influence_radius", "sky_moon_scatter_inten",
            "sky_cloud_gen_frequency", "sky_cloud_gen_scale", "sky_cloud_gen_threshold", "sky_cloud_gen_softness",
            "sky_cloud_density_mult", "sky_cloud_density_bias", "sky_cloud_mid_col_r", "sky_cloud_mid_col_g",
            "sky_cloud_mid_col_b", "sky_cloud_base_col_r", "sky_cloud_base_col_g", "sky_cloud_base_col_b",
            "sky_cloud_base_strength", "sky_cloud_shadow_col_r", "sky_cloud_shadow_col_g", "sky_cloud_shadow_col_b",
            "sky_cloud_shadow_strength", "sky_cloud_gen_density_offset", "sky_cloud_offset", "sky_cloud_overall_strength",
            "sky_cloud_overall_color", "sky_cloud_edge_strength", "sky_cloud_fadeout", "sky_cloud_hdr",
            "sky_cloud_dither_strength", "sky_small_cloud_col_r", "sky_small_cloud_col_g", "sky_small_cloud_col_b",
            "sky_small_cloud_detail_strength", "sky_small_cloud_detail_scale", "sky_small_cloud_density_mult",
            "sky_small_cloud_density_bias", "cloud_shadow_density", "cloud_shadow_softness", "cloud_shadow_opacity");
        Add(Kind.InterpolateMultiplied,
            "light_dir_col_r", "light_dir_col_g", "light_dir_col_b", "light_dir_mult", "light_directional_amb_col_r",
            "light_directional_amb_col_g", "light_directional_amb_col_b", "light_natural_amb_down_col_r",
            "light_natural_amb_down_col_g", "light_natural_amb_down_col_b", "light_natural_amb_up_col_r",
            "light_natural_amb_up_col_g", "light_natural_amb_up_col_b", "light_artificial_int_down_col_r",
            "light_artificial_int_down_col_g", "light_artificial_int_down_col_b", "light_artificial_int_up_col_r",
            "light_artificial_int_up_col_g", "light_artificial_int_up_col_b", "light_artificial_ext_down_col_r",
            "light_artificial_ext_down_col_g", "light_artificial_ext_down_col_b", "light_artificial_ext_up_col_r",
            "light_artificial_ext_up_col_g", "light_artificial_ext_up_col_b", "ped_light_col_r", "ped_light_col_g",
            "ped_light_col_b", "ped_light_mult", "light_ray_col_r", "light_ray_col_g", "light_ray_col_b", "light_ray_mult",
            "light_ray_underwater_mult", "light_ray_heightfalloff", "postfx_shift_col_r", "postfx_shift_col_g",
            "postfx_shift_col_b", "sky_plane_r", "sky_plane_g", "sky_plane_b", "fog_near_col_r", "fog_near_col_g",
            "fog_near_col_b", "fog_near_col_a", "fog_col_r", "fog_col_g", "fog_col_b", "fog_col_a",
            "fog_sun_lighting_calc_pow", "fog_moon_col_r", "fog_moon_col_g", "fog_moon_col_b", "fog_moon_col_a",
            "fog_moon_lighting_calc_pow", "fog_east_col_r", "fog_east_col_g", "fog_east_col_b", "fog_east_col_a",
            "fog_hdr", "fog_haze_col_r", "fog_haze_col_g", "fog_haze_col_b", "fog_haze_hdr",
            "particle_light_intensity_mult");
        Add(Kind.Clamp,
            "light_ray_dist", "fog_start", "fog_density", "fog_falloff", "fog_base_height", "fog_alpha",
            "fog_horizon_tint_scale", "fog_haze_density", "fog_haze_alpha", "fog_haze_start", "far_clip");
        Add(Kind.Max,
            "no_weather_fx", "no_gpu_fx", "no_rain", "no_rain_ripples", "fogvolume_density_scalar",
            "fogvolume_density_scalar_interior", "fogvolume_fog_scaler", "enable_occlusion", "enable_shadow_occlusion",
            "render_exterior", "portal_weight");
        return kinds;
    }
}
