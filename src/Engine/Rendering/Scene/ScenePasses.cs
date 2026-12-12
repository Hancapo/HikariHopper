namespace HikariHopper.Rendering;

/// <summary>The passes the viewer draws a part in.</summary>
[Flags]
internal enum ScenePasses : byte
{
    None = 0,
    /// <summary>The main view.</summary>
    Main = 1,
    /// <summary>The sun's shadow.</summary>
    Shadow = 2,
    /// <summary>The reflection map.</summary>
    Reflection = 4,
    Every = Main | Shadow | Reflection,
}
