# Changelog

All notable changes to HikariHopper are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). Before 1.0, a minor version marks a new capability
(0.1.0 the 3D viewer, 0.2.0 editing models); every other release is a patch.

The changelog is release-oriented and uses a small fixed set of categories: `Added`, `Changed`, `Fixed`,
`Removed` and `Performance`. In each, the changes to the whole app come first, then each game's under its name.

## [Unreleased]

### Added

- A performance overlay over the 3D views shows the frame rate with a graph of the last frames' times, GPU and CPU usage, video memory and the camera's rotation, each of them switched on or off in Settings. ([#403](https://github.com/Hancapo/HikariHopper/pull/403), [#425](https://github.com/Hancapo/HikariHopper/pull/425))
- A log of what the app does, with the full detail of any error or crash and a dump of it, kept for two weeks in a folder the Help menu opens. ([#405](https://github.com/Hancapo/HikariHopper/pull/405), [#407](https://github.com/Hancapo/HikariHopper/pull/407))
- Search results can be dragged out of the app like any other files, from wherever they are in the game: written as they're dropped, with the copy's progress, and a later file of a name already dragged numbered " (2)". ([#414](https://github.com/Hancapo/HikariHopper/pull/414))
- The 3D viewer shows models with their high-definition textures, as the games swap them in up close. ([#420](https://github.com/Hancapo/HikariHopper/pull/420))

### Changed

- The search box says where it searches, Folder, This RPF or Whole game, in a dropdown at its end, and reads in the interface's font; while searching, an X beside it leaves the search. ([#413](https://github.com/Hancapo/HikariHopper/pull/413))
- The world keeps at most half of the memory Windows gives the app on the graphics card, between 1 and 4 GB, instead of 4 GB on every card: on cards with less than 8 GB it no longer fills the card past what the frame itself needs. ([#417](https://github.com/Hancapo/HikariHopper/pull/417))
- A selection box can be drawn from a row past its name, or from anywhere with Alt held, so a full folder can be box-selected too. ([#418](https://github.com/Hancapo/HikariHopper/pull/418))
- Sorting by size lists the largest files first, and the smallest on a second click. ([#419](https://github.com/Hancapo/HikariHopper/pull/419))

#### GTA V

- The world opens at the base game, until another DLC level is picked. ([#408](https://github.com/Hancapo/HikariHopper/pull/408))

### Fixed

- The Edit and View menus' file commands, such as Paste, Select all and Search, and their shortcuts are greyed out while a tab shows its world. ([#404](https://github.com/Hancapo/HikariHopper/pull/404))

#### GTA V

- The world no longer crashes after a few minutes of drawing its water at a high frame rate. ([#406](https://github.com/Hancapo/HikariHopper/pull/406))
- The DLC level menu names its three newest levels, A Safehouse in the Hills and The Kortz Center Heist among them, instead of showing their folders. ([#402](https://github.com/Hancapo/HikariHopper/pull/402))
- An interior's lights light only what's inside it, and the outside's only what's outside, as in the game; lights that are only a corona, or that only the distant city lights draw, no longer light the world. ([#409](https://github.com/Hancapo/HikariHopper/pull/409))
- Lights come on and go off over the last minute before their hour, fade out at their fade distance, light only the front of their culling plane and leave out the specular highlight where the game does, in the world and the 3D viewer. ([#409](https://github.com/Hancapo/HikariHopper/pull/409))
- Lights flash as the game flashes them: candles and fires flicker, neon flickers and buzzes, alarms, strobes and blinking signs flash, and cycling lights fade through their colours, their coronas with them; a light's corona also fades in and out with its hours. ([#410](https://github.com/Hancapo/HikariHopper/pull/410))
- Lights with a projected texture cast it, a spot across its cone and a point light all round, as the game finds it in the model's texture dictionaries. ([#411](https://github.com/Hancapo/HikariHopper/pull/411))

### Performance

- Local lights cost only the pixels near them along the view, not every pixel their sphere covers on screen: in an interior full of lights a frame takes half as long (Michael's house at 2512×1252, 18.5 ms to 9.3 ms looking its busiest way), and a city street at night a third less (15.0 ms to 10.1 ms). ([#412](https://github.com/Hancapo/HikariHopper/pull/412))
- A game open only for its files takes about 240 MB instead of 3.4 to 4 GB (GTA V Legacy, peaking at 4 GB as it opened): its world is prepared the first time it's shown, behind its loading screen, rather than as the game opens. ([#415](https://github.com/Hancapo/HikariHopper/pull/415))
- Writes to separate parts of one GPU buffer no longer make the GPU finish everything in between: the world's uploads asked for about 58 such waits a frame while flying over GTA V's city, and now only where writes overlap. ([#416](https://github.com/Hancapo/HikariHopper/pull/416))

## [0.4.0] - 2026-12-03

### Added

- The 3D views' frame rate can be unlocked in Settings, to draw as fast as the GPU can instead of in step with the display. ([#360](https://github.com/Hancapo/HikariHopper/pull/360))
- Undo and redo in the 3D viewer cover its embedded texture changes as well as its shader parameters, in the order they were made. ([#366](https://github.com/Hancapo/HikariHopper/pull/366))

#### GTA V

- The world can be shown at any DLC level, from the base game to the latest update, picked by update name beside the time of day. ([#394](https://github.com/Hancapo/HikariHopper/pull/394))
- The world has the DLC packs' map changes, Cayo Perico among them. ([#394](https://github.com/Hancapo/HikariHopper/pull/394))
- The city and street lights glow at night out to the horizon, and light the ground and buildings around the camera. ([#351](https://github.com/Hancapo/HikariHopper/pull/351), [#352](https://github.com/Hancapo/HikariHopper/pull/352))
- Far-off traffic drives along the roads at night, headlights coming and tail-lights going. ([#354](https://github.com/Hancapo/HikariHopper/pull/354))

### Changed

- The 3D views draw with Direct3D 12 directly, instead of through WebGPU. ([#342](https://github.com/Hancapo/HikariHopper/pull/342), [#343](https://github.com/Hancapo/HikariHopper/pull/343), [#344](https://github.com/Hancapo/HikariHopper/pull/344), [#345](https://github.com/Hancapo/HikariHopper/pull/345), [#361](https://github.com/Hancapo/HikariHopper/pull/361), [#362](https://github.com/Hancapo/HikariHopper/pull/362), [#378](https://github.com/Hancapo/HikariHopper/pull/378), [#399](https://github.com/Hancapo/HikariHopper/pull/399))
- The changelog groups each version's changes by game, the whole app's first. ([#397](https://github.com/Hancapo/HikariHopper/pull/397))
- Settings has Display and Graphics as groups of their own, with the graphics card the 3D views draw with under Display. ([#382](https://github.com/Hancapo/HikariHopper/pull/382))
- Copying, pasting and extracting show their progress by size, with the file in hand and about how long is left, and stop within a large file when cancelled. ([#391](https://github.com/Hancapo/HikariHopper/pull/391))
- Embedded textures edited from the 3D viewer are saved with its other changes, and a fragment's or a drawable dictionary's can now be saved too. ([#365](https://github.com/Hancapo/HikariHopper/pull/365))
- A right click on a tab opens its menu, to duplicate the tab or close it, the others or those to its right. ([#368](https://github.com/Hancapo/HikariHopper/pull/368))
- File › Open game lists every game under its own heading, as the start page does. ([#367](https://github.com/Hancapo/HikariHopper/pull/367))
- The start page lists only the games to open. ([#369](https://github.com/Hancapo/HikariHopper/pull/369))
- The title bar's File, Edit, Go and Help menus show an icon beside each item. ([#393](https://github.com/Hancapo/HikariHopper/pull/393))
- Open model, from a right click in a world, opens the model in a new tab beside the world's. ([#390](https://github.com/Hancapo/HikariHopper/pull/390))

#### GTA V

- The water moves as the game's does: its ripples drift, and near the camera its waves swell and foam where they crest, their foam washing up the beaches only where they break. ([#385](https://github.com/Hancapo/HikariHopper/pull/385), [#386](https://github.com/Hancapo/HikariHopper/pull/386), [#387](https://github.com/Hancapo/HikariHopper/pull/387), [#398](https://github.com/Hancapo/HikariHopper/pull/398))
- The water reflects the sky and clouds, and rivers, river mouths, pools and fountains each have their own water, rivers flowing in their own colours. ([#383](https://github.com/Hancapo/HikariHopper/pull/383), [#384](https://github.com/Hancapo/HikariHopper/pull/384), [#388](https://github.com/Hancapo/HikariHopper/pull/388))
- The water's ripples, waves and highlights follow the game's own water tunings and the weather. ([#381](https://github.com/Hancapo/HikariHopper/pull/381))

#### Red Dead Redemption 2

- The start page names its install Standard, instead of the store it was installed from. ([#370](https://github.com/Hancapo/HikariHopper/pull/370))

### Fixed

- Files over 256 MB inside an RPF can be copied, extracted and dragged out. ([#391](https://github.com/Hancapo/HikariHopper/pull/391))
- Dragging files out of an RPF starts at once instead of freezing the window with many files, and Escape cancels the copy. ([#392](https://github.com/Hancapo/HikariHopper/pull/392))
- The 3D view keeps drawing after the window is minimized and restored. ([#364](https://github.com/Hancapo/HikariHopper/pull/364))
- The 3D viewer's keys work right after one of its menus is used, and a right click on another row of its parts panel opens that row's menu. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- Shader parameters… is greyed out for a geometry with nothing to edit, instead of opening an empty card. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- A search result or a folder opened in a new tab shows at once, without the start page fading out over it. ([#368](https://github.com/Hancapo/HikariHopper/pull/368))
- Changing Texture filtering in Settings applies to a world already open. ([#379](https://github.com/Hancapo/HikariHopper/pull/379))
- Title-bar menus opened over a world run their items when clicked. ([#338](https://github.com/Hancapo/HikariHopper/pull/338))
- Both worlds no longer drop models and their shadows while the camera moves, and their shadows no longer flicker with the camera still. ([#339](https://github.com/Hancapo/HikariHopper/pull/339), [#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Both worlds let go of the draw lists they've replaced, which piled up to 1.1 GB in two minutes of flying. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Decals, glass and other see-through surfaces can be selected in both worlds. ([#356](https://github.com/Hancapo/HikariHopper/pull/356))
- A right click in a world opens the selected model's menu instead of selecting what's under the pointer. ([#357](https://github.com/Hancapo/HikariHopper/pull/357))

#### GTA V

- The world has the grass of the game's 199 largest grass maps, which was missing. ([#396](https://github.com/Hancapo/HikariHopper/pull/396))
- The world draws its cables, fur grass lawns and the vehicle glass on props, which it left out. ([#348](https://github.com/Hancapo/HikariHopper/pull/348), [#349](https://github.com/Hancapo/HikariHopper/pull/349), [#350](https://github.com/Hancapo/HikariHopper/pull/350))
- Map glass, such as phone boxes, shop windows and glass roofs, is lit as the game lights it, in the 3D viewer and the world. ([#350](https://github.com/Hancapo/HikariHopper/pull/350), [#353](https://github.com/Hancapo/HikariHopper/pull/353))
- The water fogs, tints and reflects as the game's does, without the white blotches over open water or the white strips along shores. ([#380](https://github.com/Hancapo/HikariHopper/pull/380), [#388](https://github.com/Hancapo/HikariHopper/pull/388))
- Props are lit at night as the game lights them, instead of glowing orange under roofs. ([#355](https://github.com/Hancapo/HikariHopper/pull/355))
- Shiny surfaces under awnings and bridges and in doorways reflect as much as they should. ([#347](https://github.com/Hancapo/HikariHopper/pull/347))
- Trees and props cast their shadows at every distance. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))
- Trees show their leaves from both sides. ([#358](https://github.com/Hancapo/HikariHopper/pull/358))
- Freeway signs are lettered, and the grooves on interior walls are shaded instead of drawn as purple-blue strips. ([#359](https://github.com/Hancapo/HikariHopper/pull/359))
- Night-only lights can no longer be selected by day, when they aren't drawn. ([#356](https://github.com/Hancapo/HikariHopper/pull/356))

### Performance

- Both worlds fly more smoothly: a third fewer frames take over 20 ms, and the 85–100 ms frames and the 35–55 ms stutters as models are let go are gone. ([#371](https://github.com/Hancapo/HikariHopper/pull/371), [#372](https://github.com/Hancapo/HikariHopper/pull/372), [#373](https://github.com/Hancapo/HikariHopper/pull/373), [#374](https://github.com/Hancapo/HikariHopper/pull/374), [#375](https://github.com/Hancapo/HikariHopper/pull/375), [#377](https://github.com/Hancapo/HikariHopper/pull/377))
- Both worlds pause a third as long for garbage collection as they stream. ([#346](https://github.com/Hancapo/HikariHopper/pull/346))
- Both worlds let go of the models the camera left behind, so after a long flight the app holds 35% less memory and the GPU half as much. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Moving through a world allocates about 85% less memory, and standing still none. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Both worlds keep their models in about 130 MB less GPU memory after a flight over GTA V's city. ([#376](https://github.com/Hancapo/HikariHopper/pull/376))

#### GTA V

- Preparing the world the first time is 1.6× faster. ([#395](https://github.com/Hancapo/HikariHopper/pull/395))

#### Red Dead Redemption 2

- The world holds 967 MB less in memory at Valentine and puts 194 MB fewer textures on the GPU. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))

## [0.3.0] - 2026-11-20

### Added

- A World side for GTA V and Red Dead Redemption 2 tabs, reached from the status bar's switch, F6 or a game's globe on the start page, with the camera's coordinates in the address row and Back and Forward across both sides. ([#248](https://github.com/Hancapo/HikariHopper/pull/248), [#249](https://github.com/Hancapo/HikariHopper/pull/249), [#256](https://github.com/Hancapo/HikariHopper/pull/256), [#329](https://github.com/Hancapo/HikariHopper/pull/329))
- World indexes built in the background as a game opens and cached until its archives change, with a loading screen while they're not ready. ([#250](https://github.com/Hancapo/HikariHopper/pull/250), [#256](https://github.com/Hancapo/HikariHopper/pull/256))
- World streaming across the whole map through the games' own levels of detail, with full detail around the camera, dithered fades between levels and the sun's shadow. ([#251](https://github.com/Hancapo/HikariHopper/pull/251), [#252](https://github.com/Hancapo/HikariHopper/pull/252), [#257](https://github.com/Hancapo/HikariHopper/pull/257), [#262](https://github.com/Hancapo/HikariHopper/pull/262), [#263](https://github.com/Hancapo/HikariHopper/pull/263), [#265](https://github.com/Hancapo/HikariHopper/pull/265), [#266](https://github.com/Hancapo/HikariHopper/pull/266), [#270](https://github.com/Hancapo/HikariHopper/pull/270), [#272](https://github.com/Hancapo/HikariHopper/pull/272), [#273](https://github.com/Hancapo/HikariHopper/pull/273), [#275](https://github.com/Hancapo/HikariHopper/pull/275), [#276](https://github.com/Hancapo/HikariHopper/pull/276), [#277](https://github.com/Hancapo/HikariHopper/pull/277), [#278](https://github.com/Hancapo/HikariHopper/pull/278))
- Grass around the camera and lights after dark in both worlds, each light on at its own hours. ([#253](https://github.com/Hancapo/HikariHopper/pull/253), [#258](https://github.com/Hancapo/HikariHopper/pull/258))
- Picking in both worlds: a click outlines a placement, and a right click names it, opens its model, shows its model or map file in Files and copies its name or coordinates. ([#254](https://github.com/Hancapo/HikariHopper/pull/254), [#261](https://github.com/Hancapo/HikariHopper/pull/261))
- Water in both worlds, refracting and reflecting the scene: GTA V's ocean, lakes, pools and rivers from its own water data and shaders, and Red Dead Redemption 2's rivers and lakes. ([#260](https://github.com/Hancapo/HikariHopper/pull/260))
- Ambient occlusion in both worlds. ([#316](https://github.com/Hancapo/HikariHopper/pull/316))
- Worlds keep drawing under the title bar's menus, Settings and the other sheets. ([#327](https://github.com/Hancapo/HikariHopper/pull/327), [#328](https://github.com/Hancapo/HikariHopper/pull/328))
- Folders open with a game in a tab of their own, from File › Open folder… or by dropping them on the tab strip, keeping the game's keys, textures and search. ([#336](https://github.com/Hancapo/HikariHopper/pull/336))

#### GTA V

- Interiors with their default entity sets, each room lit by its own timecycle modifiers. ([#259](https://github.com/Hancapo/HikariHopper/pull/259), [#279](https://github.com/Hancapo/HikariHopper/pull/279))
- The sky, cloud hats, lens flare, light coronas and fog, from the game's own sky dome, textures, timecycle and visualsettings.dat. ([#289](https://github.com/Hancapo/HikariHopper/pull/289), [#290](https://github.com/Hancapo/HikariHopper/pull/290), [#291](https://github.com/Hancapo/HikariHopper/pull/291), [#292](https://github.com/Hancapo/HikariHopper/pull/292), [#294](https://github.com/Hancapo/HikariHopper/pull/294))
- Lighting by camera position, with Los Santos's city timecycle and the maps' timecycle boxes, and exposure adapting to the frame in view. ([#295](https://github.com/Hancapo/HikariHopper/pull/295), [#304](https://github.com/Hancapo/HikariHopper/pull/304))
- Models in the 3D viewer are lit by the lights they carry. ([#258](https://github.com/Hancapo/HikariHopper/pull/258))
- Tree shaders in the world and the 3D viewer: far billboards, camera-facing leaf cards, dithered cut-outs and light through the leaves. ([#297](https://github.com/Hancapo/HikariHopper/pull/297))
- Surfaces with the _texdecal and _vertdecal shaders paint their own decals, such as the graffiti on Vespucci beach's palm trunks. ([#302](https://github.com/Hancapo/HikariHopper/pull/302))

#### Red Dead Redemption 2

- Support alongside GTA V, set up from the start page and Settings, with its own mark on its tab and in the status bar. ([#237](https://github.com/Hancapo/HikariHopper/pull/237))
- Browsing, search and extraction for its archives, with folder and file names rebuilt from the names the game is known to use. ([#238](https://github.com/Hancapo/HikariHopper/pull/238), [#239](https://github.com/Hancapo/HikariHopper/pull/239))
- Texture dictionaries open, edit and save in the texture editor; those inside its read-only archives save through Save as. ([#240](https://github.com/Hancapo/HikariHopper/pull/240), [#241](https://github.com/Hancapo/HikariHopper/pull/241), [#274](https://github.com/Hancapo/HikariHopper/pull/274))
- Models open in the 3D viewer with the game's own materials, textured from its archetypes', parents' and high-definition dictionaries. ([#242](https://github.com/Hancapo/HikariHopper/pull/242), [#243](https://github.com/Hancapo/HikariHopper/pull/243), [#244](https://github.com/Hancapo/HikariHopper/pull/244))
- A model's own textures open and extract from its 3D viewer, and saved edits show on the model. ([#246](https://github.com/Hancapo/HikariHopper/pull/246), [#334](https://github.com/Hancapo/HikariHopper/pull/334))
- Collisions, by material, and navmeshes open in the 3D viewer. ([#245](https://github.com/Hancapo/HikariHopper/pull/245))
- Fragments list their parts by physics group and show a damaged state with only their breaking pieces swapped. ([#247](https://github.com/Hancapo/HikariHopper/pull/247))
- The day and night sky, sky lighting, exposure and filmic tone mapping, from its own timecycle and visualsettings.dat. ([#305](https://github.com/Hancapo/HikariHopper/pull/305), [#306](https://github.com/Hancapo/HikariHopper/pull/306), [#307](https://github.com/Hancapo/HikariHopper/pull/307), [#313](https://github.com/Hancapo/HikariHopper/pull/313), [#315](https://github.com/Hancapo/HikariHopper/pull/315))
- Aerial perspective, height fog, sunbeams, far haze and long-distance fog. ([#308](https://github.com/Hancapo/HikariHopper/pull/308), [#309](https://github.com/Hancapo/HikariHopper/pull/309), [#310](https://github.com/Hancapo/HikariHopper/pull/310), [#311](https://github.com/Hancapo/HikariHopper/pull/311), [#312](https://github.com/Hancapo/HikariHopper/pull/312))
- Colour grading, with its gradient filter, night-time blue shift, colour correction and weather colour tables. ([#314](https://github.com/Hancapo/HikariHopper/pull/314), [#330](https://github.com/Hancapo/HikariHopper/pull/330))

### Changed

- Extract all textures replaces Extract embedded textures in the 3D viewer and saves every texture a model is drawn with. ([#333](https://github.com/Hancapo/HikariHopper/pull/333))
- The 3D viewer shows edited textures on a model after each save in the texture editor, instead of once the editor closes. ([#334](https://github.com/Hancapo/HikariHopper/pull/334))
- Show in Explorer covers only files and folders on disk and is unavailable inside RPFs. ([#332](https://github.com/Hancapo/HikariHopper/pull/332))
- The parts panel's geometry badge reads Geometry. ([#331](https://github.com/Hancapo/HikariHopper/pull/331))
- Cut-outs such as fences, leaves and hair use the games' sub-sampled alpha in the worlds and the 3D viewer, with soft edges instead of a hard cut. ([#298](https://github.com/Hancapo/HikariHopper/pull/298), [#299](https://github.com/Hancapo/HikariHopper/pull/299))
- The 3D view paces its frames at a steady fraction of the display's refresh rate on fast and variable refresh displays. ([#271](https://github.com/Hancapo/HikariHopper/pull/271))
- The free camera turns by raw mouse motion, with the pointer hidden and held in the view while dragging. ([#267](https://github.com/Hancapo/HikariHopper/pull/267), [#269](https://github.com/Hancapo/HikariHopper/pull/269))

#### GTA V

- Lighting uses the open game's own timecycle and visualsettings.dat, artificial ambient included. ([#259](https://github.com/Hancapo/HikariHopper/pull/259), [#293](https://github.com/Hancapo/HikariHopper/pull/293))

### Fixed

- The 3D view keeps the display's frame rate when a frame starts late, instead of dropping to half of it. ([#255](https://github.com/Hancapo/HikariHopper/pull/255))
- Games and archives that open quickly fade in from the start page too. ([#231](https://github.com/Hancapo/HikariHopper/pull/231))
- Updates no longer leave temporary files in the app's folder. ([#232](https://github.com/Hancapo/HikariHopper/pull/232))

#### GTA V

- Night-only lamps, windows and signs light only during the night hours the game's visualsettings.dat sets, and metal and glass reflect their environment map. ([#296](https://github.com/Hancapo/HikariHopper/pull/296))
- Surfaces that paint their own decal render solid instead of see-through. ([#297](https://github.com/Hancapo/HikariHopper/pull/297))
- Files held by two archives are read from the one the game registers; Legacy's LOD pylons, poles and freight cars along the river are no longer magenta. ([#303](https://github.com/Hancapo/HikariHopper/pull/303))
- Models receive the timecycle's full up ambient on every surface, so their shadowed parts are no longer too dark, floors and ground most of all. ([#335](https://github.com/Hancapo/HikariHopper/pull/335))

## [0.2.1] - 2026-11-14

### Added

- Save a collision or a navmesh as another file from the 3D viewer. ([#226](https://github.com/Hancapo/HikariHopper/pull/226))
- The game loading screen fades out over the opened game. ([#222](https://github.com/Hancapo/HikariHopper/pull/222), [#223](https://github.com/Hancapo/HikariHopper/pull/223))
- A faint railway pattern drifts slowly behind the start page and the game loading screen. ([#203](https://github.com/Hancapo/HikariHopper/pull/203), [#213](https://github.com/Hancapo/HikariHopper/pull/213), [#221](https://github.com/Hancapo/HikariHopper/pull/221))
- A Graphics page in Settings, to turn anti-aliasing and bloom on or off and set the shadows and texture filtering for every viewer at once. ([#211](https://github.com/Hancapo/HikariHopper/pull/211))
- Render scale (75% to 200%) and reflection quality on the Graphics page. ([#212](https://github.com/Hancapo/HikariHopper/pull/212))
- Show an item, or the folder you're in, in Windows Explorer. ([#206](https://github.com/Hancapo/HikariHopper/pull/206))
- Rebuild or delete the texture and search indexes from a new Cache page in Settings, which shows how much each takes on disk. ([#204](https://github.com/Hancapo/HikariHopper/pull/204))

#### GTA V

- Fur grass and cables are drawn with the game's own shaders in the 3D viewer. ([#210](https://github.com/Hancapo/HikariHopper/pull/210))

### Changed

- The window's close mark matches the minimize and maximize marks. ([#224](https://github.com/Hancapo/HikariHopper/pull/224))
- The 3D viewer keeps the game's texture dictionaries it has read, so models sharing them read up to 6.8× faster: 6.8× for a map piece after another from its area, 3.4× for a map piece opened again, 1.5× for a vehicle opened again. ([#217](https://github.com/Hancapo/HikariHopper/pull/217))
- Reading a model for the 3D viewer is up to 2.7× faster: 2.7× for a vehicle (the Adder), whose scene is built 3.5× faster, 1.8× the first time in a session. ([#216](https://github.com/Hancapo/HikariHopper/pull/216))
- Settings lists its groups in a sidebar running the height of the dialog. ([#208](https://github.com/Hancapo/HikariHopper/pull/208))
- The footer text of Settings and About is in the app's font. ([#208](https://github.com/Hancapo/HikariHopper/pull/208))
- The 3D viewer's footer is taller, with its controls spaced evenly and a layers icon for the level of detail. ([#207](https://github.com/Hancapo/HikariHopper/pull/207))
- Shader values are called shader parameters. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))

#### GTA V

- Vehicle glass is shaded with the game's own glass shaders in the 3D viewer: tinted, dirty and reflecting the sky. ([#227](https://github.com/Hancapo/HikariHopper/pull/227))
- Legacy's V mark is sand instead of grey, so it no longer looks disabled next to Enhanced's green. ([#209](https://github.com/Hancapo/HikariHopper/pull/209))

### Fixed

- The 3D viewer no longer shows greyed-out model items, such as embedded textures, in the menus of collisions and navmeshes. ([#226](https://github.com/Hancapo/HikariHopper/pull/226))
- Menus in the 3D and text viewers switch as you point along the menu bar and work with the keyboard, as the explorer's do. ([#225](https://github.com/Hancapo/HikariHopper/pull/225))
- The start page no longer jumps up when the tab strip goes. ([#215](https://github.com/Hancapo/HikariHopper/pull/215))
- Opening a game from the start page no longer pushes the page down as it starts loading. ([#214](https://github.com/Hancapo/HikariHopper/pull/214))
- The shader parameters card stays open until it's closed. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))
- The shader parameters card shows where it belongs, no longer at its last place for a moment. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))
- The last tab no longer gets cut off as the tabs glide into place after one closes. ([#202](https://github.com/Hancapo/HikariHopper/pull/202))

#### GTA V

- DLC map pieces, Cayo Perico's island among them, get their textures in the 3D viewer: of 300 sampled island models, 69 are left with a texture missing, down from 209. ([#219](https://github.com/Hancapo/HikariHopper/pull/219))
- Vehicle mod parts and wheels get their vehicles' textures in the 3D viewer: of 300 sampled models, 34 are left with a texture missing, down from 114. ([#220](https://github.com/Hancapo/HikariHopper/pull/220))
- The 3D viewer finds a model's textures wherever the game holds them, such as a vehicle mod part's shared vehicle textures: of 400 sampled models, 12 are left with a texture missing, down from 141, and they read 3.5× faster. ([#218](https://github.com/Hancapo/HikariHopper/pull/218))

## [0.2.0] - 2026-11-12

### Added

- Edit and save text files in the text viewer, loose or inside RPFs. ([#180](https://github.com/Hancapo/HikariHopper/pull/180))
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

#### GTA V

- Vehicles opened from the game are painted in the 3D viewer as the game paints them. ([#173](https://github.com/Hancapo/HikariHopper/pull/173), [#184](https://github.com/Hancapo/HikariHopper/pull/184), [#197](https://github.com/Hancapo/HikariHopper/pull/197))
- Pick a vehicle's colour combination, or any of the game's colours for each paint slot, in the 3D viewer. ([#173](https://github.com/Hancapo/HikariHopper/pull/173), [#188](https://github.com/Hancapo/HikariHopper/pull/188), [#189](https://github.com/Hancapo/HikariHopper/pull/189))

### Changed

- Controls in the 3D viewer sit over the view and in its footer, in place of the toolbar. ([#153](https://github.com/Hancapo/HikariHopper/pull/153))
- Pick the time of day in the 3D viewer on a dial, in place of the slider. ([#154](https://github.com/Hancapo/HikariHopper/pull/154))
- Intact and damaged states and embedded textures are rows in the parts panel, in place of toolbar buttons. ([#152](https://github.com/Hancapo/HikariHopper/pull/152))
- Collision materials and navmesh colours are listed in the parts panel, where each can be hidden. ([#148](https://github.com/Hancapo/HikariHopper/pull/148))
- Ped parts are listed head to toe in the parts panel. ([#146](https://github.com/Hancapo/HikariHopper/pull/146))
- The shader values card opens only when asked for, not with every pick. ([#172](https://github.com/Hancapo/HikariHopper/pull/172))
- Reflections in the 3D viewer show the floor below the horizon. ([#175](https://github.com/Hancapo/HikariHopper/pull/175))
- Shadows in the 3D viewer are sharper close up. ([#163](https://github.com/Hancapo/HikariHopper/pull/163))
- Models open in the 3D viewer with the game's textures straight away. ([#164](https://github.com/Hancapo/HikariHopper/pull/164), [#193](https://github.com/Hancapo/HikariHopper/pull/193))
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

#### GTA V

- Metallic, matte and chrome paints look as they do in the game in the 3D viewer. ([#174](https://github.com/Hancapo/HikariHopper/pull/174))
- Indexing the game's textures again after its archives change is 2× faster (2.4× on Legacy). ([#187](https://github.com/Hancapo/HikariHopper/pull/187))

### Fixed

- Closing HikariHopper or a tab no longer loses unsaved changes: it asks first. ([#195](https://github.com/Hancapo/HikariHopper/pull/195))
- Changing an RPF in the game folder no longer fails right after the game opens. ([#185](https://github.com/Hancapo/HikariHopper/pull/185))
- Embedded textures open again after saving a model into its RPF. ([#194](https://github.com/Hancapo/HikariHopper/pull/194))
- Save as in the texture editor keeps the name you type, even with another extension. ([#199](https://github.com/Hancapo/HikariHopper/pull/199))
- Clicking the taskbar button minimizes HikariHopper. ([#143](https://github.com/Hancapo/HikariHopper/pull/143))
- Minimizing, restoring and maximizing animate as in other Windows 11 apps. ([#143](https://github.com/Hancapo/HikariHopper/pull/143))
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

#### GTA V

- Navmeshes from the DLC packs open in the 3D viewer. ([#144](https://github.com/Hancapo/HikariHopper/pull/144))

## [0.1.0] - 2026-11-09

### Added

- A 3D viewer for drawables (.ydr), fragments (.yft) and drawable dictionaries (.ydd), from Legacy and Enhanced. ([#91](https://github.com/Hancapo/HikariHopper/pull/91), [#94](https://github.com/Hancapo/HikariHopper/pull/94))
- Pick the time of day in the 3D viewer, with the sun and moon on the game's own path across the sky. ([#105](https://github.com/Hancapo/HikariHopper/pull/105), [#134](https://github.com/Hancapo/HikariHopper/pull/134))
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

#### GTA V

- Models in the 3D viewer are shaded with the game's own shaders, including their parallax and detail maps. ([#91](https://github.com/Hancapo/HikariHopper/pull/91), [#103](https://github.com/Hancapo/HikariHopper/pull/103), [#106](https://github.com/Hancapo/HikariHopper/pull/106), [#107](https://github.com/Hancapo/HikariHopper/pull/107))
- Vehicles in the 3D viewer are shaded with the game's vehicle shaders, liveries included. ([#98](https://github.com/Hancapo/HikariHopper/pull/98), [#99](https://github.com/Hancapo/HikariHopper/pull/99))
- Terrain in the 3D viewer is shaded with the game's terrain shaders. ([#101](https://github.com/Hancapo/HikariHopper/pull/101), [#104](https://github.com/Hancapo/HikariHopper/pull/104))
- Peds in the 3D viewer are shaded with the game's ped shaders, hair included. ([#139](https://github.com/Hancapo/HikariHopper/pull/139))
- Models in the 3D viewer are lit as in the game, with its sun, sky, shadows, reflections and bloom. ([#96](https://github.com/Hancapo/HikariHopper/pull/96), [#97](https://github.com/Hancapo/HikariHopper/pull/97), [#127](https://github.com/Hancapo/HikariHopper/pull/127))
- The 3D viewer finds a model's textures where the game does, mods' RPFs included. ([#94](https://github.com/Hancapo/HikariHopper/pull/94), [#102](https://github.com/Hancapo/HikariHopper/pull/102), [#122](https://github.com/Hancapo/HikariHopper/pull/122))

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

[Unreleased]: https://github.com/Hancapo/HikariHopper/compare/v0.4.0...HEAD
[0.4.0]: https://github.com/Hancapo/HikariHopper/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/Hancapo/HikariHopper/compare/v0.2.1...v0.3.0
[0.2.1]: https://github.com/Hancapo/HikariHopper/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/Hancapo/HikariHopper/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/Hancapo/HikariHopper/compare/v0.0.5...v0.1.0
[0.0.5]: https://github.com/Hancapo/HikariHopper/compare/v0.0.4...v0.0.5
[0.0.4]: https://github.com/Hancapo/HikariHopper/compare/v0.0.3...v0.0.4
[0.0.3]: https://github.com/Hancapo/HikariHopper/compare/v0.0.2...v0.0.3
[0.0.2]: https://github.com/Hancapo/HikariHopper/compare/v0.0.1...v0.0.2
[0.0.1]: https://github.com/Hancapo/HikariHopper/releases/tag/v0.0.1
