// Red Dead Redemption 2's sky tables, as its sky_system effect's compute programs build them (checked against the game's
// compiled programs, their arithmetic kept as it is):
//   - CS_ComputeTransmittance: 128 x 32, the transmittance to the top of the air for a cosine from the zenith (mu =
//     -0.15 + tan(1.5 u) / tan(1.5) * 1.15) and a height ((v)^2 of 60 km); 32 steps, trapezoids; nought into the ground.
//   - CS_ComputeSingleScatter: 256 x 64 x 32, Bruneton's four coordinates in three: across, 8 cosines between the view
//     and the sun (nu) of 32 sun heights (mu_s) each; up, 64 view cosines above the horizon (mu = -c + (1 + c) u^5);
//     deep, 32 heights (16 m + (w)^2 of 59.968 km). The Rayleigh scattering in colour, the Mie in alpha, each over 4 pi.
//   - CS_ComputeGatherLight: 32 x 32 x 32, the light the last order scatters onto a point, gathered around 32 view
//     cosines, by the sun's cosine (as the transmittance's), the height and nu.
//   - CS_ComputeScatteringOrder: the next order, as the single scattering is marched, from what was gathered.
//   - CS_ComputeAccumulate3D: the orders added up, each by the multiple scattering's intensity.
// Put after Rdr2/atmosphere.hlsl.

struct Rdr2Tables {
    Rdr2Atmosphere atmosphere;
    // How much of each later order is added (sky.MultipleScattering times the timecycle's
    // sky_scattering_multiple_scattering_intensity).
    float4 orders;
};

ConstantBuffer<Rdr2Tables> tables : register(b0, space1);
static const SamplerState table_sampler = samplers[samplerIndices0[1]];
Texture2D<float4> transmittance_table : register(t2, space1);
Texture3D<float4> volume_in : register(t3, space1);
Texture3D<float4> volume_added : register(t4, space1);
RWTexture2D<float4> transmittance_out : register(u5, space1);
RWTexture3D<float4> volume_out : register(u6, space1);

// The extinction a metre at these densities (Rayleigh, aerosols), as the game adds it: the Rayleigh scattering, the
// aerosols' over 0.9 and the ozone with the Rayleigh's density; the fourth the first's.
float4 rdr2_extinction(float2 density)
{
    Rdr2Atmosphere a = tables.atmosphere;
    float aerosol = a.rayleigh_mie.w * density.y * 1.111111;
    float4 rayleigh = float4(a.rayleigh_mie.xyz, a.rayleigh_mie.x) * density.x + aerosol + density.x * float4(a.ozone.xyz, a.ozone.x);
    return rayleigh;
}

// The densities at a height a metre: exp(-h / H) for the Rayleigh's and the aerosols' scale heights.
float2 rdr2_density(float height)
{
    return exp(-height / tables.atmosphere.heights.yz);
}

[numthreads(2, 32, 1)]
void cs_transmittance(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= 128u || id.y >= 32u) {
        return;
    }
    float v = float(id.y) * 0.032258;
    float height = clamp(v * v * RDR2_DEPTH, 0.01, 59999.988281);
    float mu = tan(float(id.x) * 0.011811) * 0.081552 - 0.15;
    float sine = sqrt(max(1.0 - mu * mu, 0.0));
    float r = height + RDR2_GROUND;
    float along = mu * r;
    float a = sine * sine + mu * mu;
    // Into the ground: nothing gets through.
    float ground = (2.0 * along) * (2.0 * along) - a * (r * r - RDR2_GROUND_2) * 4.0;
    bool hits = ground >= 0.0 && (-along * 2.0 - sqrt(ground)) / (a + a) >= 0.0;
    float4 result = float4(0.0, 0.0, 0.0, mu);
    if (!hits) {
        float to_top = -r * mu + sqrt(along * along - (r * r - RDR2_TOP_2));
        float2 ray = to_top * float2(sine, mu);
        float length_ = length(ray);
        float2 step = ray / length_ * (length_ * 0.03125);
        float half_ = length_ * 0.015625;
        float2 previous = rdr2_density(height);
        float2 depth = (float2)0.0;
        for (int i = 1; i <= 32; i++) {
            float2 p = float2(step.x * float(i), step.y * float(i) + height + RDR2_GROUND);
            float2 density = rdr2_density(clamp(length(p) - RDR2_GROUND, 0.0, RDR2_DEPTH));
            depth += (previous + density) * half_;
            previous = density;
        }
        Rdr2Atmosphere at = tables.atmosphere;
        float3 optical = depth.x * at.rayleigh_mie.xyz + depth.y * at.rayleigh_mie.w * 1.111111 + depth.x * at.ozone.xyz;
        result = float4(exp(-optical), mu);
    }
    transmittance_out[id.xy] = result;
}

