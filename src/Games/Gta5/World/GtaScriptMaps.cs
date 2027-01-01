using System.Numerics;
using CommonFury.Hashing;
using FiveFury.Assets;
using FiveFury.Ysc;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.World;

/// <summary>What a map only scripts load is of, when the game hasn't it on as it starts.</summary>
internal enum GtaMapGroup : byte
{
    /// <summary>A mission's, or another version of a place.</summary>
    Script,
    CayoPerico,
    NorthYankton,
}

/// <summary>A map only scripts load: the map over it, its middle, and the DLC pack it's from; null for one of the base game's.</summary>
internal readonly record struct GtaScriptMap(uint Parent, Vector3 Center, string? Pack);

/// <summary>
/// The maps only scripts load that the game has on as it starts: of each place that changes along the story, the version
/// it starts in, and for the online game its updates' too. Read from the script that sets them, by running its functions,
/// which are found by their text and their shape: every update of the game moves them.
/// </summary>
internal static class GtaScriptMaps
{
    private const string Archive = "platform:/levels/gta5/script/script_rel.rpf", Script = "building_controller.ysc";

    // A map named only by the function that gives each place's maps, and one only by the one for the online updates'.
    private const string PlaceMap = "TRV1_Trail_start", OnlineMap = "hei_carrier_int1";

    private const string CayoPericoPack = "mpheist4";

    // What the first gives of a place, in slots: whether it's maps that change there, and their names, as it starts (and
    // another beside it) and once it's been destroyed.
    private const int PlaceSize = 128, PlaceKind = 3, StartMap = 9, StartMapToo = 34, ChangedMap = 17;

    /// <summary>The DLC pack a file is from, by where it is in the game; null for one of the base game's.</summary>
    public static string? PackOf(string source)
    {
        string[] parts = source.Split('/', '\\');
        int packs = Array.FindIndex(parts, part => part.Equals("dlcpacks", StringComparison.OrdinalIgnoreCase) || part.Equals("dlc_patch", StringComparison.OrdinalIgnoreCase));
        return packs >= 0 && packs + 1 < parts.Length ? parts[packs + 1].ToLowerInvariant() : null;
    }

