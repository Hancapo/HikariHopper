# Watch Dogs (2014, PC)

Open **Settings → Games → Watch Dogs** and select the installation folder containing
`bin\Watch_Dogs.exe` and `data_win64`. Return to the launcher and open Watch Dogs.
Keep each FAT index beside its DAT file. Archive access is read-only.

Try these paths in the explorer's address bar with the game open.

- `data_win64\common.fat\ui\fire\sources\textures\nexus_drivingjobs\medals2_gold.xbt` opens a texture with its mip levels.
- `data_win64\worlds\windy_city\windy_city.fat\graphics\objects\_street_funiture\firehydrant_01.xbg` opens a model. The spelling of `funiture` matches the archive.

Press Enter on the selected file. The model reader looks for external detail levels, materials and textures
in the same archive first and then in the installed game. Opening a FAT alone can leave dependencies missing.
The model and world viewers hide breakable props’ damage fragments when the intact part is
available at the same level of detail.

Press **F6** in the game tab to stream Chicago. The first visit indexes the installed archives
and caches the placements. Older indexes that could be missing roads rebuild automatically.
Downtown starts over a street near the river. The viewer loads
building façades, roof and skyline meshes, trees, shrubs, street furniture, ground and roads.
It reads the game's clear-weather lighting, sky and fog presets. Change the hour to see
the sky, moonlight, windows, street lamps and signs change together. Nearby point lights and
spotlights illuminate the streets. The viewer reads their positions and colours from the city batches.

## World preview limits

- Ambient light comes from the city's light probes, fine ones near the camera and coarse ones further out. Interiors use
  the street's probes, not their own.
- Local lights use approximate falloff and switching times. They do not cast shadows or clip to
  walls, so some light can spill between rooms. The viewer draws the common lamp halo texture.
  Other flare types and scripted light effects are omitted.
- Nearby terrain uses the one-metre height grid and up to four painted texture layers per patch.
  It blends into the sector's baked colour at a distance. The texture scale and transition distances
  are approximate. Missing paint data falls back to the baked colour.
- The viewer infers some missing archetype references. It requires one model matching all the
  graphic node names and a combined error of at most one centimetre across the two bounds.
  Ambiguous references are skipped. Editor markers and Digital Trip props are hidden.
- Nearby roads and plazas replace their distant meshes once the detailed geometry is ready.
  Road surfaces, sidewalks and curbs follow the game's spline profiles. Lane markings project
  onto the detailed pavement. Some corner joins and plaza edges are approximate. Dirt and
  puddle overlays are omitted.
- Merged walls and roofs use the building palette. Detailed façades replace the walls as a
  group once their pieces are ready. Each section uses its two corner angles to join adjacent
  walls and trim. Each batch can replace named material slots on the model.
  Unmatched slots keep the original material. Window colours and light masks use the building
  palette on merged walls. Blackouts and some façade variations are missing.
- Tree branches use the stored cross-section directions, bark coordinates and shading.
  The trunk silhouette still uses six sides per ring. Leaf colour varies per tree and leaf.
  Leaf motion approximates wind. Traffic, crowds and mission state are not simulated.
- The sky, clouds, fog, exposure, bloom and tone curve follow the game's clear weather through the day. Other weather
  is not available. Clouds change at the game's hours without blending, and their drift is approximate. Cloud shadows
  and lens artefacts are omitted.
  Open water uses the city's configured level, moving normals and depth-based refraction.
  Nearby opaque surfaces reflect only while visible on screen. The sky supplies the rest of
  the reflection. Local water masks and physical wave displacement are missing.

## Local dependencies

Follow the [build instructions](../../../README.md#building). The Watch Dogs project and its tests also
reference DogsFury. Set `DOGSFURY_ROOT` to the checkout containing `DogsFury/DogsFury.csproj` or use
the default `..\..\DogsFury` relative to the repository root.

FAT archives store path hashes. The build embeds [Gibbed’s Watch Dogs file lists](https://github.com/gibbed/WDFileLists)
so Explorer can recover known folders and filenames offline. To add or override paths, put
`*.filelist` files in the `filelists` folder beside the executable or set `DOGSFURY_FILELISTS`
to their folder. Each line contains one archive path. Lines beginning with `;` are comments.

Unknown files stay at the archive root under their hashes. Explorer checks a limited number
of these files for recognised headers so unnamed models and textures can still open in their viewers.
Large files and entries with unknown formats can remain extensionless.

## Check the port

From the repository root, set `HIKARI_TEST_WATCHDOGS` to the installation folder or configure the
game in Settings. To capture model and world renders, also set `HIKARI_TEST_RENDER_OUT` to a scratch
folder. The world test builds the index without name lists. The synthetic archive and material
tests require no game installation.

```powershell
dotnet test --project tests/HikariHopper.Tests.csproj -c Release --filter-class '*WatchDogsGameTests' '*WatchDogsMaterialTests' '*WatchDogsEnvironmentTests' '*WatchDogsTerrainTests'
```