// A texel of the scattering tables: its height, view cosine (above the horizon), the sun's way in the view's plane and
// the length of its ray, as CS_ComputeSingleScatter and CS_ComputeScatteringOrder work them out. Its ray's step, sine
// and cosine, and whether it reaches the top of the air.
struct Rdr2Texel {
    float height;
    float r;
    float2 view;
    float2 sun;
    float length_;
    bool reaches;
};

Rdr2Texel rdr2_texel(uint3 id)
{
    Rdr2Texel texel = (Rdr2Texel)0;
    float w = float(id.z) * 0.032258;
    float u = float(id.y) * 0.015873;
    texel.height = 16.0 + w * w * 59968.0;
    texel.r = texel.height + RDR2_GROUND;
    float horizon = sqrt((texel.height + 2.0 * RDR2_GROUND) * texel.height) / texel.r;
    float u5 = u * u * u * u * u;
    float mu = max(0.0001 - horizon, u5 * (horizon + 1.0) - horizon);
    float sine = sqrt(max(1.0 - mu * mu, 0.0));
    texel.view = float2(sine, mu);
    float a = sine * sine + mu * mu;
    float along = 2.0 * texel.r * mu;
    float top_discriminant = along * along - 4.0 * a * (texel.r * texel.r - RDR2_TOP_2);
    float to_top = (top_discriminant < 0.0 ? -1.0 : (-along + sqrt(top_discriminant)) / (a + a));
    texel.reaches = to_top > 0.0;
    float ground_discriminant = along * along - 4.0 * a * (texel.r * texel.r - RDR2_GROUND_2);
    float to_ground = (ground_discriminant < 0.0 ? -1.0 : (-along - sqrt(ground_discriminant)) / (a + a));
    texel.length_ = (to_ground > 0.0 ? min(to_ground, to_top) : to_top);
    // Across: the sun's height of 32, then the cosine to the sun of 8.
    float nu = min(floor(float(id.x) * 0.03125) * 0.285714 - 1.0, 1.0);
    float mu_s = tan((float(id.x & 31u) * 0.064516 - 0.74) * 1.1) * 0.186929;
    float across = (sine > 0.00011 ? (nu - mu_s * mu) / sine : 0.0);
    texel.sun = float2(across, mu_s);
    return texel;
}

[numthreads(4, 4, 4)]
void cs_single_scatter(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= 256u || id.y >= 64u || id.z >= 32u) {
        return;
    }
    Rdr2Texel texel = rdr2_texel(id);
    float4 result = float4(1.0, 1.0, 1.0, 0.0);
    if (texel.reaches) {
        Rdr2Atmosphere at = tables.atmosphere;
        float remap = at.heights.x;
        float2 step = texel.view * (texel.length_ * 0.03125);
        float half_ = texel.length_ * 0.015625;
        float start = min(texel.height, RDR2_DEPTH);
        float2 density0 = rdr2_density(start);
        float3 sun0 = transmittance_table.SampleLevel(table_sampler, float2(rdr2_transmittance_u(texel.sun.y), sqrt(start * remap / RDR2_DEPTH)), 0.0).rgb;
        float4 lit0 = float4(sun0, sun0.x) * exp(-rdr2_extinction(density0)) * float4(density0.xxx, density0.y);
        float3 rayleigh_previous = lit0.xyz;
        float mie_previous = lit0.w;
        float2 density_previous = density0;
        float2 depth = (float2)0.0;
        float3 rayleigh = (float3)0.0;
        float mie = 0.0;
        for (int i = 1; i <= 32; i++) {
            float2 p = float2(step.x * float(i), step.y * float(i) + texel.height + RDR2_GROUND);
            float distance = length(p);
            float height = clamp(distance - RDR2_GROUND, 0.0, RDR2_DEPTH);
            float2 density = rdr2_density(height);
            depth += (density_previous + density) * half_;
            float4 view = exp(-(float4(at.rayleigh_mie.xyz, at.rayleigh_mie.x) * depth.x + at.rayleigh_mie.w * 1.111111 * depth.y
                + depth.x * float4(at.ozone.xyz, at.ozone.x)));
            float mu_s = dot(texel.sun, p / distance);
            float3 sun = transmittance_table.SampleLevel(table_sampler, float2(rdr2_transmittance_u(mu_s), sqrt(remap * height / RDR2_DEPTH)), 0.0).rgb;
            float4 lit = view * float4(sun, sun.x);
            mie += (density.y * lit.w + mie_previous) * half_;
            rayleigh += (density.x * lit.xyz + rayleigh_previous) * half_;
            rayleigh_previous = density.x * lit.xyz;
            mie_previous = density.y * lit.w;
            density_previous = density;
        }
        result = float4(at.rayleigh_mie.xyz * rayleigh * RDR2_INVERSE_4PI, at.rayleigh_mie.w * mie * RDR2_INVERSE_4PI);
    }
    volume_out[id] = result;
}

