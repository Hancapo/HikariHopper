using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// GTA V's objects in folders by the YTYP that defines each. The game's own props are filed by what they're for already
/// (props/roadside/v_signs), so its folders are those, in plain words; then the interiors, by which one each is, the map's
/// areas, and each update's. A YTYP none of these know, a mod's say, goes in the last folder by its file's name.
/// </summary>
internal static class GtaObjectFolders
{
    private const string Interiors = "Interiors", Areas = "Map areas", Updates = "DLC", Others = "Other";

    // Each folder's folders, and the YTYPs in each; by the file's name, or its start for one that ends in a star.
    internal static readonly (string Folder, (string Name, string[] Files)[] Folders)[] Props =
    [
        ("Street",
        [
            ("Signs", ["v_signs"]), ("Lights", ["v_traffic_lights"]), ("Fences", ["v_fences", "v_fences_2"]), ("Seating", ["v_seating_tables"]),
            ("Bins", ["v_bins"]), ("Crates", ["v_storage"]), ("Construction", ["v_construction"]), ("Utility", ["v_utility"]), ("Rubbish", ["v_rubbish"]),
        ]),
        ("Nature",
        [
            ("Trees", ["v_trees"]), ("Palms", ["v_palm", "v_fanpalm"]), ("Bushes", ["v_bush"]), ("Cacti", ["v_cacti"]), ("Wild plants", ["v_ext_veg"]),
            ("Potted plants", ["v_potted"]), ("Crops and coral", ["v_crops"]), ("Rocks", ["v_rocks"]), ("Snow", ["v_snow"]),
            ("Ground clutter", ["v_proc1", "v_proc2", "v_proc3", "procobj"]),
        ]),
        ("Home",
        [
            ("Kitchen", ["v_kitchen"]), ("Bathroom", ["v_bathroom"]), ("Sofas", ["v_seating"]), ("Electronics", ["v_electrical"]), ("Garden", ["v_garden"]),
        ]),
        ("Shops", [("Food", ["v_fastfood"]), ("Bar", ["v_bar"]), ("Office", ["v_office"]), ("Garage", ["v_garage"])]),
        ("Leisure", [("Sports", ["v_sports"]), ("Arcade and vending", ["v_coin_op"])]),
        ("Industry", [("Airport", ["v_airport"]), ("Factory", ["v_industrial"]), ("Docks and rail", ["v_industrial_2"]), ("Farm", ["v_farm"])]),
        ("Buildings", [("Rooftops", ["v_rooftop"]), ("Doors", ["v_lev_doors"]), ("Houses", ["building_xrefs"])]),
        ("Furniture",
        [
            ("Homes", ["int_residential"]), ("Offices", ["int_corporate"]), ("Shops", ["int_retail"]), ("Hospital", ["int_medical"]), ("Clubs", ["int_club"]),
            ("Industrial", ["int_industrial"]), ("Services", ["int_services"]), ("Doors and fittings", ["int_lev_des"]), ("Light rigs", ["int_light_rig"]),
        ]),
        ("Missions",
        [
            ("Mission props", ["lev_des", "p_v_lev_des_skin", "v_prop_patch"]), ("Minigames", ["v_minigame"]), ("Set pieces", ["v_set_pieces"]),
            ("Cutscenes", ["cutsobjects", "ped_props"]), ("Destruction", ["des_*"]), ("Clouds and effects", ["v_clouds", "vfx_reference"]),
        ]),
        (Interiors,
        [
            ("24/7", ["v_int_66"]), ("Ammu-Nation", ["v_int_7", "v_int_22"]), ("Apartments", ["v_int_16"]), ("Bahama Mamas", ["v_int_4"]), ("Barber shop", ["v_int_38"]),
            ("Binco", ["v_int_51"]), ("Blaine County Savings", ["v_int_41"]), ("Chop shop", ["v_int_45"]), ("Cinema", ["v_int_50"]),
            ("Cluckin’ Bell factory", ["v_int_34"]), ("Comedy club", ["v_int_21"]), ("Coroner’s office", ["v_int_2"]), ("Docks control room", ["v_int_59"]),
            ("Dr. Friedlander’s office", ["v_int_65"]), ("Epsilon", ["v_int_27"]), ("FIB lobby", ["v_int_48"]), ("FIB offices", ["v_int_73", "v_int_74"]),
            ("Fire station", ["v_int_1"]), ("Fleeca and liquor store", ["v_int_10"]), ("Floyd’s apartment", ["v_int_61"]), ("Foundry", ["v_int_29"]),
            ("Franklin’s aunt’s house", ["v_int_57"]), ("Franklin’s house", ["v_int_24"]), ("Garages", ["v_int_72"]), ("Garment factory", ["v_int_35"]),
            ("Hairdresser", ["v_int_37"]), ("Hangar", ["v_int_60"]), ("Hospital", ["v_int_40"]), ("Humane Labs", ["v_int_28"]), ("IAA office", ["v_int_33"]),
            ("Janitor’s apartment", ["v_int_3"]), ("Lester’s house", ["v_int_54"]), ("Lifeinvader", ["v_int_9"]), ("Lock-up", ["v_int_71"]),
            ("Los Santos Customs", ["v_int_46"]), ("LTD petrol station", ["v_int_68"]), ("Madrazo’s ranch", ["v_int_56"]), ("Maze Bank Arena", ["v_int_62"]),
            ("Meth lab", ["v_int_39"]), ("Metro", ["v_int_metro_*", "v_metro_*"]), ("Michael’s house", ["v_int_44"]), ("Motel room", ["v_int_49"]),
            ("Mugshot room", ["v_int_mugshot"]), ("O’Neil farmhouse", ["v_int_8"]), ("Pacific Standard", ["v_int_5"]), ("Police station", ["v_int_20"]),
            ("Ponsonbys", ["v_int_53"]), ("Premium Deluxe Motorsport", ["v_int_15"]), ("Recycling plant", ["v_int_13"]), ("Sheriff’s offices", ["v_int_47"]),
            ("Slaughterhouse", ["v_int_11"]), ("Solomon’s office", ["v_int_58"]), ("Suburban", ["v_int_52"]), ("Tattoo parlour", ["v_int_36"]),
            ("Tequi-la-la", ["v_int_64"]), ("Torture warehouse", ["v_int_55"]), ("Trevor’s trailer", ["v_int_26"]),
            ("Tunnels", ["v_int_31", "v_int_31a", "v_int_31b", "v_tunnels_*"]), ("Union Depository", ["v_int_63"]),
            ("Vangelico", ["v_int_23"]), ("Vanilla Unicorn", ["v_int_19"]), ("Yellow Jack", ["v_int_32"]), ("Zancudo tower", ["v_int_25"]),
        ]),
        (Areas, []),
        (Updates, []),
        (Others, []),
    ];

