using CommonFury;

namespace HikariHopper.Rendering.World;

/// <summary>Independent geometry destinations.</summary>
[Flags]
internal enum WorldRenderPass
{
    /// <summary>Not drawn; residency and LOD coverage are unaffected.</summary>
    None = 0,
    /// <summary>Main camera, including its depth and material passes.</summary>
    Main = 1,
    Shadows = 2,
    Reflections = 4,
    WaterReflections = 8,
    MirrorReflections = 16,
    All = Main | Shadows | Reflections | WaterReflections | MirrorReflections
}

/// <summary>Resolves placement visibility without altering asset residency or LOD relationships.</summary>
internal static class WorldVisibility
{
    /// <summary>Only-render flags form a union; exclusions always win.</summary>
    public static WorldRenderPass Resolve(uint entityFlags, ulong archetypeFlags = 0)
    {
        // The 64-bit authored archetype mask is independent of the legacy 32-bit Flags field.
        if ((archetypeFlags & 0x800UL) != 0) entityFlags |= 0x00800000u;
        if ((archetypeFlags & 0x2000UL) != 0) entityFlags |= 0x00400000u;
        // 0x4000 participates in the authored only gate but has no visual destination of its own.
        uint only = entityFlags & 0x2A804000u;
        var passes = only == 0 ? WorldRenderPass.All : WorldRenderPass.None;
        if ((only & 0x00800000u) != 0) passes |= WorldRenderPass.Shadows;
        if ((only & 0x02000000u) != 0) passes |= WorldRenderPass.Reflections;
        if ((only & 0x08000000u) != 0) passes |= WorldRenderPass.WaterReflections;
        if ((only & 0x20000000u) != 0) passes |= WorldRenderPass.MirrorReflections;
        if ((entityFlags & 0x00400000u) != 0) passes &= ~WorldRenderPass.Shadows;
        if ((entityFlags & 0x01000000u) != 0) passes &= ~WorldRenderPass.Reflections;
        if ((entityFlags & 0x04000000u) != 0) passes &= ~WorldRenderPass.WaterReflections;
        if ((entityFlags & 0x10000000u) != 0) passes &= ~WorldRenderPass.MirrorReflections;
        return passes;
    }
}
