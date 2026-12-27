// GTA V's fog along each ray of a buffer, for GtaFogTests: after Gta5/fog.hlsl.

ConstantBuffer<GtaFog> fog : register(b0, space1);
ByteAddressBuffer rays : register(t1, space1);
RWByteAddressBuffer fogged : register(u2, space1);

[numthreads(1, 1, 1)]
void cs_fog(uint3 id : SV_DispatchThreadID)
{
    fogged.Store<float4>(id.x * 16, gta_fog(fog, rays.Load<float4>(id.x * 16).xyz, 1.0));
}