    // Each folder's icon and its colour, which those in it have too, and theirs; one with none of its own (an interior, an
    // area, an update) has its folder's.
    internal static readonly Dictionary<string, (string Icon, uint Colour, Dictionary<string, string> Inside)> Looks = new(StringComparer.Ordinal)
    {
        ["Street"] = ("hh-street", 0xE8B86D, new()
        {
            ["Signs"] = "hh-sign", ["Lights"] = "hh-traffic-light", ["Fences"] = "hh-fence", ["Seating"] = "hh-bench", ["Bins"] = "hh-bin",
            ["Crates"] = "hh-crate", ["Construction"] = "hh-cone", ["Utility"] = "hh-pole", ["Rubbish"] = "hh-rubbish",
        }),
        ["Nature"] = ("hh-nature", 0x9CCB86, new()
        {
            ["Trees"] = "hh-tree", ["Palms"] = "hh-palm", ["Bushes"] = "hh-bush", ["Cacti"] = "hh-cactus", ["Wild plants"] = "hh-plant",
            ["Potted plants"] = "hh-potted", ["Crops and coral"] = "hh-crops", ["Rocks"] = "hh-rocks", ["Snow"] = "hh-snow",
            ["Ground clutter"] = "hh-clutter",
        }),
        ["Home"] = ("hh-home", 0xE79A8B, new()
        {
            ["Kitchen"] = "hh-kitchen", ["Bathroom"] = "hh-bath", ["Sofas"] = "hh-sofa", ["Electronics"] = "hh-tv", ["Garden"] = "hh-watering-can",
        }),
        ["Shops"] = ("hh-shop", 0xE58FB4, new()
        {
            ["Food"] = "hh-burger", ["Bar"] = "hh-cocktail", ["Office"] = "hh-briefcase", ["Garage"] = "hh-garage",
        }),
        ["Leisure"] = ("hh-ball", 0xF0A15E, new()
        {
            ["Sports"] = "hh-dumbbell", ["Arcade and vending"] = "hh-arcade",
        }),
        ["Industry"] = ("hh-factory", 0xA9B4C6, new()
        {
            ["Airport"] = "hh-plane", ["Factory"] = "hh-cog", ["Docks and rail"] = "hh-anchor", ["Farm"] = "hh-barn",
        }),
        ["Buildings"] = ("hh-buildings", 0x86B4E6, new()
        {
            ["Rooftops"] = "hh-air-con", ["Doors"] = "hh-door", ["Houses"] = "hh-houses",
        }),
        ["Furniture"] = ("hh-armchair", 0xC9A184, new()
        {
            ["Homes"] = "hh-home", ["Offices"] = "hh-office-chair", ["Shops"] = "hh-bag", ["Hospital"] = "hh-cross", ["Clubs"] = "hh-music",
            ["Industrial"] = "hh-spanner", ["Services"] = "hh-badge", ["Doors and fittings"] = "hh-fittings", ["Light rigs"] = "hh-light-rig",
        }),
        ["Missions"] = ("hh-target", 0xE57F7F, new()
        {
            ["Mission props"] = "hh-flag", ["Minigames"] = "hh-gamepad", ["Set pieces"] = "hh-stage", ["Cutscenes"] = "hh-clapper",
            ["Destruction"] = "hh-blast", ["Clouds and effects"] = "hh-cloud",
        }),
        [Interiors] = ("hh-mlo", 0xB59BE8, new()),
        [Areas] = ("hh-map", 0x6FC7B8, new()),
        [Updates] = ("hh-dlc", 0x7FC4E8, new()),
        [Others] = ("hh-other", 0xA8AABF, new()),
    };

