using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using FiveFury.Cryptography;
using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Gta5;

namespace HikariHopper.Tests;

/// <summary>GTA V's world index, made from a real Legacy installation (<see cref="TestGames"/>); skipped without one.</summary>
// The cache folder is process-wide, as in the explorer's tests.
[Collection(ExplorerCollection.Name)]
public sealed class GtaWorldIndexTests : IDisposable
{
    private readonly string previousCache = AppCache.Folder;
    private readonly string scratch = Directory.CreateTempSubdirectory("hh-gta-world-").FullName;

    public GtaWorldIndexTests() => AppCache.Folder = Path.Combine(scratch, "cache");

    public void Dispose()
    {
        AppCache.Folder = previousCache;
        try
        {
            Directory.Delete(scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void An_update_s_maps_replace_the_ones_they_have_again()
    {
        string root = TestGames.Legacy();
        string executable = Path.Combine(root, File.Exists(Path.Combine(root, "GTA5.exe")) ? "GTA5.exe" : "GTA5_Enhanced.exe");
        GtaWorldIndex index = GtaWorldIndex.Build(root, new Rpf7Keys(GameKeys.Load(executable)), WorldDlcLevel.All, _ => { }, CancellationToken.None);
        try
        {
            if (index.Game.ReplacedMaps.Count == 0)
                Assert.Skip("The game has no online updates installed.");
            // Everything around the police station is there once. What only scripts load is still in the index.
            WorldLodNode[] downtown = [.. index.Lod.Nodes.Where(node => node.Instances.Count == 0 && Vector3.Distance(node.Center, new Vector3(440, -980, 30)) < 150)];
            int doubled = downtown.GroupBy(node => (node.Asset, Vector3.Round(node.Center * 8))).Sum(same => same.Count() - 1);
            Assert.True(downtown.Length > 1000 && doubled < downtown.Length / 100, $"{doubled} of {downtown.Length} placed twice");
            Assert.Contains(index.Lod.Nodes, node => index.NameOf(node.Id.Map) == "farmint");
            // A map the game has no more is known with the update's in its place; the others are in their own.
            uint replaced = new CommonFury.Hashing.Hash32("ch1_01_grass_2").Value;
            Assert.Empty(index.Lod.OfMap(replaced));
            Assert.Equal("hei_ch1_01_grass_2", index.NameOf(index.InPlaceOf(replaced)));
            Assert.Contains(index.Lod.OfMap(index.InPlaceOf(replaced)), node => node.Grass is not null);
            Assert.All(new[] { "hei_ch1_01_grass_2", "sm_26_grass_0", "farmint" }, name => Assert.Equal(new CommonFury.Hashing.Hash32(name).Value, index.InPlaceOf(new CommonFury.Hashing.Hash32(name).Value)));
            // The newest update's LOD lights, in place of the base game's.
            int lights = LodLights();
            Assert.True(lights > 50_000, $"{lights} LOD lights");
            // The maps its manifests give hours or weathers: a market hut open by day and shut by night, and the airport's
            // in the rain.
            Assert.Equal((false, true, true), Gone(12, null));
            Assert.Equal((true, false, true), Gone(0, null));
            Assert.Equal((false, true, false), Gone(12, "RAIN"));
            // A LOD map's with the maps under it.
            Assert.Equal((false, true), Lods(12));
            Assert.Equal((true, false), Lods(0));
            // Of what only scripts load, what's on as the online game starts: O'Neil's farm whole and not burnt, no office in
            // the Maze Bank, the hills' mansions as they were. Neither are Cayo Perico nor North Yankton.
            Assert.All(new[] { "farm", "farm_lod", "farmint_cap", "apa_ch2_04_mansion_original" }, name => Assert.False(Off(name), name));
            Assert.All(new[] { "farm_burnt", "farm_burnt_lod", "farmint", "ex_dt1_11_office_01a", "h4_islandx_mansion", "h4_beach_lod", "island_lodlights", "prologue01", "prologue_lodlights" }, name => Assert.True(Off(name), name));
            // Each group asked for is there, and no other.
            Assert.Equal(["Show Script Maps", "Show Cayo Perico", "Show North Yankton"], index.MapGroups.Select(group => group.Name));
            index.ShowMaps(["cayoPerico"]);
            Assert.Equal(lights + 793, LodLights());
            Assert.Equal([true, false, false, true], new[] { "farm_burnt", "h4_islandx_mansion", "island_lodlights", "prologue01" }.Select(Off));
            // North Yankton's lights are on the update's list of the maps it replaces, which doesn't go for a script's.
            index.ShowMaps(["northYankton"]);
            Assert.Equal(lights + 230, LodLights());
            index.ShowMaps(["scripts", "northYankton"]);
            Assert.True(LodLights() > lights + 230 + 500);
            Assert.Equal([false, true, false], new[] { "farm_burnt", "h4_islandx_mansion", "prologue01" }.Select(Off));
            index.ShowMaps([]);
            Assert.True(Off("prologue01"));
            Assert.Equal(lights, LodLights());
            int LodLights() => index.LoadCoronas()!.LodLights.Count;
            bool Off(string name) => index.ClosedMaps(12, null).Contains(new CommonFury.Hashing.Hash32(name).Value);
            (bool Day, bool Night) Lods(int hour)
            {
                IReadOnlySet<uint> closed = index.ClosedMaps(hour, null);
                return (closed.Contains(new CommonFury.Hashing.Hash32("vb_29_day_lod").Value), closed.Contains(new CommonFury.Hashing.Hash32("vb_29_night_lod").Value));
            }
            (bool Open, bool Shut, bool Rain) Gone(int hour, string? weather)
            {
                IReadOnlySet<uint> closed = index.ClosedMaps(hour, weather);
                bool Has(string name) => closed.Contains(new CommonFury.Hashing.Hash32(name).Value);
                return (Has("hut05_open"), Has("hut05_closed"), Has("ap1_04_rain"));
            }
        }
        finally
        {
            index.Game.Dispose();
        }
    }

    [Fact]
    public async Task The_base_game_s_maps_are_placed_around_Legion_Square_their_files_found_and_cached()
    {
        string root = TestGames.Legacy();
        // HIKARI_TEST_LEGACY may name an Enhanced folder: its index is made the same way.
        string executable = Path.Combine(root, File.Exists(Path.Combine(root, "GTA5.exe")) ? "GTA5.exe" : "GTA5_Enhanced.exe");
        var keys = new Rpf7Keys(GameKeys.Load(executable));
        var made = Stopwatch.StartNew();
        GtaWorldIndex index = GtaWorldIndex.Build(root, keys, WorldDlcLevel.Base, _ => { }, CancellationToken.None);
        made.Stop();
        try
        {
            Assert.True(index.MapCount > 1000, $"{index.MapCount} maps");
            Assert.True(index.Lod.Nodes.Count > 100_000, $"{index.Lod.Nodes.Count} placements");
            // Legion Square's landmark has the city around it, at every level of detail.
            WorldLandmark landmark = GameCatalog.Games.Single(game => game.Id == Gta5Game.Id).Landmark!;
            WorldLodNode[] near = [.. index.Lod.Nodes.Where(node => Vector2.Distance(new(node.Center.X, node.Center.Y), new(landmark.Eye.X, landmark.Eye.Y)) < 150)];
            Assert.True(near.Length > 200, $"{near.Length} placements near Legion Square");
            Assert.Contains(near, node => node.Parent is not null);
            // The grass of the largest grass maps, such as ch3_06_grass_0 (about 226,000 plants over its batches), is
            // placed too: their maps used to fail to read.
            uint grassMap = new CommonFury.Hashing.Hash32("ch3_06_grass_0").Value;
            WorldLodNode[] largeGrass = [.. index.Lod.Nodes.Where(node => node.Id.Map == grassMap && node.Grass is not null)];
            Assert.NotEmpty(largeGrass);
            Assert.True(largeGrass.Sum(node => node.Grass!.InstanceCount) > 200_000, $"{largeGrass.Sum(node => node.Grass!.InstanceCount)} plants");
            // A placement's model and map are among the game's files.
            WorldLodNode placed = near.First(node => node.Asset.Extension == 2);
            Assert.NotNull(index.Locate(placed.Asset.Hash, placed.Asset.Extension));
            Assert.EndsWith(".ymap", index.Locate(placed.Id.Map, 73)!.Name);
            Assert.DoesNotContain("0x", index.NameOf(placed.Id.Map));
            // Its props take their ambient scales from where they stand: outdoors, no artificial ambient; the buildings
            // whose archetypes don't take them keep all of theirs.
            WorldLodNode[] props = [.. near.Where(node => (node.ArchetypeFlags & (ulong)FiveFury.Ytyp.ArchetypeFlags.UseAmbientScale) != 0)];
            Assert.Contains(props, node => index.AmbientScaleOf(node, 2) == new Vector2(1, 0));
            Assert.All(near.Except(props).Take(50), node => Assert.Equal(Vector2.One, index.AmbientScaleOf(node, 2)));
            // Its roads: their own dictionary holds only some of their textures, the rest are its gtxd parents'
            // (downtownrd, then globalroads); all of them are found, and the surfaces are drawn.
            WorldLodNode road = near.First(node => node.Asset.TextureDictionary == new CommonFury.Hashing.Hash32("dt1_rd1_1").Value);
            Rendering.World.WorldAsset asset;
            lock (index.Gate)
                asset = index.LoadAsset(road.Asset);
            Assert.NotEmpty(asset.Layout.Kept);
            Assert.DoesNotContain(asset.Diagnostics, line => line.StartsWith("Texture not found", StringComparison.Ordinal));
            Assert.All(asset.Layout.Kept, kept => Assert.IsType<SurfaceMaterial>(kept.Material));
            WorldAsset streamed = index.PrepareAsset(road.Asset);
            try
            {
                Assert.Equal(asset.Bytes, streamed.Bytes);
                Assert.True(MemoryMarshal.AsBytes(asset.Layout.Vertices).SequenceEqual(MemoryMarshal.AsBytes(streamed.Layout.Vertices)));
                Assert.True(asset.Layout.Indices.SequenceEqual(streamed.Layout.Indices));
                Assert.Equal(asset.Layout.Order, streamed.Layout.Order);
            }
            finally
            {
                streamed.Layout.Release();
            }
            Assert.True(streamed.Layout.Vertices.IsEmpty);
            Assert.NotEmpty(asset.Scene.Vertices);
            // Assets are read on several threads at once: those sharing a dictionary (the area's busiest one, and so its
            // parents) share its textures, read once, so each texture goes up once.
            Assert.True(index.LoadsConcurrently);
            WorldAssetKey[] roads = [.. near.Where(node => node.Asset.Extension == 2 && node.Asset.TextureDictionary != 0).Select(node => node.Asset).Distinct()
                .GroupBy(key => key.TextureDictionary).MaxBy(group => group.Count())!.Take(8)];
            Assert.True(roads.Length >= 2, $"{roads.Length} assets sharing a dictionary");
            Rendering.World.WorldAsset[] together = new Rendering.World.WorldAsset[roads.Length];
            Parallel.For(0, roads.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => together[i] = index.LoadAsset(roads[i]));
            HikariHopper.Textures.DictionaryTexture[][] bound = [.. together.Select(item => item.Scene.Materials.SelectMany(material => material.BoundTextures()).OfType<HikariHopper.Textures.DictionaryTexture>()
                .ToArray())];
            var shared = bound.SelectMany(textures => textures).GroupBy(texture => texture.Name, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(shared, same => same.Count() > 1);
            Assert.All(shared, same => Assert.Single(same.Distinct(ReferenceEqualityComparer.Instance)));
            // A mod's files stand in for the game's of their names while its folder is open: a road's model, then the
            // dictionary of the textures it shares with others, which are other textures than the game's.
            string mod = Directory.CreateDirectory(Path.Combine(scratch, "mod")).FullName;
            string roadName = index.NameOf(road.Asset.Hash);
            ProjectFile Own(string name, ProjectFileKind kind, byte[] data)
            {
                string file = Path.Combine(mod, name);
                File.WriteAllBytes(file, data);
                return new ProjectFile(file, kind) { Stamp = (data.Length, File.GetLastWriteTimeUtc(file)) };
            }
            Func<WorldAssetKey, bool> changed = index.UseProject(index.ReadProject([(roadName, Own($"{roadName}.ydr", ProjectFileKind.Drawable, TestDrawables.Triangle()))]));
            Assert.Equal((true, false, true), (changed(road.Asset), changed(placed.Asset with { Hash = 1 }), index.Project!.Has(road.Asset)));
            Assert.True(index.Locate(road.Asset.Hash, 2)!.Loose);
            Assert.Equal(3, index.LoadAsset(road.Asset).Scene.Vertices.Length);
            string roadsName = index.Game.FileSystem.ResolveRegistered(new CommonFury.Hashing.Hash32(roads[0].TextureDictionary), FiveFury.Assets.GameFileType.Ytd)!.VirtualPath;
            byte[] dictionary = index.Game.FileSystem.ResolveRegistered(new CommonFury.Hashing.Hash32(roads[0].TextureDictionary), FiveFury.Assets.GameFileType.Ytd)!.ReadStandalone();
            changed = index.UseProject(index.ReadProject([(Path.GetFileNameWithoutExtension(roadsName), Own("roads.ytd", ProjectFileKind.Textures, dictionary))]));
            Assert.True(changed(road.Asset));
            Assert.All(roads, key => Assert.True(changed(key)));
            object[] Ids(Rendering.World.WorldAsset of) => [.. of.Scene.Materials.SelectMany(material => material.BoundTextures()).OfType<HikariHopper.Textures.DictionaryTexture>().Select(of.TextureId).Distinct()];
            object[] mods = Ids(index.LoadAsset(roads[0])), games = Ids(together[0]);
            Assert.Equal(games.Length, mods.Length);
            Assert.Contains(mods.Cast<WorldTextureId>(), id => id.Version != 0 && games.Contains(id with { Version = 0 }));
            index.UseProject(null);
            Assert.Equal(games, Ids(index.LoadAsset(roads[0])));
            Assert.Equal(asset.Scene.Vertices.Length, index.LoadAsset(road.Asset).Scene.Vertices.Length);
            // Grass batches are indexed unread; one expands into its plants, each with its colour and fade.
            WorldLodNode grass = index.Lod.Nodes.First(node => node.Grass is { InstanceCount: > 16 });
            WorldLodNode plants;
            lock (index.Gate)
                plants = index.CreateGrass()!(grass, CancellationToken.None);
            Assert.InRange(plants.Instances.Count, 1, grass.Grass!.InstanceCount);
            Assert.All(plants.Instances, plant => Assert.True(plant.Grass!.Value.FadeStart < plant.Grass!.Value.FadeEnd && plant.Grass!.Value.FadeEnd <= grass.Distance));
            Assert.True(plants.Instances.Select(plant => plant.Grass!.Value.FadeEnd).Distinct().Count() > 1);
            Assert.True(grass.Distance <= GtaWorldCatalog.GrassReach);
            // The same from a map of the user's, by its fields as they are now, until it's taken out.
            byte[] field = index.ReadMap(grass.Id.Map)!;
            MapPart batch = new GtaMapFormat(FiveFury.GameTarget.Legacy).Read(field, index.FindObject).Parts.Where(part => part.Content == MapContent.GrassBatches).ElementAt(grass.Grass.BatchIndex);
            Assert.Equal(grass.Grass.InstanceCount, batch.Count);
            float begins = (float)batch.Values[2];
            batch.Values = [batch.Values[0], 20f, .. batch.Values.Skip(2).Take(3), new Vector3(3, 3, 0), .. batch.Values.Skip(6)];
            WorldLodNode own = index.OpenGrass(field, batch, new WorldEntityId(1, 2))!;
            Assert.Equal((grass.Asset, true, grass.Transform), (own.Asset, own.Placed, own.Transform));
            Assert.Equal((begins + 20) * 1.6f, own.Distance, 2);
            lock (index.Gate)
                own = index.CreateGrass()!(own, CancellationToken.None);
            Assert.Equal(plants.Instances.Count, own.Instances.Count);
            Assert.All(own.Instances.Zip(plants.Instances), pair => Assert.True(Vector3.Distance(pair.First.Transform.Translation, pair.Second.Transform.Translation) < 1e-3f && pair.First.Radius > pair.Second.Radius));
            index.CloseGrass(own.Id);
            // Interiors: Michael's house's contents are placed, each in a room taking its ambient from the game's
            // timecycle modifiers, its secondary over its primary as the game takes them (the lounge's v_michael_lounge lets a
            // tenth of the natural ambient in, over the house's v_michael's fifth).
            WorldLodNode armchair = index.Lod.Nodes.First(node => node.Asset.Hash == new CommonFury.Hashing.Hash32("v_res_m_armchair").Value
                && Vector3.Distance(node.Center, new Vector3(-804.8f, 175.1f, 72.4f)) < 2);
            Assert.Contains("interior_v_michael", index.NameOf(armchair.Id.Map));
            Assert.Equal(.1f, index.AmbientOf(armchair)!.Value.X, 2);
            Assert.Null(index.AmbientOf(placed));
            // An interior of a mod's: what's in it is placed where a map puts it, lit as its room says, and gone once closed.
            var lounge = new FiveFury.Ytyp.MloRoomDef { Name = "lounge", TimecycleName = new CommonFury.Hashing.Hash32("v_michael"), SecondaryTimecycleName = new CommonFury.Hashing.Hash32("v_michael_lounge"), Blend = 1, PortalCount = 1 };
            FiveFury.Ymap.EntityDef Chair(float x) => new() { ArchetypeName = new CommonFury.Hashing.Hash32("v_res_m_armchair"), Position = new Vector3(x, 0, 0), LodDistance = 30 };
            var bar = new FiveFury.Ytyp.MloArchetypeDef { Name = new CommonFury.Hashing.Hash32("beach_bar") };
            bar.Rooms.Add(new FiveFury.Ytyp.MloRoomDef { Name = "limbo", PortalCount = 1 });
            bar.Rooms.Add(lounge);
            bar.Entities.Add(Chair(0));
            bar.Entities.Add(Chair(1));
            bar.Rooms[0].AttachedObjects.Add(new(bar.Entities[0]));
            lounge.AttachedObjects.Add(new(bar.Entities[1]));
            var portal = new FiveFury.Ytyp.MloPortalDef { RoomFrom = new(bar.Rooms[0]), RoomTo = new(lounge) };
            portal.Corners.AddRange([new(-20, -1, 0), new(-20, -1, 2), new(-20, 1, 2), new(-20, 1, 0)]);
            bar.Portals.Add(portal);
            var types = new FiveFury.Ytyp.Ytyp { Name = new CommonFury.Hashing.Hash32("beach") };
            types.Archetypes.Add(bar);
            index.UseProject(index.ReadProject([("beach", Own("beach.ytyp", ProjectFileKind.Archetypes, types.Write(FiveFury.GameTarget.Legacy)))]));
            var inPlace = new MapInterior(bar.Name.Value, new Vector3(100, 200, 30), Quaternion.Identity, 50, []);
            int next = 7;
            IReadOnlyList<WorldLodNode> chairs = index.OpenInterior(inPlace, 0xFFFFFFF0, ref next);
            Assert.Equal((2, 9), (chairs.Count, next));
            Assert.All(chairs, chair => Assert.Equal((true, true, armchair.Asset), (chair.Placed, index.IsInInterior(chair), chair.Asset)));
            Assert.Equal(new Vector3(101, 200, 30), chairs[1].Transform.Translation);
            Assert.Equal(.1f, index.AmbientOf(chairs[1])!.Value.X, 2);
            Assert.Equal("interior", index.PlacementDetail(chairs[1]));
            index.CloseInterior(inPlace);
            Assert.Null(index.AmbientOf(chairs[1]));
            Assert.Empty(index.OpenInterior(inPlace with { Hash = 1 }, 0xFFFFFFF0, ref next));
            index.UseProject(null);
            // The interior takes its placement's place under the interior's LOD model, which gives way to all of it.
            WorldLodNode interiorLod = index.Lod.Nodes.Single(node => node.Id == armchair.Parent);
            Assert.Equal("bh1_48", index.NameOf(interiorLod.Id.Map));
            Assert.Equal(index.Lod.Nodes.Count(node => node.Parent == interiorLod.Id), interiorLod.ExpectedChildren);
            Assert.True(armchair.Distance <= 45);
            // An interior whose room only looks out leaves it out: the psychiatrist's office at Vespucci, a set with its
            // own view of the beach and the streets around (v_65_main_ext*, hundreds of metres across), drawn over the
            // beach itself before.
            uint[] standIns = [.. new[] { "v_65_main_ext", "v_65_main_ext2", "v_65_main_ext3_build" }.Select(name => new CommonFury.Hashing.Hash32(name).Value)];
            Assert.DoesNotContain(index.Lod.Nodes, node => standIns.Contains(node.Asset.Hash));
            // The menu says it's an interior's.
            Assert.Equal("interior", index.PlacementDetail(armchair));
            Assert.Null(index.PlacementDetail(placed));
            // The open water: water.xml's quads, each its own asset, with the game's water textures and watertune.xml's
            // values; the ocean's fog map read over the map by world position.
            WorldLodNode sea = index.Lod.Nodes.First(node => node.Asset.Extension == GtaWorldWater.Extension);
            Rendering.World.WorldAsset quad;
            lock (index.Gate)
                quad = index.LoadAsset(sea.Asset);
            GtaWater ocean = Assert.Single(quad.Layout.Kept).Material.Gta().Water!;
            Assert.True(ocean.WorldFog);
            Assert.All(new[] { ocean.Fog, ocean.Bump, ocean.WaveBump, ocean.Noise, ocean.Foam }, Assert.NotNull);
            Assert.Null(ocean.Flow);
            Assert.Equal(1118, ocean.SpecularFalloff);
            // The game's own tunings: watertune.xml's ripples' scale and fog pierce, and clear weather's bumpiness by its wind.
            Assert.True(ocean.Ocean);
            Assert.Equal(.04f, ocean.RippleScale, 5);
            Assert.Equal(1.1f, ocean.FogPierce, 5);
            Assert.Equal(.25f, ocean.StaticBumpiness, 5);
            Assert.InRange(ocean.Bumpiness, .25f, .5f);
            // Read from the game's files, not the defaults, which are the same values: both files found, and the ocean's
            // values the ones they give.
            LoadedGame loaded = RpfProvider.LoadGame(root);
            GameWeatherWater weather = Assert.IsType<GameWeatherWater>(GameWeatherWater.Read(loaded));
            Assert.Equal(weather.Bumpiness, ocean.Bumpiness, 5);
            Assert.Equal(weather.OceanBumpiness, ocean.StaticBumpiness, 5);
            var tune = new System.Xml.XmlDocument();
            tune.LoadXml(Assert.IsType<string>(GameFiles.ReadText(loaded, [("update/update.rpf", "common/data/watertune.xml"), ("common.rpf", "data/watertune.xml")])));
            float Tuned(string name) => float.Parse(tune.SelectSingleNode($"//{name}/@value")!.Value!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(Tuned("RippleScale"), ocean.RippleScale, 5);
            Assert.Equal(Tuned("FogPierceIntensity"), ocean.FogPierce, 5);
            // A river in Raton Canyon: its flow map and fog map, which its material names by their samplers, and its foam's own
            // texture, scrolling as fast as its material says.
            Rendering.World.WorldAsset canyon;
            lock (index.Gate)
                canyon = index.LoadAsset(new WorldAssetKey(2224240117, 4, 1854287114, 2224240117));
            var waters = canyon.Layout.Kept.Select(kept => kept.Material.Gta().Water).OfType<GtaWater>().ToList();
            Assert.Contains(waters, water => water.Kind == GtaWaterKind.River && water.Flow is not null && water.Fog is not null);
            Assert.Contains(waters, water => water.Kind == GtaWaterKind.RiverFoam && water.Foam is not null && water.RippleSpeed > 0);
            // The timecycle's boxes: the maps' modifier boxes (tunnels, zones), applied by the camera's place.
            Assert.True(index.TimecycleZones!.ModifierBoxes > 100, $"{index.TimecycleZones.ModifierBoxes} timecycle boxes");
            // The sky: the game's dome, a sphere of radius one, with every texture its sky is drawn with.
            GtaSkyDome sky = index.LoadSky()!;
            Assert.Equal(469 * GtaSkyDome.Stride / sizeof(float), sky.Vertices.Length);
            Assert.Equal(0, sky.Indices.Length % 3);
            Assert.InRange(sky.Vertices.Chunk(7).Max(vertex => new Vector3(vertex[0], vertex[1], vertex[2]).Length()), .99f, 1.01f);
            Assert.All(new[] { sky.Noise, sky.HighDetail, sky.Dither, sky.Stars, sky.Moon }, Assert.NotNull);
            // Its weathers: the light, clouds, wind and water of each, whatever the game's file says of them.
            Assert.Equal("EXTRASUNNY", index.Weather!.Id);
            Assert.True(index.Weathers.Count >= 14, $"{index.Weathers.Count} weathers");
            foreach (WorldWeather weathered in index.Weathers)
            {
                GtaWeather given = index.LoadWeather(weathered.Id)!;
                Assert.True(given is { Light: not null, Hats.Layers.Length: > 0, Water: not null }, weathered.Id);
                Assert.True(float.IsFinite(given.Water!.Bumpiness + given.Water.OceanWaveMult + given.Water.ShoreWaveMult), weathered.Id);
            }
            // Every object its maps can place, by name: a bench placed all over, and what no map of the base game places.
            Assert.True(index.Objects.Count > 40_000, $"{index.Objects.Count} objects");
            Assert.Equal(index.Objects.OrderBy(placeable => placeable.Name, StringComparer.Ordinal), index.Objects);
            WorldObject bench = index.Objects.Single(placeable => placeable.Name == "prop_bench_01a");
            Assert.Equal(new CommonFury.Hashing.Hash32("prop_bench_01a").Value, bench.Hash);
            Assert.InRange(bench.Radius, .5f, 3);
            var used = index.Lod.Nodes.Select(node => node.Asset).ToHashSet();
            Assert.Contains(bench.Asset, used);
            Assert.Contains(index.Objects, placeable => placeable.Name.StartsWith("prop_", StringComparison.Ordinal) && !used.Contains(placeable.Asset));
            Assert.DoesNotContain(index.Objects, placeable => placeable.Name.StartsWith("0x", StringComparison.Ordinal));
            // In folders, each in one by what it is and in one by where it's from: the road signs, and next to none that
            // nothing's known of.
            Assert.All([false, true], bySource => Assert.Equal(index.Objects.Count, index.ObjectFolders.Where(folder => folder.BySource == bySource).Sum(folder => folder.Objects.Count)));
            void Whole(WorldObjectFolder folder)
            {
                if (folder.Folders.Count == 0)
                    return;
                Assert.Equal(folder.Objects.Count, folder.Folders.Sum(inside => inside.Objects.Count));
                Assert.All(folder.Folders, Whole);
            }
            Assert.All(index.ObjectFolders, Whole);
            WorldObjectFolder signs = index.ObjectFolders.Single(folder => folder.Name == "Signs").Folders.Single(folder => folder.Name == "Road signs");
            Assert.Contains(signs.Objects, placeable => placeable.Name == "prop_sign_road_01a");
            Assert.True(index.ObjectFolders.Where(folder => folder.Name == "Other").Sum(folder => folder.Objects.Count) < 10);
            // Their pictures, a piece of wall seen from one side only among them.
            TestGpu.Device();
            using var pictures = new ObjectPictures(index);
            foreach (string name in new[] { "prop_bench_01a", "prop_fib_wallfrag01" })
                Assert.True(ObjectPicturesTests.Coverage(ObjectPicturesTests.Make(pictures, index.Objects.Single(placeable => placeable.Name == name).Asset)!) > .1, name);
        }
        finally
        {
            index.Game.Dispose();
        }

        // The second time reads the cache, the same placements.
        await index.Caching;
        var read = Stopwatch.StartNew();
        GtaWorldIndex cached = GtaWorldIndex.Build(root, keys, WorldDlcLevel.Base, _ => { }, CancellationToken.None);
        read.Stop();
        try
        {
            Assert.Equal(index.Lod.Nodes.Count, cached.Lod.Nodes.Count);
            Assert.Equal(index.Lod.Nodes[^1].Transform, cached.Lod.Nodes[^1].Transform);
            Assert.Equal(index.Lod.Nodes[^1].Parent, cached.Lod.Nodes[^1].Parent);
            Assert.Equal(index.Objects, cached.Objects);
            // The base game has no Cayo Perico to show. The story starts with Josh's house as it is.
            Assert.Equal(["Show Script Maps", "Show North Yankton"], index.MapGroups.Select(group => group.Name));
            Assert.Equal(index.MapGroups, cached.MapGroups);
            Assert.Contains(new CommonFury.Hashing.Hash32("bh1_47_joshhse_burnt").Value, index.ClosedMaps(0, null));
            Assert.DoesNotContain(new CommonFury.Hashing.Hash32("bh1_47_joshhse_unburnt").Value, index.ClosedMaps(0, null));
            Assert.Equal(index.ClosedMaps(0, null).Order(), cached.ClosedMaps(0, null).Order());
            Assert.Equal(index.ClosedMaps(12, "RAIN").Order(), cached.ClosedMaps(12, "RAIN").Order());
            Assert.Equal(index.TimecycleZones!.ModifierBoxes, cached.TimecycleZones!.ModifierBoxes);
            TestContext.Current.SendDiagnosticMessage($"GTA world: {index.MapCount} maps, {index.Lod.Nodes.Count} placements, made in {made.Elapsed.TotalSeconds:0.0} s, read back in {read.Elapsed.TotalSeconds:0.0} s");
        }
        finally
        {
            cached.Game.Dispose();
        }
    }
}