    /// <summary>The maps' hashes; null where the script can't be read, or isn't as it's known.</summary>
    public static HashSet<uint>? AtStart(GameFileSystem files, bool online)
    {
        GameMount? scripts = null;
        try
        {
            if (files.Resolve(Archive, GameFileType.Rpf).Value is not { } archive)
                return null;
            scripts = files.MountArchive(archive, "scripts:/", includeInAssetLookup: false);
            return scripts.Files.FirstOrDefault(file => file.VirtualPath.EndsWith("/" + Script, StringComparison.OrdinalIgnoreCase)) is { } file
                ? AtStart(Ysc.Read(file.ReadStandalone()), online) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
        {
            return null;
        }
        finally
        {
            if (scripts is not null)
                files.Unmount(scripts);
        }
    }

    internal static HashSet<uint>? AtStart(Ysc script, bool online)
    {
        if (Naming(script, PlaceMap, 2) is not { } places || Naming(script, OnlineMap, 0) is not { } updates || StartingStates(script) is not { } states
            || script.Instructions(places).FirstOrDefault(instruction => instruction.Opcode == YscOpcode.Switch) is not { Length: > 0 } cases)
            return null;
        var maps = new HashSet<uint>();
        var run = new YscInterpreter(script);
        foreach (int place in script.SwitchCases(cases).Select(item => item.Value))
        {
            long at = run.Allocate(PlaceSize);
            run.Run(places, at, place);
            if ((int)run.Read(at + PlaceKind * 8) != 1)
                continue;
            foreach (int slot in (online ? states.Online : states.Story).GetValueOrDefault(place) == 0 ? new[] { StartMap, StartMapToo } : [ChangedMap])
                if (run.ReadText(at + slot * 8) is { Length: > 0 } name)
                    maps.Add(Hash(name));
        }
        return !online || AddUpdates(script, updates, maps) ? maps : null;
    }

    /// <summary>
    /// The maps only scripts load that aren't there as the game starts, of all of them: neither on then (nor the LOD maps
    /// over one that is), nor there at some hours or in some weathers (<paramref name="timed"/>). Cayo Perico and North
    /// Yankton, which scripts bring whole, are told apart: around them there's more of theirs than of the maps that are
    /// always there. They're in the same place, one of a DLC pack and the other of the base game.
    /// </summary>
    /// <param name="scripted">Each map only scripts load.</param>
    /// <param name="placed">Everything any map places, and where.</param>
    public static Dictionary<uint, GtaMapGroup> Unused(IReadOnlySet<uint> start, IReadOnlyDictionary<uint, GtaScriptMap> scripted,
        IReadOnlyCollection<uint> timed, IEnumerable<(uint Map, Vector3 At)> placed)
    {
        const float Square = 1000;
        static (int, int) SquareOf(Vector3 at) => ((int)MathF.Floor(at.X / Square), (int)MathF.Floor(at.Y / Square));
        var unused = scripted.Keys.ToHashSet();
        unused.ExceptWith(timed);
        foreach (uint on in start)
            for (uint map = on; scripted.TryGetValue(map, out var item) && unused.Remove(map); map = item.Parent)
            {
            }
        // In each square, how many more things scripts bring than are always there; and the squares each map is in.
        var balance = new Dictionary<(int X, int Y), int>();
        var squares = new Dictionary<uint, Dictionary<(int X, int Y), int>>();
        foreach (var (map, at) in placed)
        {
            (int, int) square = SquareOf(at);
            bool byScript = scripted.ContainsKey(map);
            balance[square] = balance.GetValueOrDefault(square) + (byScript ? 1 : -1);
            if (!unused.Contains(map))
                continue;
            if (!squares.TryGetValue(map, out var within))
                squares[map] = within = [];
            within[square] = within.GetValueOrDefault(square) + 1;
        }
        bool Theirs((int X, int Y) square)
        {
            int around = 0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    around += balance.GetValueOrDefault((square.X + x, square.Y + y));
            return around > 0;
        }
        bool Apart(uint map) => squares.TryGetValue(map, out var within)
            ? within.Where(square => Theirs(square.Key)).Sum(square => square.Value) * 2 > within.Values.Sum() : Theirs(SquareOf(scripted[map].Center));
        return unused.ToDictionary(map => map, map => !Apart(map) ? GtaMapGroup.Script : scripted[map].Pack switch
        {
            null => GtaMapGroup.NorthYankton,
            CayoPericoPack => GtaMapGroup.CayoPerico,
            _ => GtaMapGroup.Script,
        });
    }

    /// <summary>
    /// Gives the LOD maps over the maps there only at some hours or in some weathers the times of those under them: the
    /// manifests list only the near ones.
    /// </summary>
    public static void ScheduleLods(Dictionary<uint, WorldMapSchedule> schedules, IReadOnlyDictionary<uint, GtaScriptMap> scripted)
    {
        var lods = new Dictionary<uint, WorldMapSchedule>();
        foreach (var (near, schedule) in schedules)
        {
            uint map = scripted.GetValueOrDefault(near).Parent;
            // No map has more LOD maps over it than there are levels.
            for (int level = 0; level < 4 && scripted.TryGetValue(map, out var item) && !schedules.ContainsKey(map); level++, map = item.Parent)
                lods[map] = lods.TryGetValue(map, out WorldMapSchedule? other) ? new(other.Hours | schedule.Hours,
                    other.Weathers is null || schedule.Weathers is null ? null : [.. other.Weathers.Union(schedule.Weathers)]) : schedule;
        }
        foreach (var (map, schedule) in lods)
            schedules[map] = schedule;
    }

    // The one function of so many parameters with this text.
    private static YscFunction? Naming(Ysc script, string text, int parameters)
    {
        YscFunction[] found = [.. script.Functions.Where(function => function.ParameterCount == parameters && script.TextIn(function).Contains(text))];
        return found.Length == 1 ? found[0] : null;
    }

    /// <summary>
    /// The places that don't start as the others do, and how each starts: what one function sets one by one, for the story
    /// and then for the online game, each in its own variables.
    /// </summary>
    private static (Dictionary<int, int> Story, Dictionary<int, int> Online)? StartingStates(Ysc script)
    {
        foreach (YscFunction function in script.Functions.Where(function => function is { ParameterCount: 0, ResultCount: 0 }))
        {
            YscInstruction[] code = [.. script.Instructions(function)];
            var sets = new List<((int Global, int Offset) Of, Dictionary<int, int> States)>();
            for (int i = 0; i + 3 < code.Length; i++)
            {
                // A state, a place, and the variable that has them all.
                if (!code[i].PushesInt || !code[i + 1].PushesInt || code[i + 2].Opcode is not (YscOpcode.Global16 or YscOpcode.Global24))
                    continue;
                int at = i + 3, offset = 0;
                while (code[at].Opcode is YscOpcode.Offset8 or YscOpcode.Offset16)
                    offset += code[at++].Value;
                if (code[at] is not { Opcode: YscOpcode.StoreArrayItem8, Value: 1 })
                    continue;
                var of = (code[i + 2].Value, offset);
                if (sets.Find(set => set.Of == of).States is not { } states)
                    sets.Add((of, states = []));
                states[code[i + 1].Value] = code[i].Value;
            }
            sets.RemoveAll(set => set.States.Values.All(state => state == 0));
            if (sets.Count == 2)
                return (sets[0].States, sets[1].States);
        }
        return null;
    }

    // What the online updates turn on and off, asked for a few times over as the script does while the game runs.
    private static bool AddUpdates(Ysc script, YscFunction updates, HashSet<uint> maps)
    {
        if (Natives(script, updates) is not var (isOn, turnOn, turnOff))
            return false;
        var run = new YscInterpreter(script, (interpreter, native, arguments, results) =>
        {
            if (native != isOn && native != turnOn && native != turnOff)
                return;
            uint map = Hash(interpreter.ReadText(arguments[0]));
            if (native == turnOn)
                maps.Add(map);
            else if (native == turnOff)
                maps.Remove(map);
            else
                results[0] = maps.Contains(map) ? 1 : 0;
        });
        // Whether the game is online is a variable another script sets, which a function gives as it is.
        foreach (int called in script.Instructions(updates).Where(instruction => instruction.Opcode == YscOpcode.Call).Select(instruction => instruction.Value).Distinct())
            if (script.Functions.FirstOrDefault(function => function.Offset == called) is { ParameterCount: 0, ResultCount: 1 } asks
                && script.Instructions(asks).ToArray() is [_, { Opcode: YscOpcode.LoadGlobal16 or YscOpcode.LoadGlobal24 } flag, { Opcode: YscOpcode.Leave }])
                run.Write(run.GlobalAddress(flag.Value), 1);
        for (int i = 0; i < 3; i++)
            run.Run(updates);
        return true;
    }

    /// <summary>
    /// The natives that say whether a map is on, turn it on and turn it off, known by how they're used, as their hashes
    /// change: a map is asked about by name, then turned on if it isn't, or off if it is.
    /// </summary>
    private static (ulong IsOn, ulong TurnOn, ulong TurnOff)? Natives(Ysc script, YscFunction function)
    {
        var used = new Dictionary<(ulong IsOn, ulong Turns, bool On), int>();
        int pushed = -1, named = -1;
        (ulong Native, int Name, bool Not) asked = default;
        foreach (YscInstruction instruction in script.Instructions(function))
        {
            switch (instruction.Opcode)
            {
                case YscOpcode.Text:
                    named = pushed;
                    break;
                case YscOpcode.CallNative when instruction is { Value2: 1, Value3: 1 } && named >= 0:
                    asked = (script.Natives[instruction.Value], named, false);
                    named = -1;
                    break;
                case YscOpcode.IntNot:
                    asked.Not = !asked.Not;
                    break;
                case YscOpcode.CallNative:
                    if (instruction is { Value2: 1, Value3: 0 } && named >= 0 && asked.Native != 0 && asked.Name == named)
                    {
                        var use = (asked.Native, script.Natives[instruction.Value], asked.Not);
                        used[use] = used.GetValueOrDefault(use) + 1;
                    }
                    (asked, named) = (default, -1);
                    break;
            }
            pushed = instruction.PushesInt ? instruction.Value : -1;
        }
        var on = used.Where(use => use.Key.On).OrderByDescending(use => use.Value).FirstOrDefault().Key;
        var off = used.Where(use => !use.Key.On).OrderByDescending(use => use.Value).FirstOrDefault().Key;
        return on.IsOn != 0 && on.IsOn == off.IsOn && on.Turns != off.Turns ? (on.IsOn, on.Turns, off.Turns) : null;
    }

    private static uint Hash(string name) => new Hash32(name.ToLowerInvariant()).Value;
}
