namespace HikariHopper.Rendering;

// GTA V and RDR2 share the same file names and loose texture lookup order.
internal abstract class RageModelFormat : ModelFormat
{
    public override string? Kind(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".ydr" => "Drawable",
        ".ydd" => "Drawable dictionary",
        ".yft" => "Fragment",
        ".ybn" => "Collision",
        ".ynv" => "Navmesh",
        _ => null,
    };

    public override bool IsDrawable(string name) => Path.GetExtension(name).ToLowerInvariant() is ".ydr" or ".ydd" or ".yft";

    /// <summary>
    /// The texture dictionaries that usually hold a drawable's textures when it doesn't embed them, in the order they're
    /// looked in: the one sharing its name; for a vehicle's high-detail model (adder_hi.yft), its own (adder+hi.ytd)
    /// and then the vehicle's; and for any fragment, the textures vehicles share (vehshare.ytd).
    /// </summary>
    public override IReadOnlyList<string> DictionaryNames(string name)
    {
        if (!IsDrawable(name))
            return [];
        string stem = Path.GetFileNameWithoutExtension(name);
        var names = new List<string>();
        bool fragment = name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase);
        if (fragment && stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase))
        {
            string vehicle = stem[..^3];
            names.Add(vehicle + "+hi.ytd");
            names.Add(vehicle + ".ytd");
        }
        else
            names.Add(stem + ".ytd");
        if (fragment)
            names.Add("vehshare.ytd");
        return names;
    }
}