[numthreads(4, 4, 4)]
void cs_gather_light(uint3 id : SV_DispatchThreadID)
{
    if (any(id >= (uint3)32u)) {
        return;
    }
    float v = float(id.y) * 0.032258;
    float mu_s = tan(float(id.x) * 0.048387) * 0.081552 - 0.15;
    float nu = float(id.z) * 0.064516 - 1.0;
    float r = v * v * RDR2_DEPTH * tables.atmosphere.heights.x + RDR2_GROUND;
    float height = abs(r) - RDR2_GROUND;
    float w = sqrt(abs(height) / RDR2_DEPTH);
    float horizon = sqrt(abs(height) * (abs(height) + 2.0 * RDR2_GROUND)) / (abs(height) + RDR2_GROUND);
    float sun_u = rdr2_sun_u(mu_s);
    float4 sum = (float4)0.0;
    for (float angle = 0.0; angle < 6.283185; angle += 0.19635) {
        float mu = cos(angle);
        float sine = sqrt(1.0 - mu * mu);
        float across = (sine > 0.00011 ? (nu - mu_s * mu) / sine : 0.0);
        float up = (-horizon < mu ? pow(saturate((mu + horizon) / (horizon + 1.0)), 0.2) : 1.0);
        float to_sun = dot(float2(sine, mu), float2(across, mu_s)) * 0.5 + 0.5;
        float slice = floor(to_sun * 7.0);
        float between = to_sun * 7.0 - slice;
        float4 a = volume_in.SampleLevel(table_sampler, float3((sun_u + slice) * 0.125, up, w), 0.0);
        float4 b = volume_in.SampleLevel(table_sampler, float3((sun_u + slice + 1.0) * 0.125, up, w), 0.0);
        float4 scattered = lerp(a, b, between);
        sum += float4(scattered.xyz, scattered.w * scattered.x / max(scattered.x, 0.0001));
    }
    volume_out[id] = sum * 0.392699;
}

[numthreads(4, 4, 4)]
void cs_scattering_order(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= 256u || id.y >= 64u || id.z >= 32u) {
        return;
    }
    Rdr2Texel texel = rdr2_texel(id);
    float4 result = (float4)0.0;
    if (texel.reaches) {
        Rdr2Atmosphere at = tables.atmosphere;
        float2 step = texel.view * (texel.length_ * 0.03125);
        float half_ = texel.length_ * 0.015625;
        float nu = dot(texel.sun, texel.view) * 0.5 + 0.5;
        float4 gathered0 = volume_in.SampleLevel(table_sampler, float3(rdr2_transmittance_u(texel.sun.y), sqrt(texel.height / RDR2_DEPTH), nu), 0.0);
        float mie_gathered0 = gathered0.w * gathered0.x / max(gathered0.x, 0.0001);
        float2 density0 = rdr2_density(min(texel.height, RDR2_DEPTH));
        float4 extinction0 = exp(-rdr2_extinction(density0));
        float3 rayleigh_previous = density0.x * gathered0.xyz * extinction0.xyz;
        float mie_previous = density0.y * mie_gathered0 * extinction0.x;
        float2 density_previous = density0;
        float2 depth = (float2)0.0;
        float3 rayleigh = (float3)0.0;
        float mie = 0.0;
        for (int i = 1; i <= 32; i++) {
            float2 p = float2(step.x * float(i), step.y * float(i) + texel.height + RDR2_GROUND);
            float distance = length(p);
            float above = distance - RDR2_GROUND;
            float2 density = rdr2_density(clamp(above, 0.0, RDR2_DEPTH));
            depth += (density_previous + density) * half_;
            float3 view = exp(-(at.rayleigh_mie.xyz * depth.x + at.rayleigh_mie.w * 1.111111 * depth.y + depth.x * at.ozone.xyz));
            float mu_s = dot(texel.sun, p / distance);
            float4 gathered = volume_in.SampleLevel(table_sampler, float3(rdr2_transmittance_u(mu_s), sqrt(abs(above) / RDR2_DEPTH), nu), 0.0);
            float mie_gathered = density.y * gathered.w * gathered.x / max(gathered.x, 0.0001);
            float3 lit = density.x * gathered.xyz;
            mie += (mie_gathered * view.x + mie_previous) * half_;
            rayleigh += (lit * view + rayleigh_previous) * half_;
            rayleigh_previous = view * lit;
            mie_previous = view.x * mie_gathered;
            density_previous = density;
        }
        result = float4(at.rayleigh_mie.xyz * rayleigh * RDR2_INVERSE_4PI, at.rayleigh_mie.w * mie * RDR2_INVERSE_4PI);
    }
    volume_out[id] = result;
}

[numthreads(4, 4, 4)]
void cs_accumulate(uint3 id : SV_DispatchThreadID)
{
    if (any(id >= dimensions(volume_out))) {
        return;
    }
    float4 total = volume_in.Load(int4(id, 0));
    float4 added = volume_added.Load(int4(id, 0));
    volume_out[id] = total + added * tables.orders.x;
}