    // The map's areas, by their folder under _citye, _cityw and _hills.
    private static readonly Dictionary<string, string> AreaNames = new(StringComparer.Ordinal)
    {
        ["airport_01"] = "Airport", ["beverly_01"] = "Rockford Hills", ["cityhills_01"] = "Tongva Hills", ["cityhills_02"] = "Vinewood Hills",
        ["cityhills_03"] = "Tataviam Mountains", ["country_01"] = "Paleto Bay and Chiliad", ["country_02"] = "Grapeseed", ["country_03"] = "Fort Zancudo",
        ["country_04"] = "Sandy Shores", ["country_05"] = "Davis Quartz", ["country_06"] = "Harmony", ["downtown_01"] = "Downtown",
        ["hollywood_01"] = "Vinewood", ["indust_01"] = "Cypress Flats", ["indust_02"] = "La Mesa", ["koreatown_01"] = "Little Seoul",
        ["port_01"] = "Port", ["sanpedro_01"] = "La Puerta", ["santamon_01"] = "Del Perro", ["scentral_01"] = "South Los Santos",
        ["sunset"] = "Burton", ["venice_01"] = "Vespucci",
    };

    private static readonly Dictionary<string, (string Folder, string Name)> ByFile = Named(whole: true);

    private static readonly (string Start, (string Folder, string Name) Place)[] ByStart = [.. Named(whole: false).Select(entry => (entry.Key, entry.Value))];

