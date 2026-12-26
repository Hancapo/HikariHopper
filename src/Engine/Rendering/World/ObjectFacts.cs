namespace HikariHopper.Rendering.World;

/// <summary>What kind of file an object's model is in.</summary>
internal enum ObjectModelKind
{
    Drawable,

    /// <summary>A model in pieces, with its physics: it can break, or be moved.</summary>
    Fragment,

    /// <summary>One of several drawables in a file.</summary>
    DrawableDictionary,
}

/// <summary>What an object's model carries besides what's seen of it.</summary>
/// <param name="Lights">How many lights.</param>
/// <param name="Collision">Whether it has its own collision, rather than a map's or none.</param>
internal readonly record struct ObjectFacts(int Lights, bool Collision);
