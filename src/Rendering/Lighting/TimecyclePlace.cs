
namespace HikariHopper.Rendering;

/// <summary>
/// Where in GTA V's world the timecycle is taken, as the game works it out from the camera's position each frame:
/// how strongly the weather's second region (URBAN) is blended over GLOBAL, and the box
/// modifiers in force there, each with its strength, in the order the game applies them. No place, as in the model
/// viewer, is GLOBAL alone, as the game would have it with no position.
/// </summary>
internal sealed class TimecyclePlace
{
    /// <summary>The strength of the weather's second region, 0 to 1.</summary>
    public float Region { get; set; }

    /// <summary>The box modifiers in force, by their order among the game's modifiers, each with its strength.</summary>
    public List<(TimecycleModifier Modifier, float Strength)> Modifiers { get; } = [];

    /// <summary>Whether this is GLOBAL alone: no region and no modifier.</summary>
    public bool IsGlobal => Region <= 0 && Modifiers.Count == 0;

    /// <summary>Whether <paramref name="other"/> is the same place to the timecycle.</summary>
    public bool Matches(TimecyclePlace other)
    {
        if (Region != other.Region || Modifiers.Count != other.Modifiers.Count)
            return false;
        for (int i = 0; i < Modifiers.Count; i++)
            if (!ReferenceEquals(Modifiers[i].Modifier, other.Modifiers[i].Modifier) || Modifiers[i].Strength != other.Modifiers[i].Strength)
                return false;
        return true;
    }

    /// <summary>The largest change in a region's or a modifier's strength from <paramref name="other"/>; one where they differ in modifiers.</summary>
    public float Distance(TimecyclePlace other)
    {
        if (Modifiers.Count != other.Modifiers.Count)
            return 1;
        float distance = MathF.Abs(Region - other.Region);
        for (int i = 0; i < Modifiers.Count; i++)
        {
            if (!ReferenceEquals(Modifiers[i].Modifier, other.Modifiers[i].Modifier))
                return 1;
            distance = MathF.Max(distance, MathF.Abs(Modifiers[i].Strength - other.Modifiers[i].Strength));
        }
        return distance;
    }

    public void CopyFrom(TimecyclePlace other)
    {
        Region = other.Region;
        Modifiers.Clear();
        Modifiers.AddRange(other.Modifiers);
    }

    public void Clear()
    {
        Region = 0;
        Modifiers.Clear();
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