    private static Dictionary<string, (string Folder, string Name)> Named(bool whole) => (from folder in Props
        from inside in folder.Folders
        from file in inside.Files
        where file.EndsWith('*') != whole
        select (File: file.TrimEnd('*'), Place: (folder.Folder, inside.Name))).ToDictionary(entry => entry.File, entry => entry.Place, StringComparer.Ordinal);

    /// <summary>Where the objects of a YTYP go, by its path as the game mounts it ("platform:/levels/gta5/props/roadside/v_signs.rpf/v_signs.ytyp").</summary>
    internal static (string Folder, string Name) Place(string source)
    {
        string path = source.ToLowerInvariant(), file = Path.GetFileNameWithoutExtension(path);
        int colon = path.IndexOf(':');
        string pack = colon < 0 ? "" : path[..colon];
        // An update's own, whatever it is for: its pack, but the ones that patch the game's files, which are read as those.
        if (pack.StartsWith("dlc", StringComparison.Ordinal))
        {
            string folder = pack["dlc".Length..].TrimStart('_');
            if (!folder.StartsWith("patch", StringComparison.Ordinal))
                return (Updates, GtaDlcLevels.NameOf(folder));
        }
        if (ByFile.TryGetValue(file, out var place))
            return place;
        foreach ((string start, (string Folder, string Name) named) in ByStart)
            if (file.StartsWith(start, StringComparison.Ordinal))
                return named;
        if (file.StartsWith("icons", StringComparison.Ordinal))
            return (Updates, "Icons");
        const string Levels = "levels/gta5/";
        int level = path.IndexOf(Levels, StringComparison.Ordinal);
        string[] parts = level < 0 ? [] : path[(level + Levels.Length)..].Split('/');
        if (parts is ["interiors", ..])
            return (Interiors, file);
        if (parts is ["_prologue", ..])
            return (Areas, "North Yankton");
        if (parts is ["_citye" or "_cityw" or "_hills", var area, ..])
            return (Areas, AreaNames.GetValueOrDefault(area) ?? "Shared pieces");
        return (Others, file);
    }

    /// <summary>The objects, given by name, in their folders; those with none are left out.</summary>
    public static IReadOnlyList<WorldObjectFolder> Of(IReadOnlyList<WorldObject> objects)
    {
        var places = new Dictionary<string, (string Folder, string Name)>(StringComparer.Ordinal);
        var found = new Dictionary<(string Folder, string Name), List<WorldObject>>();
        var all = new Dictionary<string, List<WorldObject>>(StringComparer.Ordinal);
        foreach (WorldObject item in objects)
        {
            if (!places.TryGetValue(item.Source, out var place))
                places[item.Source] = place = Place(item.Source);
            if (!found.TryGetValue(place, out List<WorldObject>? inside))
                found[place] = inside = [];
            inside.Add(item);
            if (!all.TryGetValue(place.Folder, out List<WorldObject>? whole))
                all[place.Folder] = whole = [];
            whole.Add(item);
        }
        var folders = new List<WorldObjectFolder>();
        foreach (var (folder, order) in Props)
        {
            string[] names = [.. order.Select(entry => entry.Name)];
            var (icon, colour, icons) = Looks[folder];
            // In the order above; those it doesn't have after, the updates as they came out and the rest by name.
            WorldObjectFolder[] inside = [.. found.Where(entry => entry.Key.Folder == folder)
                .OrderBy(entry => Array.IndexOf(names, entry.Key.Name) is >= 0 and var at ? at : int.MaxValue)
                .ThenBy(entry => folder == Updates ? GtaDlcLevels.OrderOf(entry.Key.Name) : 0)
                .ThenBy(entry => entry.Key.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new WorldObjectFolder(entry.Key.Name, [], entry.Value) { Icon = icons.GetValueOrDefault(entry.Key.Name, icon), Colour = colour })];
            if (inside.Length > 0)
                folders.Add(new WorldObjectFolder(folder, inside, all[folder]) { Icon = icon, Colour = colour });
        }
        return folders;
    }
}
