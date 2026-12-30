using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// GTA V's objects in folders, twice over. By what each is (<see cref="GtaObjectCategories"/>), whatever it's from, the
/// updates' among the rest: its group, its category and its kind. And by where it's from, as the YTYP that defines it
/// says: the game's own props, the missions', the interiors', by which one each is, the map's areas' and each update's,
/// by what's in them again. An object nothing's known of, a mod's say, goes in the last folder of both by its YTYP's name.
/// </summary>
internal static class GtaObjectFolders
{
    private const string Props = "Base game props", Interiors = "Interiors", Areas = "Map areas", Updates = "DLC", Others = "Other";

    // What those nothing's known of are filed under among those by what they are, where their folder is "Other" too.
    private const string Unknown = "?";

    // Each folder of those by source, its folders, and the YTYPs in each; by the file's name, or its start for one that
    // ends in a star.
    internal static readonly (string Folder, (string Name, string[] Files)[] Folders)[] Sources =
    [
        (Props, []),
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
        ["Signs"] = ("hh-sign", 0xF0A15E, new()
        {
            ["Road signs"] = "hh-sign", ["Shop signs and neon"] = "hh-neon", ["Billboards"] = "hh-billboard",
        }),
        ["Street"] = ("hh-street", 0xE8B86D, new()
        {
            ["Street and traffic lights"] = "hh-traffic-light", ["Poles and utility boxes"] = "hh-pole", ["Cables"] = "hh-cable",
            ["Fences and railings"] = "hh-fence", ["Barriers and cones"] = "hh-cone", ["Benches"] = "hh-bench", ["Bins"] = "hh-bin",
            ["Rubbish"] = "hh-rubbish", ["Kiosks and machines"] = "hh-vending",
        }),
        ["Nature"] = ("hh-nature", 0x9CCB86, new()
        {
            ["Trees"] = "hh-tree", ["Palms"] = "hh-palm", ["Bushes and hedges"] = "hh-bush", ["Grass and weeds"] = "hh-clutter",
            ["Flowers and plants"] = "hh-potted", ["Vines and crops"] = "hh-crops", ["Cacti"] = "hh-cactus", ["Rocks and cliffs"] = "hh-rocks",
            ["Water"] = "hh-water", ["Underwater"] = "hh-fish",
        }),
        ["Buildings"] = ("hh-buildings", 0x86B4E6, new()
        {
            ["Houses"] = "hh-houses", ["Tall buildings"] = "hh-tower", ["Shops and low buildings"] = "hh-shop", ["Warehouses and industry"] = "hh-factory",
            ["Sheds and trailers"] = "hh-barn", ["Towers and structures"] = "hh-mast",
        }),
        ["Building parts"] = ("puzzle", 0x8FA8D8, new()
        {
            ["Walls"] = "brick-wall", ["Windows and glass"] = "hh-window", ["Doors and gates"] = "hh-door", ["Stairs and ladders"] = "hh-stairs",
            ["Roofs and canopies"] = "hh-roof", ["Pipes, vents and air con"] = "hh-air-con", ["Beams and supports"] = "hh-beam",
            ["Tarps and cloth"] = "hh-cloth", ["Trims and details"] = "hh-fittings",
        }),
        ["Roads and ground"] = ("hh-road", 0xB8AE9C, new()
        {
            ["Roads"] = "hh-road", ["Pavements and floors"] = "hh-tiles", ["Land"] = "mountain", ["Bridges"] = "hh-bridge", ["Tunnels"] = "hh-tunnel",
            ["Railways"] = "hh-rails", ["Piers and docks"] = "hh-anchor",
        }),
        ["Rooms"] = ("hh-room", 0xC4A6DE, new()
        {
            ["Room shells"] = "hh-room", ["Ceilings"] = "hh-ceiling", ["Room contents"] = "boxes",
        }),
        ["Furniture"] = ("hh-armchair", 0xC9A184, new()
        {
            ["Chairs and stools"] = "hh-office-chair", ["Sofas and armchairs"] = "hh-sofa", ["Tables and desks"] = "hh-table", ["Beds"] = "hh-bed",
            ["Shelves and cabinets"] = "hh-shelves", ["Indoor lights"] = "hh-lamp", ["Rugs and curtains"] = "hh-curtain", ["Kitchen"] = "hh-kitchen",
            ["Bathroom"] = "hh-bath",
        }),
        ["Decoration"] = ("hh-vase", 0xE58FB4, new()
        {
            ["Pictures and posters"] = "image", ["Ornaments and statues"] = "hh-trophy", ["Flags and banners"] = "hh-flag",
            ["Christmas and Halloween"] = "hh-snow", ["Toys and figures"] = "hh-bear",
        }),
        ["Electronics"] = ("hh-tv", 0x7FCFD8, new()
        {
            ["Screens"] = "monitor", ["Computers"] = "hh-laptop", ["Audio"] = "hh-music", ["Phones and cameras"] = "hh-phone", ["Control panels"] = "gauge",
        }),
        ["Food and drink"] = ("hh-burger", 0xE79A8B, new()
        {
            ["Food"] = "hh-apple", ["Drinks"] = "hh-cocktail", ["Plates and cookware"] = "hh-plate",
        }),
        ["Things"] = ("package", 0xD9C27A, new()
        {
            ["Boxes and crates"] = "hh-crate", ["Barrels and canisters"] = "hh-barrel", ["Containers and trolleys"] = "hh-container", ["Clothes"] = "hh-shirt",
            ["Bags and luggage"] = "hh-bag", ["Books and papers"] = "library", ["Money and valuables"] = "hh-coins", ["Medical and lab"] = "hh-cross",
            ["Drugs and smoking"] = "hh-leaf", ["Household bits"] = "hh-bucket", ["Bodies and animals"] = "hh-skull",
        }),
        ["Tools and machines"] = ("hh-cog", 0xA9B4C6, new()
        {
            ["Tools"] = "hh-spanner", ["Machinery"] = "hh-cog", ["Weapons and ammo"] = "hh-target",
        }),
        ["Vehicles"] = ("car-front", 0x8FD0A8, new()
        {
            ["Cars and trucks"] = "hh-car", ["Vehicle parts and tyres"] = "hh-wheel", ["Boats and ships"] = "hh-boat", ["Aircraft"] = "hh-plane",
            ["Trains and carriages"] = "hh-train",
        }),
        ["Leisure"] = ("hh-ball", 0xEFA36F, new()
        {
            ["Sports and fitness"] = "hh-dumbbell", ["Arcade and casino"] = "hh-arcade", ["Race and stunt tracks"] = "hh-ramp",
            ["Fairground and beach"] = "hh-umbrella", ["Musical instruments"] = "hh-guitar",
        }),
        ["Map helpers"] = ("layers", 0x9A9CB4, new()
        {
            ["Distance models"] = "hh-low-detail", ["Shadows and stand-ins"] = "hh-shadows", ["Decals and overlays"] = "layers",
            ["Light overlays"] = "lightbulb", ["Clouds and effects"] = "hh-cloud",
        }),
        [Props] = ("globe", 0xC9B98A, new()),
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

    // A kind that's what's left of its category.
    private const string Rest = "Other ";

    /// <summary>The icon of each kind of object, by its name: the same one wherever two categories have it.</summary>
    internal static Dictionary<string, string> KindIcons()
    {
        using Stream file = typeof(GtaObjectFolders).Assembly.GetManifestResourceStream("HikariHopper.object-kind-icons.txt")!;
        using var reader = new StreamReader(file);
        var icons = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
            if (line.Split('=') is [var kind, var icon])
                icons.Add(kind, icon);
        return icons;
    }

    /// <summary>The other words the folders by what objects are go by, by their names.</summary>
    internal static Dictionary<string, string[]> OtherWords()
    {
        using Stream file = typeof(GtaObjectFolders).Assembly.GetManifestResourceStream("HikariHopper.object-words.txt")!;
        using var reader = new StreamReader(file);
        var words = new Dictionary<string, string[]>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
            if (line.Split('=') is [var name, var others])
                words.Add(name, [.. others.Split(',').Select(other => string.Join(' ', WorldObjectSearch.Words(other)))]);
        return words;
    }

    private static readonly Dictionary<string, (string Folder, string Name)> ByFile = Named(whole: true);

    private static readonly (string Start, (string Folder, string Name) Place)[] ByStart = [.. Named(whole: false).Select(entry => (entry.Key, entry.Value))];

    private static Dictionary<string, (string Folder, string Name)> Named(bool whole) => (from folder in Sources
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
        // An update's own: its pack, but the ones that patch the game's files, which are read as those.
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
        // But for what any of them is furnished with.
        if (parts is ["interiors", not "int_props", ..])
            return (Interiors, file);
        if (parts is ["_prologue", ..])
            return (Areas, "North Yankton");
        if (parts is ["_citye" or "_cityw" or "_hills", var area, ..])
            return (Areas, AreaNames.GetValueOrDefault(area) ?? "Shared pieces");
        return (Others, file);
    }

    /// <summary>The objects, given by name, in their folders: those by what they are, then those by where they're from. The empty ones are left out.</summary>
    public static IReadOnlyList<WorldObjectFolder> Of(IReadOnlyList<WorldObject> objects)
    {
        GtaObjectCategories categories = GtaObjectCategories.Read();
        var places = new Dictionary<string, (string Folder, string Name)>(StringComparer.Ordinal);
        var filed = new Dictionary<string, Dictionary<string, List<WorldObject>>>(StringComparer.Ordinal);
        // Each folder's whole, in the order given: by name.
        var wholes = new Dictionary<string, List<WorldObject>>(StringComparer.Ordinal);
        void File((string Folder, string Name) place, WorldObject item)
        {
            if (!filed.TryGetValue(place.Folder, out var inside))
            {
                filed[place.Folder] = inside = new(StringComparer.Ordinal);
                wholes[place.Folder] = [];
            }
            wholes[place.Folder].Add(item);
            if (!inside.TryGetValue(place.Name, out List<WorldObject>? found))
                inside[place.Name] = found = [];
            found.Add(item);
        }
        foreach (WorldObject item in objects)
        {
            if (!places.TryGetValue(item.Source, out var place))
                places[item.Source] = place = Place(item.Source);
            int? category = categories.Of(item.Hash)?.Category;
            if (category is { } known)
            {
                (string group, string name, _) = categories.Names[known];
                File((group, name), item);
                if (place.Folder == Others)
                    place = (Props, group);
            }
            else
            {
                File((Unknown, Path.GetFileNameWithoutExtension(item.Source)), item);
            }
            File(place, item);
        }

        string[] order = [.. categories.Names.Select(name => name.Group).Distinct()];
        static WorldObjectFolder Looking(string name, IReadOnlyList<WorldObject> inside, bool bySource) =>
            new(name, [], inside) { Icon = Looks[name].Icon, Colour = Looks[name].Colour, BySource = bySource };
        // An update's or an area's objects by what they are: the groups alone, as a category of each would have few.
        // None if they're all of one, which would only say the same again.
        IReadOnlyList<WorldObjectFolder> Grouped(List<WorldObject> inside)
        {
            var found = inside.ToLookup(item => categories.Of(item.Hash) is { } known ? categories.Names[known.Category].Group : Others);
            return found.Count < 2 ? [] : [.. found.OrderBy(group => Array.IndexOf(order, group.Key) is >= 0 and var at ? at : int.MaxValue)
                .Select(group => Looking(group.Key, [.. group], true))];
        }

        var folders = new List<WorldObjectFolder>();
        Dictionary<string, string> kindIcons = KindIcons();
        Dictionary<string, string[]> words = OtherWords();
        // A category's kinds, each in its own icon; what's left of it, in that of all that's left over.
        void AddGroup(string group)
        {
            if (!filed.TryGetValue(group, out var found))
                return;
            var (icon, colour, icons) = Looks[group];
            var inside = new List<WorldObjectFolder>();
            foreach (var (_, name, kinds) in categories.Names.Where(name => name.Group == group && found.ContainsKey(name.Name)))
            {
                WorldObjectFolder Made(string called, IReadOnlyList<WorldObjectFolder> of, IReadOnlyList<WorldObject> items, string icon, params string[] more) => new(called, of, items) { Icon = icon, Colour = colour, Words = [.. words.GetValueOrDefault(called, []), .. more] };
                List<WorldObject> own = found[name];
                WorldObjectFolder[] split = kinds.Length == 0 ? [] : [.. own.GroupBy(item => categories.Of(item.Hash)!.Value.Kind).OrderBy(kind => kind.Key)
                    .Select(kind => (Name: kinds[kind.Key], Items: kind))
                    .Select(kind => Made(kind.Name, [], [.. kind.Items], kindIcons.GetValueOrDefault(kind.Name) ?? (kind.Name.StartsWith(Rest, StringComparison.Ordinal) ? Looks[Others].Icon : icons[name])))];
                // With one kind alone, it's that one it's found by.
                inside.Add(split.Length == 1 ? Made(name, [], own, icons[name], [split[0].Name.ToLowerInvariant(), .. split[0].Words]) : Made(name, split, own, icons[name]));
            }
            folders.Add(new WorldObjectFolder(group, inside, wholes[group]) { Icon = icon, Colour = colour, Words = words.GetValueOrDefault(group, []) });
        }
        void AddSource(string folder, string[] names, string? key = null)
        {
            if (!filed.TryGetValue(key ?? folder, out var found))
                return;
            bool bySource = key is null;
            var (icon, colour, icons) = Looks[folder];
            // In the order given; those it doesn't have after, the updates as they came out and the rest by name.
            WorldObjectFolder[] inside = folder == Props ? [.. order.Where(found.ContainsKey).Select(group => Looking(group, found[group], bySource))]
                : [.. found.OrderBy(entry => Array.IndexOf(names, entry.Key) is >= 0 and var at ? at : int.MaxValue)
                .ThenBy(entry => folder == Updates ? GtaDlcLevels.OrderOf(entry.Key) : 0)
                .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new WorldObjectFolder(entry.Key, folder is Areas or Updates ? Grouped(entry.Value) : [], entry.Value)
                {
                    Icon = icons.GetValueOrDefault(entry.Key, icon), Colour = colour, BySource = bySource,
                })];
            folders.Add(new WorldObjectFolder(folder, inside, wholes[key ?? folder]) { Icon = icon, Colour = colour, BySource = bySource, Updates = folder == Updates });
        }
        foreach (string group in order)
            AddGroup(group);
        AddSource(Others, [], Unknown);
        foreach (var (folder, inside) in Sources)
            AddSource(folder, [.. inside.Select(entry => entry.Name)]);
        return folders;
    }
}
