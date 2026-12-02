# Changelog

All notable changes to HikariHopper are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). Before 1.0, a minor version marks a new capability
(0.1.0 the 3D viewer, 0.2.0 editing models); every other release is a patch.

The changelog is release-oriented and uses a small fixed set of categories: `Added`, `Changed`, `Fixed`,
`Removed` and `Performance`.

## [Unreleased]

### Added

- GTA V's world can be shown at any DLC level, from the base game to all DLC, picked by update name beside the time of day, and it now has the DLC packs' map changes, Cayo Perico among them. ([#394](https://github.com/Hancapo/HikariHopper/pull/394))
- The 3D views' frame rate can be unlocked (Settings > Display > Frame rate): drawn as fast as the GPU can and shown at once, tearing allowed, instead of in step with the display. ([#360](https://github.com/Hancapo/HikariHopper/pull/360))
- Undo and redo in the 3D viewer take back and do again its embedded texture changes along with its shader values, in the order they were made, the texture editor open or not. ([#366](https://github.com/Hancapo/HikariHopper/pull/366))
- GTA V's world draws its distant LOD lights at night as the game does: the street and city lights of every medium and large distlodlights map the game has streamed in, as glowing points from past their coronas' reach out to the horizon. They never shrink below about 15 pixels at 2560 wide, grow brighter with distance, twinkle, and are fogged. They fade in from 19:00 to 20:00 and out from 05:00 to 06:00. ([#351](https://github.com/Hancapo/HikariHopper/pull/351))
- GTA V's world is lit at night by its LOD lights as the game lights it: the lodlights maps' lights near the camera (250 m for the small ones, 750 m for the medium, 2.5 km for the large, further with height) light the ground and buildings, diffuse only and never inside interiors, up to 6,144 of those in view (of them 512 point lights and 384 capsules), but those whose model's own light the frame draws. Each pixel is lit by those near it along the view as well as on screen, so they light all of it however many cover the screen. They fade out at their reach's end, and come on and go off over the last minute before their hours. ([#352](https://github.com/Hancapo/HikariHopper/pull/352))
- GTA V's world draws its far-off traffic at night as the game does: the headlights and tail-lights moving along its roads (distantlights_hd.dat's), white coming and red going, spaced and driving by each road's density and speed, in their lanes, from past where real traffic would be (500 m) out to 2.5 km and more, fading in up to 1 km. ([#354](https://github.com/Hancapo/HikariHopper/pull/354))

### Changed

- GTA V's rivers flow along their flow maps in their own colours, their foam scrolls over them with the current, the shore foams where the waves wet it, and the white strips along riverbanks and shores are gone (specular-only decals, which add no colour in the game, are no longer drawn). ([#388](https://github.com/Hancapo/HikariHopper/pull/388))
- GTA V's waves foam where they crest: whitecaps build on swells over about a metre near the camera and fade as they pass, from the game's own wet map, as strongly as the weather's foam intensity says. ([#387](https://github.com/Hancapo/HikariHopper/pull/387))
- GTA V's open water swells near the camera: its waves are simulated as the game simulates them, rolling in from the ocean and onto the shore, calmed in harbours and pools, and within 256 m the water rises and falls with them and is lit by their slopes. ([#386](https://github.com/Hancapo/HikariHopper/pull/386))
- GTA V's water ripples move: they're simulated every frame as the game simulates them, pushed about by its water noise at the weather's pace, so pools and the sea ripple instead of standing still. ([#385](https://github.com/Hancapo/HikariHopper/pull/385))
- GTA V's water reflects its sky and clouds: the sky's clouds, the sun, the moon and the cloud hats show in the ocean, rivers and pools, mirrored where the water's ripples bend them, instead of only the sky's colours. ([#384](https://github.com/Hancapo/HikariHopper/pull/384))
- GTA V's rivers, river mouths, shallows, fountains and pools are drawn as their own water shaders draw them, instead of as the ocean: rivers are clear down to their beds where their vertices say so, their ripples flow along their flow maps, river mouths blend into the ocean, and fountains and pools take their own colour. ([#383](https://github.com/Hancapo/HikariHopper/pull/383))
- GTA V's water takes its ripples, static waves and highlights from the game's own tunings: its ripples tile at watertune.xml's scale and are as bumpy as clear weather's wind makes them, its static waves are the weather's, sunlight comes back out of the ocean alone by watertune's strength, and the ocean's highlight follows the timecycle. ([#381](https://github.com/Hancapo/HikariHopper/pull/381))
- Settings has Display and Graphics as groups of their own: Display shows the graphics card the 3D views draw with, with their render scale and frame rate; Graphics has how they draw, with a switch for ambient occlusion and texture filtering under Textures. ([#382](https://github.com/Hancapo/HikariHopper/pull/382))
- Open model, from a right click in a world, opens the model in a new tab of the game beside the world's, as if it had been opened from its folder there: shown selected in it, with the 3D viewer over that tab. The world stays as it was in its own tab. ([#390](https://github.com/Hancapo/HikariHopper/pull/390))
- A paste, copy or extract shows how much of it is copied, by the bytes rather than the files: the bar fills as a large file goes and reads "1.24 / 2.00 GB", and under it the file in hand, which of how many, and about how long is left. Cancel stops it within a large file, which is taken away rather than left cut short. A write into an RPF shows its bytes the same way. ([#391](https://github.com/Hancapo/HikariHopper/pull/391))
- The title bar's File, Edit, Go and Help menus show an icon beside each item, as Delete's already did; the View menu keeps its check marks. ([#393](https://github.com/Hancapo/HikariHopper/pull/393))
- A drawable's embedded textures edited from the 3D viewer are saved into it there, as an unsaved change the viewer writes with its shader values, and closing or quitting asks about it; a fragment's or a drawable dictionary's can now be written back into it. ([#365](https://github.com/Hancapo/HikariHopper/pull/365))
- File › Open game lists every game under its own heading, each install with its mark, as the start page does; one not set up leads to Settings. RPF archives and folders open from File › Open. ([#367](https://github.com/Hancapo/HikariHopper/pull/367))
- A right click on a tab opens its menu: duplicate it (in the same folder, inside an RPF too, with its tree as it is), close it, close the other tabs, or close those to its right; each tab closed asks about its unsaved files in turn. Close tab moves there from the File menu, and Ctrl+W still closes the tab shown. ([#368](https://github.com/Hancapo/HikariHopper/pull/368))
- The start page lists only the games to open: Open RPF archive… and Settings… are gone from under them, and stay in the File and Edit menus. ([#369](https://github.com/Hancapo/HikariHopper/pull/369))
- Red Dead Redemption 2's row on the start page is named Standard, instead of the store it was installed from (Steam, Epic Games, Rockstar Games Launcher or PC). ([#370](https://github.com/Hancapo/HikariHopper/pull/370))

### Fixed

- GTA V's world has the grass of the game's largest grass maps, which was missing from 199 of them. ([#396](https://github.com/Hancapo/HikariHopper/pull/396))
- GTA V's water fogs, tints and reflects as the game's water does: what's seen through it fogs as deep as it should (it fogged 44% too fast), open water at a low angle reflects at most about a quarter of the sky instead of nearly all of it, the static ripples drift at the game's pace, and the white blotches over open water are gone. ([#380](https://github.com/Hancapo/HikariHopper/pull/380))
- Changing Texture filtering in Settings applies to a world already open, instead of only to the models streamed in after it. ([#379](https://github.com/Hancapo/HikariHopper/pull/379))
- A right click on a row of the 3D viewer's parts panel while its menu is open opens the menu for that row, and a click on a row then picks it, instead of doing nothing. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- The 3D viewer's keys (M, H, Delete and the others) work right after one of its menus is used, instead of doing nothing until something in the viewer was clicked. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- The parts panel's Shader parameters… is greyed out, and M does nothing, for a geometry whose shader has no values to edit (cpv_only), instead of opening an empty card. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- Files over 256 MB inside an RPF can be copied, extracted and dragged out, streamed to disk as they are stored, instead of being refused ("RPF decoded binary exceeds the allocation limit"). ([#391](https://github.com/Hancapo/HikariHopper/pull/391))
- Dragging files out of an RPF starts at once and copies them as they're dropped, with the copy's progress over the tab (Escape cancels it), instead of extracting them all before the drag began, which froze the window with many files. Dropped where nothing takes them, nothing is copied. ([#392](https://github.com/Hancapo/HikariHopper/pull/392))
- The 3D view keeps drawing after the window is minimized and restored, instead of freezing on its last frame until the window was resized. ([#364](https://github.com/Hancapo/HikariHopper/pull/364))
- A search result or a folder opened in a new tab shows it at once, instead of the start page fading out over it first. ([#368](https://github.com/Hancapo/HikariHopper/pull/368))
- Title-bar menus opened over a world run their items when clicked, including menus already used on the Files side. ([#338](https://github.com/Hancapo/HikariHopper/pull/338))
- GTA V trees and props cast their shadows in its world at every distance, instead of losing them between their most detailed model's reach and their low-detail stand-in's. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))
- Both worlds count each model's memory once, so they no longer reach their 4 GB limit and drop models, and the shadows they cast, while the camera moves. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))
- Both worlds free the draw lists they record again as models change detail, which they kept for good: 1.1 GB after two minutes of flying over GTA V's city. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Shadows in both worlds hold steady after models are let go, instead of buildings' shadows flickering on and off with the camera still. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- GTA V surfaces reflect their surroundings by the greater of their natural and artificial ambient scales, as the game does, instead of the natural one alone, so shiny surfaces the sky reaches less than street lights do (under awnings and bridges, in doorways) no longer reflect too little: a quarter as much where their vertex occlusion halved the sky's share. ([#347](https://github.com/Hancapo/HikariHopper/pull/347))
- GTA V's props are lit at night as the game lights them, instead of glowing orange under roofs while the ground around them stays dark. Outdoors, a prop takes no artificial ambient but what the timecycle boxes it stands in give, and the map's own ambient scales where it sets them. ([#355](https://github.com/Hancapo/HikariHopper/pull/355))
- Decals, glass and other blended surfaces can be selected in both worlds: a decal where it shows, over the surface it lies on, and a window as its pane rather than what is behind it. A model made only of decals is outlined by them. GTA V's night-only lights, drawn as nothing by day, are no longer selected then. ([#356](https://github.com/Hancapo/HikariHopper/pull/356))
- A right click in a world leaves the selection as it is and opens the selected model's menu, instead of selecting whatever is under the pointer. ([#357](https://github.com/Hancapo/HikariHopper/pull/357))
- GTA V's trees show their leaves from both sides, as the game draws a tree's cut-outs, instead of looking half bare from wherever their leaf cards face away. ([#358](https://github.com/Hancapo/HikariHopper/pull/358))
- GTA V's freeway signs are lettered, and the grooves and creases interiors lay on their walls bend their light, as the game draws its `distance_map` and `decal_normal_only` decals; the lettering was white blocks, and the grooves purple-blue strips of their normal maps. ([#359](https://github.com/Hancapo/HikariHopper/pull/359))
- GTA V's world draws its cables (power lines, telephone and tram wires), which it left out, faded and fogged by the fog in front of them as the game does. ([#348](https://github.com/Hancapo/HikariHopper/pull/348))
- GTA V cables take the artificial ambient by their own scale, as well as the natural, as the game lights them. ([#348](https://github.com/Hancapo/HikariHopper/pull/348))
- GTA V's world draws its fur grass (the grass_fur lawns of parks, gardens and the golf club), which it left out: its eight shells near the camera, fading out between the material's fur alpha distances as the game fades it. ([#349](https://github.com/Hancapo/HikariHopper/pull/349))
- GTA V's map glass (phone boxes, newspaper stands, bank doors, lamps and the rest: glass, glass_env, glass_breakable and their kin) is drawn with the game's own forward glass lighting, in the 3D viewer and the world, instead of as a plain blended surface. Clear panes are lit from either side and turn opaque at grazing angles, the shiny ones reflect the sky or their sphere map, and the emissive ones glow (the night-only ones by night). ([#350](https://github.com/Hancapo/HikariHopper/pull/350))
- GTA V's vertex-lit map glass (glass_pv, glass_pv_env: phone boxes, electrical boxes, glass roofs, showers and the like) is drawn as the game draws it, in the 3D viewer and the world: the sun and ambient lit at each vertex with its baked ambient scales, lit from either side by how clear it is, turning opaque at grazing angles, reflecting the sky, and lit by local lights from its front and back. ([#353](https://github.com/Hancapo/HikariHopper/pull/353))
- GTA V's world draws vehicle glass on map props, which it left out, blended with its back culled. ([#350](https://github.com/Hancapo/HikariHopper/pull/350))
- GTA V vehicle glass takes the sun as the game's alpha pass does, less the timecycle's cloud shadow opacity. ([#350](https://github.com/Hancapo/HikariHopper/pull/350))

### Performance

- Preparing GTA V's world the first time is 1.6× faster. ([#395](https://github.com/Hancapo/HikariHopper/pull/395))
- Red Dead Redemption 2's world keeps 967 MB less in memory at Valentine by letting go of texture pixels once they're on the GPU, and puts 194 MB fewer textures on it. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))
- Both worlds let go of the models the camera left behind half a minute ago, so their memory comes back down: back at Legion Square after a 3.5 km flight out, the process holds 5.3 GB instead of 8.2 GB and the GPU 2.2 GB instead of 4.5 GB. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Moving through a world allocates 11–14 MB a second instead of 80, and standing still none instead of 29. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Both worlds hitch less as they stream, the garbage collector now working on every core: a minute of flying over GTA V's map pauses for 0.5 s instead of 1.5 s, and half as many frames take twice as long as those around them. ([#346](https://github.com/Hancapo/HikariHopper/pull/346))
- Both worlds choose which models to draw, and at which detail, in the background instead of on the frame's thread, where it took up to 38 ms ten times a second while the camera moved: a third fewer frames over 20 ms flying over GTA V's city. ([#371](https://github.com/Hancapo/HikariHopper/pull/371))
- Both worlds' worst frames while flying, 85–100 ms, are gone: their draw arguments grow a chunk at a time instead of every model's draw lists being recorded again. ([#372](https://github.com/Hancapo/HikariHopper/pull/372))
- The worlds record new draw lists within 2 ms of a frame, instead of up to twelve at once in up to 29 ms. ([#373](https://github.com/Hancapo/HikariHopper/pull/373))
- Both worlds bind their models' lights in the background instead of on the frame's thread, where it took up to 33 ms. ([#374](https://github.com/Hancapo/HikariHopper/pull/374))
- A new set of models to draw is prepared across the processor's cores: up to 7 ms of a frame instead of 16. ([#375](https://github.com/Hancapo/HikariHopper/pull/375))
- Both worlds keep their models' vertices in 60 bytes instead of 72: about 130 MB less GPU memory after a flight over GTA V's city. ([#376](https://github.com/Hancapo/HikariHopper/pull/376))
- The world no longer stutters for 35–55 ms when it lets go of what the camera left behind: the GPU's bundle arenas are reused rather than released, and what the GPU is done with is freed on a thread of its own. ([#377](https://github.com/Hancapo/HikariHopper/pull/377))

## [0.3.0] - 2026-11-20

### Added

- Red Dead Redemption 2 support alongside GTA V, set up from the start page and Settings, with its own mark on its tab and in the status bar. ([#237](https://github.com/Hancapo/HikariHopper/pull/237))
- Browsing, search and extraction for Red Dead Redemption 2's archives, with folder and file names rebuilt from the names the game is known to use. ([#238](https://github.com/Hancapo/HikariHopper/pull/238), [#239](https://github.com/Hancapo/HikariHopper/pull/239))
- Red Dead Redemption 2 texture dictionaries open, edit and save in the texture editor; those inside its read-only archives save through Save as. ([#240](https://github.com/Hancapo/HikariHopper/pull/240), [#241](https://github.com/Hancapo/HikariHopper/pull/241), [#274](https://github.com/Hancapo/HikariHopper/pull/274))
- Red Dead Redemption 2 models open in the 3D viewer with the game's own materials, textured from its archetypes', parents' and high-definition dictionaries. ([#242](https://github.com/Hancapo/HikariHopper/pull/242), [#243](https://github.com/Hancapo/HikariHopper/pull/243), [#244](https://github.com/Hancapo/HikariHopper/pull/244))
- A Red Dead Redemption 2 model's own textures open and extract from its 3D viewer, and saved edits show on the model. ([#246](https://github.com/Hancapo/HikariHopper/pull/246), [#334](https://github.com/Hancapo/HikariHopper/pull/334))
- Red Dead Redemption 2 collisions, by material, and navmeshes open in the 3D viewer. ([#245](https://github.com/Hancapo/HikariHopper/pull/245))
- Red Dead Redemption 2 fragments list their parts by physics group and show a damaged state with only their breaking pieces swapped. ([#247](https://github.com/Hancapo/HikariHopper/pull/247))
- A World side for GTA V and Red Dead Redemption 2 tabs, reached from the status bar's switch, F6 or a game's globe on the start page, with the camera's coordinates in the address row and Back and Forward across both sides. ([#248](https://github.com/Hancapo/HikariHopper/pull/248), [#249](https://github.com/Hancapo/HikariHopper/pull/249), [#256](https://github.com/Hancapo/HikariHopper/pull/256), [#329](https://github.com/Hancapo/HikariHopper/pull/329))
- World indexes built in the background as a game opens and cached until its archives change, with a loading screen while they're not ready. ([#250](https://github.com/Hancapo/HikariHopper/pull/250), [#256](https://github.com/Hancapo/HikariHopper/pull/256))
- World streaming across the whole map through the games' own levels of detail, with full detail around the camera, dithered fades between levels and the sun's shadow. ([#251](https://github.com/Hancapo/HikariHopper/pull/251), [#252](https://github.com/Hancapo/HikariHopper/pull/252), [#257](https://github.com/Hancapo/HikariHopper/pull/257), [#262](https://github.com/Hancapo/HikariHopper/pull/262), [#263](https://github.com/Hancapo/HikariHopper/pull/263), [#265](https://github.com/Hancapo/HikariHopper/pull/265), [#266](https://github.com/Hancapo/HikariHopper/pull/266), [#270](https://github.com/Hancapo/HikariHopper/pull/270), [#272](https://github.com/Hancapo/HikariHopper/pull/272), [#273](https://github.com/Hancapo/HikariHopper/pull/273), [#275](https://github.com/Hancapo/HikariHopper/pull/275), [#276](https://github.com/Hancapo/HikariHopper/pull/276), [#277](https://github.com/Hancapo/HikariHopper/pull/277), [#278](https://github.com/Hancapo/HikariHopper/pull/278))
- Grass around the camera and lights after dark in both worlds, each light on at its own hours. ([#253](https://github.com/Hancapo/HikariHopper/pull/253), [#258](https://github.com/Hancapo/HikariHopper/pull/258))
- Picking in both worlds: a click outlines a placement, and a right click names it, opens its model, shows its model or map file in Files and copies its name or coordinates. ([#254](https://github.com/Hancapo/HikariHopper/pull/254), [#261](https://github.com/Hancapo/HikariHopper/pull/261))
- GTA V interiors with their default entity sets, each room lit by its own timecycle modifiers. ([#259](https://github.com/Hancapo/HikariHopper/pull/259), [#279](https://github.com/Hancapo/HikariHopper/pull/279))
- Water in both worlds, refracting and reflecting the scene: GTA V's ocean, lakes, pools and rivers from its own water data and shaders, and Red Dead Redemption 2's rivers and lakes. ([#260](https://github.com/Hancapo/HikariHopper/pull/260))
- GTA V's sky, cloud hats, lens flare, light coronas and fog, from the game's own sky dome, textures, timecycle and visualsettings.dat. ([#289](https://github.com/Hancapo/HikariHopper/pull/289), [#290](https://github.com/Hancapo/HikariHopper/pull/290), [#291](https://github.com/Hancapo/HikariHopper/pull/291), [#292](https://github.com/Hancapo/HikariHopper/pull/292), [#294](https://github.com/Hancapo/HikariHopper/pull/294))
- GTA V lighting by camera position, with Los Santos's city timecycle and the maps' timecycle boxes, and exposure adapting to the frame in view. ([#295](https://github.com/Hancapo/HikariHopper/pull/295), [#304](https://github.com/Hancapo/HikariHopper/pull/304))
- Red Dead Redemption 2's day and night sky, sky lighting, exposure and filmic tone mapping, from its own timecycle and visualsettings.dat. ([#305](https://github.com/Hancapo/HikariHopper/pull/305), [#306](https://github.com/Hancapo/HikariHopper/pull/306), [#307](https://github.com/Hancapo/HikariHopper/pull/307), [#313](https://github.com/Hancapo/HikariHopper/pull/313), [#315](https://github.com/Hancapo/HikariHopper/pull/315))
- Red Dead Redemption 2's aerial perspective, height fog, sunbeams, far haze and long-distance fog. ([#308](https://github.com/Hancapo/HikariHopper/pull/308), [#309](https://github.com/Hancapo/HikariHopper/pull/309), [#310](https://github.com/Hancapo/HikariHopper/pull/310), [#311](https://github.com/Hancapo/HikariHopper/pull/311), [#312](https://github.com/Hancapo/HikariHopper/pull/312))
- Red Dead Redemption 2 colour grading, with its gradient filter, night-time blue shift, colour correction and weather colour tables. ([#314](https://github.com/Hancapo/HikariHopper/pull/314), [#330](https://github.com/Hancapo/HikariHopper/pull/330))
- Ambient occlusion in both worlds. ([#316](https://github.com/Hancapo/HikariHopper/pull/316))
- Worlds keep drawing under the title bar's menus, Settings and the other sheets. ([#327](https://github.com/Hancapo/HikariHopper/pull/327), [#328](https://github.com/Hancapo/HikariHopper/pull/328))
- GTA V models in the 3D viewer are lit by the lights they carry. ([#258](https://github.com/Hancapo/HikariHopper/pull/258))
- GTA V's tree shaders in the world and the 3D viewer: far billboards, camera-facing leaf cards, dithered cut-outs and light through the leaves. ([#297](https://github.com/Hancapo/HikariHopper/pull/297))
- GTA V surfaces with the _texdecal and _vertdecal shaders paint their own decals, such as the graffiti on Vespucci beach's palm trunks. ([#302](https://github.com/Hancapo/HikariHopper/pull/302))
- Folders open with a game in a tab of their own, from File › Open folder… or by dropping them on the tab strip, keeping the game's keys, textures and search. ([#336](https://github.com/Hancapo/HikariHopper/pull/336))

### Changed

- Extract all textures replaces Extract embedded textures in the 3D viewer and saves every texture a model is drawn with. ([#333](https://github.com/Hancapo/HikariHopper/pull/333))
- The 3D viewer shows edited textures on a model after each save in the texture editor, instead of once the editor closes. ([#334](https://github.com/Hancapo/HikariHopper/pull/334))
- Show in Explorer covers only files and folders on disk and is unavailable inside RPFs. ([#332](https://github.com/Hancapo/HikariHopper/pull/332))
- The parts panel's geometry badge reads Geometry. ([#331](https://github.com/Hancapo/HikariHopper/pull/331))
- GTA V lighting uses the open game's own timecycle and visualsettings.dat, artificial ambient included. ([#259](https://github.com/Hancapo/HikariHopper/pull/259), [#293](https://github.com/Hancapo/HikariHopper/pull/293))
- Cut-outs such as fences, leaves and hair use the games' sub-sampled alpha in the worlds and the 3D viewer, with soft edges instead of a hard cut. ([#298](https://github.com/Hancapo/HikariHopper/pull/298), [#299](https://github.com/Hancapo/HikariHopper/pull/299))
- The 3D view paces its frames at a steady fraction of the display's refresh rate on fast and variable refresh displays. ([#271](https://github.com/Hancapo/HikariHopper/pull/271))
- The free camera turns by raw mouse motion, with the pointer hidden and held in the view while dragging. ([#267](https://github.com/Hancapo/HikariHopper/pull/267), [#269](https://github.com/Hancapo/HikariHopper/pull/269))

### Fixed

- The 3D view keeps the display's frame rate when a frame starts late, instead of dropping to half of it. ([#255](https://github.com/Hancapo/HikariHopper/pull/255))
- GTA V's night-only lamps, windows and signs light only during the night hours its visualsettings.dat sets, and metal and glass reflect their environment map. ([#296](https://github.com/Hancapo/HikariHopper/pull/296))
- GTA V surfaces that paint their own decal render solid instead of see-through. ([#297](https://github.com/Hancapo/HikariHopper/pull/297))
- GTA V files held by two archives are read from the one the game registers; Legacy's LOD pylons, poles and freight cars along the river are no longer magenta. ([#303](https://github.com/Hancapo/HikariHopper/pull/303))
- GTA V models receive the timecycle's full up ambient on every surface, so their shadowed parts are no longer too dark, floors and ground most of all. ([#335](https://github.com/Hancapo/HikariHopper/pull/335))
- Games and archives that open quickly fade in from the start page too. ([#231](https://github.com/Hancapo/HikariHopper/pull/231))
- Updates no longer leave temporary files in the app's folder. ([#232](https://github.com/Hancapo/HikariHopper/pull/232))

## [0.2.1] - 2026-11-14

### Added

- Save a collision or a navmesh as another file from the 3D viewer. ([#226](https://github.com/Hancapo/HikariHopper/pull/226))
- The game loading screen fades out over the opened game. ([#222](https://github.com/Hancapo/HikariHopper/pull/222), [#223](https://github.com/Hancapo/HikariHopper/pull/223))
- A faint railway pattern drifts slowly behind the start page and the game loading screen. ([#203](https://github.com/Hancapo/HikariHopper/pull/203), [#213](https://github.com/Hancapo/HikariHopper/pull/213), [#221](https://github.com/Hancapo/HikariHopper/pull/221))
- A Graphics page in Settings, to turn anti-aliasing and bloom on or off and set the shadows and texture filtering for every viewer at once. ([#211](https://github.com/Hancapo/HikariHopper/pull/211))
- Render scale (75% to 200%) and reflection quality on the Graphics page. ([#212](https://github.com/Hancapo/HikariHopper/pull/212))
- Fur grass and cables are drawn with GTA V's own shaders in the 3D viewer. ([#210](https://github.com/Hancapo/HikariHopper/pull/210))
- Show an item, or the folder you're in, in Windows Explorer. ([#206](https://github.com/Hancapo/HikariHopper/pull/206))
- Rebuild or delete the texture and search indexes from a new Cache page in Settings, which shows how much each takes on disk. ([#204](https://github.com/Hancapo/HikariHopper/pull/204))

### Changed

- Vehicle glass is shaded with GTA V's own glass shaders in the 3D viewer: tinted, dirty and reflecting the sky. ([#227](https://github.com/Hancapo/HikariHopper/pull/227))
- The window's close mark matches the minimize and maximize marks. ([#224](https://github.com/Hancapo/HikariHopper/pull/224))
- The 3D viewer keeps the game's texture dictionaries it has read, so models sharing them read up to 6.8× faster: 6.8× for a map piece after another from its area, 3.4× for a map piece opened again, 1.5× for a vehicle opened again. ([#217](https://github.com/Hancapo/HikariHopper/pull/217))
- Reading a model for the 3D viewer is up to 2.7× faster: 2.7× for a vehicle (the Adder), whose scene is built 3.5× faster, 1.8× the first time in a session. ([#216](https://github.com/Hancapo/HikariHopper/pull/216))
- GTA V Legacy's V mark is sand instead of grey, so it no longer looks disabled next to Enhanced's green. ([#209](https://github.com/Hancapo/HikariHopper/pull/209))
- Settings lists its groups in a sidebar running the height of the dialog. ([#208](https://github.com/Hancapo/HikariHopper/pull/208))
- The footer text of Settings and About is in the app's font. ([#208](https://github.com/Hancapo/HikariHopper/pull/208))
- The 3D viewer's footer is taller, with its controls spaced evenly and a layers icon for the level of detail. ([#207](https://github.com/Hancapo/HikariHopper/pull/207))
- Shader values are called shader parameters. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))

### Fixed

- The 3D viewer no longer shows greyed-out model items, such as embedded textures, in the menus of collisions and navmeshes. ([#226](https://github.com/Hancapo/HikariHopper/pull/226))
- Menus in the 3D and text viewers switch as you point along the menu bar and work with the keyboard, as the explorer's do. ([#225](https://github.com/Hancapo/HikariHopper/pull/225))
- The start page no longer jumps up when the tab strip goes. ([#215](https://github.com/Hancapo/HikariHopper/pull/215))
- Opening a game from the start page no longer pushes the page down as it starts loading. ([#214](https://github.com/Hancapo/HikariHopper/pull/214))
- DLC map pieces, Cayo Perico's island among them, get their textures in the 3D viewer: of 300 sampled island models, 69 are left with a texture missing, down from 209. ([#219](https://github.com/Hancapo/HikariHopper/pull/219))
- Vehicle mod parts and wheels get their vehicles' textures in the 3D viewer: of 300 sampled models, 34 are left with a texture missing, down from 114. ([#220](https://github.com/Hancapo/HikariHopper/pull/220))
- The 3D viewer finds a model's textures wherever the game holds them, such as a vehicle mod part's shared vehicle textures: of 400 sampled models, 12 are left with a texture missing, down from 141, and they read 3.5× faster. ([#218](https://github.com/Hancapo/HikariHopper/pull/218))
- The shader parameters card stays open until it's closed. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))
- The shader parameters card shows where it belongs, no longer at its last place for a moment. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))
- The last tab no longer gets cut off as the tabs glide into place after one closes. ([#202](https://github.com/Hancapo/HikariHopper/pull/202))

## [0.2.0] - 2026-11-12

### Added

- Edit and save text files in the text viewer, loose or inside RPFs. ([#180](https://github.com/Hancapo/HikariHopper/pull/180))
- Vehicles opened from a game are painted in the 3D viewer as the game paints them. ([#173](https://github.com/Hancapo/HikariHopper/pull/173), [#184](https://github.com/Hancapo/HikariHopper/pull/184), [#197](https://github.com/Hancapo/HikariHopper/pull/197))
- Pick a vehicle's colour combination, or any of the game's colours for each paint slot, in the 3D viewer. ([#173](https://github.com/Hancapo/HikariHopper/pull/173), [#188](https://github.com/Hancapo/HikariHopper/pull/188), [#189](https://github.com/Hancapo/HikariHopper/pull/189))
- Pick a geometry on the model in the 3D viewer and see it outlined. ([#156](https://github.com/Hancapo/HikariHopper/pull/156))
- Edit a picked geometry's shader values in the 3D viewer, with undo and redo. ([#157](https://github.com/Hancapo/HikariHopper/pull/157), [#161](https://github.com/Hancapo/HikariHopper/pull/161), [#198](https://github.com/Hancapo/HikariHopper/pull/198))
- Save shader value changes from the 3D viewer, into the RPF or over the loose file. ([#158](https://github.com/Hancapo/HikariHopper/pull/158), [#192](https://github.com/Hancapo/HikariHopper/pull/192))
- Change a shader entry shared by several geometries for all of them or for the picked one alone. ([#159](https://github.com/Hancapo/HikariHopper/pull/159))
- Save a drawable, fragment or drawable dictionary as another file from the 3D viewer. ([#161](https://github.com/Hancapo/HikariHopper/pull/161), [#199](https://github.com/Hancapo/HikariHopper/pull/199))
- Extract the embedded textures of a 3D model to DDS files. ([#161](https://github.com/Hancapo/HikariHopper/pull/161))
- File and Edit menus in the 3D viewer and the text viewer. ([#161](https://github.com/Hancapo/HikariHopper/pull/161))
- An axes gizmo in the 3D viewer, to look along an axis or orbit the view. ([#155](https://github.com/Hancapo/HikariHopper/pull/155))
- Pick the level of detail in the 3D viewer from a list that shows each level's triangle count. ([#153](https://github.com/Hancapo/HikariHopper/pull/153))
- Fly the camera and frame the view in the 3D viewer for collisions and navmeshes too. ([#146](https://github.com/Hancapo/HikariHopper/pull/146))
- Resize textures by percentage, or straight to a quarter, half or double their size. ([#149](https://github.com/Hancapo/HikariHopper/pull/149))
- Remove a texture's mipmaps without changing its size. ([#150](https://github.com/Hancapo/HikariHopper/pull/150))
- Long operations in the explorer and the texture editor show their progress and can be cancelled. ([#177](https://github.com/Hancapo/HikariHopper/pull/177), [#178](https://github.com/Hancapo/HikariHopper/pull/178), [#179](https://github.com/Hancapo/HikariHopper/pull/179), [#191](https://github.com/Hancapo/HikariHopper/pull/191))
- Hints for zooming, panning and fitting in the image viewer's status bar. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))
- Licences in About, with the notices for the code HikariHopper includes. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))

### Changed

- Controls in the 3D viewer sit over the view and in its footer, in place of the toolbar. ([#153](https://github.com/Hancapo/HikariHopper/pull/153))
- Pick the time of day in the 3D viewer on a dial, in place of the slider. ([#154](https://github.com/Hancapo/HikariHopper/pull/154))
- Intact and damaged states and embedded textures are rows in the parts panel, in place of toolbar buttons. ([#152](https://github.com/Hancapo/HikariHopper/pull/152))
- Collision materials and navmesh colours are listed in the parts panel, where each can be hidden. ([#148](https://github.com/Hancapo/HikariHopper/pull/148))
- Ped parts are listed head to toe in the parts panel. ([#146](https://github.com/Hancapo/HikariHopper/pull/146))
- The shader values card opens only when asked for, not with every pick. ([#172](https://github.com/Hancapo/HikariHopper/pull/172))
- Metallic, matte and chrome paints look as they do in the game in the 3D viewer. ([#174](https://github.com/Hancapo/HikariHopper/pull/174))
- Reflections in the 3D viewer show the floor below the horizon. ([#175](https://github.com/Hancapo/HikariHopper/pull/175))
- Shadows in the 3D viewer are sharper close up. ([#163](https://github.com/Hancapo/HikariHopper/pull/163))
- Models open in the 3D viewer with the game's textures straight away. ([#164](https://github.com/Hancapo/HikariHopper/pull/164), [#193](https://github.com/Hancapo/HikariHopper/pull/193))
- Indexing a game's textures again after its archives change is 2× faster (2.4× on Legacy). ([#187](https://github.com/Hancapo/HikariHopper/pull/187))
- A steam train runs while a game loads, in place of the sliding bar. ([#176](https://github.com/Hancapo/HikariHopper/pull/176), [#196](https://github.com/Hancapo/HikariHopper/pull/196))
- Importing images into a texture dictionary is up to 20× faster: 20× for a batch of images, 8× for a single one. ([#182](https://github.com/Hancapo/HikariHopper/pull/182), [#186](https://github.com/Hancapo/HikariHopper/pull/186))
- The keyboard shortcuts list covers the 3D viewer, the texture editor and the text and image viewers too. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))
- The Properties sheet fits what it shows. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))
- The address bar names the game or RPF at its root. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))
- The Type column no longer says "(Compressed)". ([#183](https://github.com/Hancapo/HikariHopper/pull/183))
- Resize, Change format and Mipmaps show the texture before and after, with the memory each takes. ([#149](https://github.com/Hancapo/HikariHopper/pull/149), [#150](https://github.com/Hancapo/HikariHopper/pull/150))
- Change format says what each format costs and keeps. ([#150](https://github.com/Hancapo/HikariHopper/pull/150))
- Change format warns when a format would lose a texture's alpha or colour. ([#150](https://github.com/Hancapo/HikariHopper/pull/150))
- Change format no longer asks for a resampling filter. ([#150](https://github.com/Hancapo/HikariHopper/pull/150))
- With the aspect ratio locked, the other side follows as you type in Resize. ([#149](https://github.com/Hancapo/HikariHopper/pull/149))
- Resize has a button for the nearest power of two. ([#149](https://github.com/Hancapo/HikariHopper/pull/149))
- Renaming a texture says what's wrong with a name as you type it. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))
- Removing textures lists them and shows the dictionary before and after. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))
- Removing a texture asks with a red Remove button, as deleting a file does. ([#145](https://github.com/Hancapo/HikariHopper/pull/145))
- Pasting an image shows its size. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))
- Choose whether a pasted image replaces the selected texture or adds a new one. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))
- Importing images with clashing names lists which are new and which replace a texture. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))

### Fixed

- Closing HikariHopper or a tab no longer loses unsaved changes: it asks first. ([#195](https://github.com/Hancapo/HikariHopper/pull/195))
- Changing an RPF in the game folder no longer fails right after the game opens. ([#185](https://github.com/Hancapo/HikariHopper/pull/185))
- Embedded textures open again after saving a model into its RPF. ([#194](https://github.com/Hancapo/HikariHopper/pull/194))
- Save as in the texture editor keeps the name you type, even with another extension. ([#199](https://github.com/Hancapo/HikariHopper/pull/199))
- Clicking the taskbar button minimizes HikariHopper. ([#143](https://github.com/Hancapo/HikariHopper/pull/143))
- Minimizing, restoring and maximizing animate as in other Windows 11 apps. ([#143](https://github.com/Hancapo/HikariHopper/pull/143))
- Navmeshes from the DLC packs open in the 3D viewer. ([#144](https://github.com/Hancapo/HikariHopper/pull/144))
- Exposure in the 3D viewer no longer changes as the camera moves in or out. ([#162](https://github.com/Hancapo/HikariHopper/pull/162))
- Glow in the 3D viewer fades smoothly instead of in rings. ([#160](https://github.com/Hancapo/HikariHopper/pull/160))
- Buttons that can't be used are clearly faded. ([#146](https://github.com/Hancapo/HikariHopper/pull/146))
- The parts panel menu opens on the first right-click. ([#171](https://github.com/Hancapo/HikariHopper/pull/171))
- The parts panel menu shows the lines between its groups. ([#171](https://github.com/Hancapo/HikariHopper/pull/171))
- The parts panel header reaches the panel's edge. ([#170](https://github.com/Hancapo/HikariHopper/pull/170))
- Text fields in texture editor dialogs match the height of the dropdowns beside them. ([#145](https://github.com/Hancapo/HikariHopper/pull/145))
- The texture editor says "1 mip" instead of "1 mips". ([#145](https://github.com/Hancapo/HikariHopper/pull/145))
- No mip slider for a texture with a single mip. ([#145](https://github.com/Hancapo/HikariHopper/pull/145))
- The keyboard shortcuts list includes Rename, Properties, Paste and typing an address. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))
- The start page no longer says Settings twice when no game is set up. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))

## [0.1.0] - 2026-11-09

### Added

- A 3D viewer for drawables (.ydr), fragments (.yft) and drawable dictionaries (.ydd), from Legacy and Enhanced. ([#91](https://github.com/Hancapo/HikariHopper/pull/91), [#94](https://github.com/Hancapo/HikariHopper/pull/94))
- Models in the 3D viewer are shaded with GTA V's own shaders, including their parallax and detail maps. ([#91](https://github.com/Hancapo/HikariHopper/pull/91), [#103](https://github.com/Hancapo/HikariHopper/pull/103), [#106](https://github.com/Hancapo/HikariHopper/pull/106), [#107](https://github.com/Hancapo/HikariHopper/pull/107))
- Vehicles in the 3D viewer are shaded with GTA V's vehicle shaders, liveries included. ([#98](https://github.com/Hancapo/HikariHopper/pull/98), [#99](https://github.com/Hancapo/HikariHopper/pull/99))
- Terrain in the 3D viewer is shaded with GTA V's terrain shaders. ([#101](https://github.com/Hancapo/HikariHopper/pull/101), [#104](https://github.com/Hancapo/HikariHopper/pull/104))
- Peds in the 3D viewer are shaded with GTA V's ped shaders, hair included. ([#139](https://github.com/Hancapo/HikariHopper/pull/139))
- Models in the 3D viewer are lit as in the game, with its sun, sky, shadows, reflections and bloom. ([#96](https://github.com/Hancapo/HikariHopper/pull/96), [#97](https://github.com/Hancapo/HikariHopper/pull/97), [#127](https://github.com/Hancapo/HikariHopper/pull/127))
- Pick the time of day in the 3D viewer, with the sun and moon on the game's own path across the sky. ([#105](https://github.com/Hancapo/HikariHopper/pull/105), [#134](https://github.com/Hancapo/HikariHopper/pull/134))
- The 3D viewer finds a model's textures where the game does, mods' RPFs included. ([#94](https://github.com/Hancapo/HikariHopper/pull/94), [#102](https://github.com/Hancapo/HikariHopper/pull/102), [#122](https://github.com/Hancapo/HikariHopper/pull/122))
- Missing textures show as a magenta and black checkerboard in the 3D viewer. ([#124](https://github.com/Hancapo/HikariHopper/pull/124))
- A parts panel in the 3D viewer to show or hide a model's parts, in sections such as a vehicle's body, wheels and extras or a ped's head and torso. ([#109](https://github.com/Hancapo/HikariHopper/pull/109), [#137](https://github.com/Hancapo/HikariHopper/pull/137), [#138](https://github.com/Hancapo/HikariHopper/pull/138))
- Look at a model's lower levels of detail in the 3D viewer. ([#109](https://github.com/Hancapo/HikariHopper/pull/109))
- Show a vehicle damaged in the 3D viewer. ([#118](https://github.com/Hancapo/HikariHopper/pull/118))
- Show a model's skeleton, collision and lights over it in the 3D viewer. ([#112](https://github.com/Hancapo/HikariHopper/pull/112), [#119](https://github.com/Hancapo/HikariHopper/pull/119), [#140](https://github.com/Hancapo/HikariHopper/pull/140))
- A free camera in the 3D viewer to fly around and into a model. ([#111](https://github.com/Hancapo/HikariHopper/pull/111))
- A model's triangle, vertex and edge counts in the 3D viewer's status bar. ([#108](https://github.com/Hancapo/HikariHopper/pull/108))
- Open a model's embedded textures from the 3D viewer, and see your saved edits on the model. ([#110](https://github.com/Hancapo/HikariHopper/pull/110), [#131](https://github.com/Hancapo/HikariHopper/pull/131))
- Smoother model edges in the 3D viewer, with anti-aliasing. ([#136](https://github.com/Hancapo/HikariHopper/pull/136))
- Hovering the maximize button on Windows 11 shows the snap layouts. ([#93](https://github.com/Hancapo/HikariHopper/pull/93))

### Changed

- Drawables (.ydr) open in the 3D viewer instead of the texture editor. ([#91](https://github.com/Hancapo/HikariHopper/pull/91))
- The 3D viewer opens faster and shows a model before its textures are found. ([#100](https://github.com/Hancapo/HikariHopper/pull/100), [#123](https://github.com/Hancapo/HikariHopper/pull/123))
- The texture editor shows a picked texture much sooner, without flashing "Decoding texture…". ([#130](https://github.com/Hancapo/HikariHopper/pull/130))
- The delete, new folder, rename and unsaved changes dialogs, and the texture editor's tool dialogs, match the app's other sheets. ([#133](https://github.com/Hancapo/HikariHopper/pull/133))
- The keyboard shortcuts list and the start page name actions as the menus do. ([#133](https://github.com/Hancapo/HikariHopper/pull/133))

### Fixed

- Dropping files with names already in the folder asks whether to replace, skip or keep both, instead of cancelling the drop. ([#121](https://github.com/Hancapo/HikariHopper/pull/121))
- Undo works right after resizing a texture or using a texture editor dialog, without clicking a texture first. ([#125](https://github.com/Hancapo/HikariHopper/pull/125))
- The search box shows its subfolders toggle only when searching a folder. ([#114](https://github.com/Hancapo/HikariHopper/pull/114))
- The start page names a recent installation by its edition, Legacy or Enhanced, instead of its folder. ([#120](https://github.com/Hancapo/HikariHopper/pull/120))
- The explorer's status bar says "1 item", not "1 items". ([#133](https://github.com/Hancapo/HikariHopper/pull/133))
- The keyboard shortcuts list says Ctrl+C copies the selection, as it does. ([#133](https://github.com/Hancapo/HikariHopper/pull/133))
- The text viewer's toolbar buttons light up on hover like the other toolbars. ([#133](https://github.com/Hancapo/HikariHopper/pull/133))

## [0.0.5] - 2026-11-06

### Added

- HikariHopper updates itself: new versions are offered with what changed in them, and install with a restart. ([#87](https://github.com/Hancapo/HikariHopper/pull/87))
- The update check at startup can be turned off in Settings. ([#87](https://github.com/Hancapo/HikariHopper/pull/87))
- An Updates page in Settings, to check for updates. ([#88](https://github.com/Hancapo/HikariHopper/pull/88))
- A 3D viewer for collisions (.ybn) and navmeshes (.ynv), which shows them where they are in the world. ([#90](https://github.com/Hancapo/HikariHopper/pull/90))
- Navmeshes in the 3D viewer show their kinds of ground, climbs, drops, ladders and cover points, with a legend. ([#90](https://github.com/Hancapo/HikariHopper/pull/90))

### Changed

- The in-app changelog now loads from GitHub, so it stays up to date between releases. ([#86](https://github.com/Hancapo/HikariHopper/pull/86))
- The release zip updates itself, so it needs a folder you can write to. ([#87](https://github.com/Hancapo/HikariHopper/pull/87))
- Settings has a page per group, picked from a rail with icons. ([#88](https://github.com/Hancapo/HikariHopper/pull/88))
- Settings that are on or off use Off/On switches. ([#88](https://github.com/Hancapo/HikariHopper/pull/88))
- The panels are taller, and the status bar is centred under them. ([#89](https://github.com/Hancapo/HikariHopper/pull/89))

### Removed

- Typing a game folder in Settings; choose it with the folder picker instead. ([#88](https://github.com/Hancapo/HikariHopper/pull/88))

## [0.0.4] - 2026-11-06

### Added

- Import images as new textures in the texture editor. ([#57](https://github.com/Hancapo/HikariHopper/pull/57))
- Image viewer for DDS, PNG, JPEG, BMP, TGA and WebP files, with channels, zoom and DDS mips. ([#62](https://github.com/Hancapo/HikariHopper/pull/62))
- Extract files and folders to a folder of your choice, or an RPF's whole content at once. ([#68](https://github.com/Hancapo/HikariHopper/pull/68))
- Copy and paste files and folders, in and out of RPFs and to and from Windows Explorer. ([#69](https://github.com/Hancapo/HikariHopper/pull/69))
- Rename files and folders, on disk or inside an RPF. ([#70](https://github.com/Hancapo/HikariHopper/pull/70))
- Properties for files and folders: size and location, a texture dictionary's contents, and an RPF's encryption and file count. ([#71](https://github.com/Hancapo/HikariHopper/pull/71))
- Editable address bar: type or paste a path to go there, or copy the current one. ([#75](https://github.com/Hancapo/HikariHopper/pull/75))
- Search the current folder, the current RPF or the whole game, nested RPFs included, with plain text, wildcards or regular expressions. ([#77](https://github.com/Hancapo/HikariHopper/pull/77))

### Changed

- Removed the window's blue border. ([#55](https://github.com/Hancapo/HikariHopper/pull/55))
- Regrouped the texture context menu and added icons. ([#56](https://github.com/Hancapo/HikariHopper/pull/56))
- Texture editor and text viewer headers now show the file's icon and name. ([#63](https://github.com/Hancapo/HikariHopper/pull/63))
- Image and text files get their own icons and type names, such as PNG Image and DDS Texture. ([#63](https://github.com/Hancapo/HikariHopper/pull/63))
- The in-app changelog only lists released versions; test builds also show unreleased changes. ([#64](https://github.com/Hancapo/HikariHopper/pull/64))
- Files inside an archive show their size in the archive, and compressed files are labeled as such. ([#66](https://github.com/Hancapo/HikariHopper/pull/66))
- The context menu now matches what you right-click. ([#67](https://github.com/Hancapo/HikariHopper/pull/67))
- Ctrl+C now copies the selected files, and you can drop folders onto the explorer. ([#69](https://github.com/Hancapo/HikariHopper/pull/69))
- The title bar and splash screen now say "Modding Toolkit". ([#72](https://github.com/Hancapo/HikariHopper/pull/72))
- New app icon: a railway conductor's cap on a brass tile. ([#73](https://github.com/Hancapo/HikariHopper/pull/73))
- Dialogs and viewers now close smoothly, shrinking as they fade out. ([#78](https://github.com/Hancapo/HikariHopper/pull/78))
- Removed the "ICON FIELD" title from the grid header. ([#79](https://github.com/Hancapo/HikariHopper/pull/79))
- Switching between list and grid animates each item to its new place and keeps your scroll position. ([#80](https://github.com/Hancapo/HikariHopper/pull/80))
- Improved contrast throughout the app, especially on IPS screens. ([#81](https://github.com/Hancapo/HikariHopper/pull/81))
- The footer now shows the open game's edition mark and your selection, instead of a status light and key hints. ([#82](https://github.com/Hancapo/HikariHopper/pull/82))

### Fixed

- Images dragged into the texture editor from a browser or a zip file now import. ([#57](https://github.com/Hancapo/HikariHopper/pull/57))
- The changelog now scrolls with the mouse wheel anywhere over it. ([#60](https://github.com/Hancapo/HikariHopper/pull/60))
- Scrolling large text files no longer stutters. ([#61](https://github.com/Hancapo/HikariHopper/pull/61))
- Renaming a texture no longer loses its thumbnail. ([#65](https://github.com/Hancapo/HikariHopper/pull/65))
- Long paths no longer run under the refresh button. ([#74](https://github.com/Hancapo/HikariHopper/pull/74))
- Copy path inside a nested RPF now gives the path from the archive file on disk. ([#75](https://github.com/Hancapo/HikariHopper/pull/75))

### Removed

- Repair alpha edges, from the texture editor. ([#56](https://github.com/Hancapo/HikariHopper/pull/56))

## [0.0.3] - 2026-11-03

### Added

- Text viewer for TXT, XML, META, JSON, CSV, INI, LUA, LOG and DAT files, with syntax colours, line numbers, find, wrapping and zoom; CSV files open as a table. ([#46](https://github.com/Hancapo/HikariHopper/pull/46))
- Choose whether the last game reopens at startup, and clear the start page's recent games. ([#35](https://github.com/Hancapo/HikariHopper/pull/35))
- HikariHopper's own logo and icon. ([#34](https://github.com/Hancapo/HikariHopper/pull/34))
- Dragging items out of the explorer shows what is being extracted and how many. ([#23](https://github.com/Hancapo/HikariHopper/pull/23), [#25](https://github.com/Hancapo/HikariHopper/pull/25))
- Game tabs show their edition as a V, grey for Legacy and green for Enhanced, and their path on hover. ([#26](https://github.com/Hancapo/HikariHopper/pull/26))
- Reorder tabs by dragging them; the others glide into place when one closes. ([#31](https://github.com/Hancapo/HikariHopper/pull/31), [#32](https://github.com/Hancapo/HikariHopper/pull/32))
- With a menu open, hovering another menu title opens that one. ([#42](https://github.com/Hancapo/HikariHopper/pull/42))

### Changed

- Redesigned About around the logo, with a GitHub link and the changelog. ([#51](https://github.com/Hancapo/HikariHopper/pull/51))
- Settings, About, Keyboard shortcuts and the texture editor now open inside the main window, and Settings shows each installation's status. ([#35](https://github.com/Hancapo/HikariHopper/pull/35), [#36](https://github.com/Hancapo/HikariHopper/pull/36))
- Regrouped the texture preview toolbar, with colour-coded channels and more zoom presets. ([#38](https://github.com/Hancapo/HikariHopper/pull/38))
- Option groups such as channels and list or grid are now switches. ([#40](https://github.com/Hancapo/HikariHopper/pull/40))
- The start page is now a game launcher, grouped by game and edition. ([#33](https://github.com/Hancapo/HikariHopper/pull/33))
- Menus now hang from their title and cast a soft shadow. ([#30](https://github.com/Hancapo/HikariHopper/pull/30))
- Tabs are named after the folder or RPF they show, and the folder tree and path bar no longer repeat the root. ([#43](https://github.com/Hancapo/HikariHopper/pull/43))

### Fixed

- A YDR without embedded textures no longer opens an empty texture editor. ([#48](https://github.com/Hancapo/HikariHopper/pull/48))
- Tab and Escape keep working in a dialog after clicking the title bar. ([#44](https://github.com/Hancapo/HikariHopper/pull/44))
- The folder tree no longer keeps the previous folder outlined after going back to the root. ([#45](https://github.com/Hancapo/HikariHopper/pull/45))
- About shows the real version and credits Avalonia instead of Qt. ([#35](https://github.com/Hancapo/HikariHopper/pull/35))
- The folder tree only shows expand arrows on RPFs with something inside. ([#19](https://github.com/Hancapo/HikariHopper/pull/19))
- The mip slider jumps to where you click. ([#20](https://github.com/Hancapo/HikariHopper/pull/20))
- Switching mips and channels in the texture viewer is instant. ([#21](https://github.com/Hancapo/HikariHopper/pull/21), [#39](https://github.com/Hancapo/HikariHopper/pull/39))
- Zoom presets open under the zoom readout. ([#41](https://github.com/Hancapo/HikariHopper/pull/41))
- Opening a texture's context menu no longer makes the preview blink or reset to the first mip. ([#22](https://github.com/Hancapo/HikariHopper/pull/22))
- Long folder names in the folder tree end in an ellipsis. ([#27](https://github.com/Hancapo/HikariHopper/pull/27))
- Menu titles no longer keep a white line after closing, and only show focus from the keyboard. ([#29](https://github.com/Hancapo/HikariHopper/pull/29))
- Release builds no longer contain the build machine's folder paths. ([#18](https://github.com/Hancapo/HikariHopper/pull/18))

## [0.0.2] - 2026-11-02

### Changed

- Text now uses Avalonia's own rendering, keeping each font's true letter widths and line heights. ([#13](https://github.com/Hancapo/HikariHopper/pull/13))
- Releases are native builds and no longer need the .NET 10 Runtime. ([#14](https://github.com/Hancapo/HikariHopper/pull/14))

## [0.0.1] - 2026-11-02

### Added

- Explorer for GTA V Legacy and Enhanced game files, with nested RPF archives, a folder tree, list and grid views, search and tabs.
- Texture editor for YTD dictionaries and textures embedded in YDR drawables.

[Unreleased]: https://github.com/Hancapo/HikariHopper/compare/v0.3.0...HEAD
[0.3.0]: https://github.com/Hancapo/HikariHopper/compare/v0.2.1...v0.3.0
[0.2.1]: https://github.com/Hancapo/HikariHopper/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/Hancapo/HikariHopper/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/Hancapo/HikariHopper/compare/v0.0.5...v0.1.0
[0.0.5]: https://github.com/Hancapo/HikariHopper/compare/v0.0.4...v0.0.5
[0.0.4]: https://github.com/Hancapo/HikariHopper/compare/v0.0.3...v0.0.4
[0.0.3]: https://github.com/Hancapo/HikariHopper/compare/v0.0.2...v0.0.3
[0.0.2]: https://github.com/Hancapo/HikariHopper/compare/v0.0.1...v0.0.2
[0.0.1]: https://github.com/Hancapo/HikariHopper/releases/tag/v0.0.1
