# Changelog

All notable changes to HikariHopper are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). Before 1.0, a minor version marks a new capability
(0.1.0 the 3D viewer, 0.2.0 editing models); every other release is a patch.

The changelog is release-oriented and uses a small fixed set of categories: `Added`, `Changed`, `Fixed`,
`Removed` and `Performance`. In each, the changes to the whole app come first, then each game's under its name.

## [Unreleased]

### Added

- Added **Tools → Hash Collider** to calculate JOAAT and Murmur64 hashes and find the names behind one hash or a whole list. It searches dictionaries and indexed names, joins words with the prefixes, suffixes, separators and letter case you choose, or generates strings from a set of characters. ([#690](https://github.com/Hancapo/HikariHopper/pull/690), [#716](https://github.com/Hancapo/HikariHopper/pull/716), [#726](https://github.com/Hancapo/HikariHopper/pull/726), [#728](https://github.com/Hancapo/HikariHopper/pull/728), [#729](https://github.com/Hancapo/HikariHopper/pull/729))
- Opened models, collisions and navmeshes in tabs of their own, with their parts on the right and the folder’s other models a Page Down away. Going back to a world from a file leaves it as it was, moved objects included. ([#552](https://github.com/Hancapo/HikariHopper/pull/552))
- Added a model’s skeleton beside its parts, in a panel now called Details: its bones as a tree, drawn as solid shapes over the model, where a click picks one. Under the tree are the bone’s tag, parent, position, rotation, scale and how far it can turn. ([#600](https://github.com/Hancapo/HikariHopper/pull/600))
- Added a model’s collision to the Details panel too: its shapes as a tree, drawn as lines over the model, where a click fills one. In GTA V their shape, materials, position, rotation, size and mass can be changed and saved, and RDR2’s models show their collision for the first time. ([#601](https://github.com/Hancapo/HikariHopper/pull/601), [#603](https://github.com/Hancapo/HikariHopper/pull/603), [#604](https://github.com/Hancapo/HikariHopper/pull/604))
- Opened texture dictionaries in tabs of their own, with the folder’s other dictionaries a button away beside the textures. The next one you open replaces a tab in italics; edit the dictionary or double-click its tab to keep it. ([#547](https://github.com/Hancapo/HikariHopper/pull/547), [#551](https://github.com/Hancapo/HikariHopper/pull/551), [#550](https://github.com/Hancapo/HikariHopper/pull/550), [#611](https://github.com/Hancapo/HikariHopper/pull/611))
- Found the texture dictionary a material takes its textures from: right-click a part of a model, on it or in its list, and pick one in Open texture. Its dictionary opens in another tab with that texture selected, whether it’s beside the model, in the game’s RPFs or in the project. ([#762](https://github.com/Hancapo/HikariHopper/pull/762))
- Opened text files in tabs of their own, so several can be open and edited at once. Ctrl+Page Down goes to the folder’s next one, and the folder’s text files are a button away beside the text. ([#554](https://github.com/Hancapo/HikariHopper/pull/554))
- Selected several objects in the world with Ctrl+click or Shift+click, to move, turn, scale and undo them as one. In GTA V you can also pick them in the list of maps, and delete them together. ([#561](https://github.com/Hancapo/HikariHopper/pull/561))
- Moved things already in the world the way new ones are placed: they follow the pointer over whatever is under it, the wheel turns them, and a click puts them down. Select something and press the button under the tools, or G twice. ([#638](https://github.com/Hancapo/HikariHopper/pull/638))
- Showed the angle of what you place or move in the world as the wheel turns it, on a dial round it with a tick at each step. An arrow keeps pointing the way it faces. ([#650](https://github.com/Hancapo/HikariHopper/pull/650))
- Added the world camera’s speed, its speed with Shift, its field of view and the mouse’s sensitivity to Settings → World, with a switch to look around without holding a button. The wheel still changes the speed, which now shows on the view for a moment. ([#643](https://github.com/Hancapo/HikariHopper/pull/643), [#649](https://github.com/Hancapo/HikariHopper/pull/649), [#651](https://github.com/Hancapo/HikariHopper/pull/651), [#653](https://github.com/Hancapo/HikariHopper/pull/653))
- Added limits of 30, 60, 90 and 120 FPS for the 3D views to Settings → Display, kept evenly paced on a display of any refresh rate. While another program is in front they draw 15 FPS, to leave it the GPU; a switch turns that off. ([#748](https://github.com/Hancapo/HikariHopper/pull/748))

#### GTA V

- Added the game’s 17 weathers to the world, from Extra Sunny to Halloween: each changes the light, the fog, the clouds, the wind and the sea. With nothing selected, pick one in the Inspector. ([#698](https://github.com/Hancapo/HikariHopper/pull/698))
- Added the Asset Browser under the world, with a picture and full name for each object, icons for its kind of model, collision and lights, and folders for what each object is, down to single things like doors, beds or toys, and for the favourites you star; a search that knows what things are, so “sofa” finds the couches too; and filters by size, lights, collision, interior, map area and DLC. Click the tab at the bottom left of the world view or press O to open or close it. ([#557](https://github.com/Hancapo/HikariHopper/pull/557), [#569](https://github.com/Hancapo/HikariHopper/pull/569), [#571](https://github.com/Hancapo/HikariHopper/pull/571), [#572](https://github.com/Hancapo/HikariHopper/pull/572), [#573](https://github.com/Hancapo/HikariHopper/pull/573), [#681](https://github.com/Hancapo/HikariHopper/pull/681), [#682](https://github.com/Hancapo/HikariHopper/pull/682), [#687](https://github.com/Hancapo/HikariHopper/pull/687), [#688](https://github.com/Hancapo/HikariHopper/pull/688), [#689](https://github.com/Hancapo/HikariHopper/pull/689))
- Played objects’ animations (.ycd), in the world and when you open their model: windmills turn, oil pumps nod, neon signs light up and water flows. In the 3D viewer, where the story’s collapses play too and a .ycd opens as a list of the objects it animates, a bar pauses them, drags through them, loops them and changes their speed. ([#691](https://github.com/Hancapo/HikariHopper/pull/691), [#692](https://github.com/Hancapo/HikariHopper/pull/692), [#693](https://github.com/Hancapo/HikariHopper/pull/693), [#696](https://github.com/Hancapo/HikariHopper/pull/696))
- Opened the game’s own maps to change them: right-click something in the world, or just move or delete it. Save writes a copy of the map with the rest of it untouched, along with the map of its low-detail model when that changes too. ([#560](https://github.com/Hancapo/HikariHopper/pull/560))
- Added the Inspector, where you type or drag the selected objects’ position, rotation, scale, LOD distance, ambient occlusion and tint, picked from the colours their model comes in, and set their flags, under the game’s own names or plainer ones (Settings → World). Select a YMAP to change its name, parent, flags, extents and physics dictionaries, with a button that works the extents out from what’s in it. ([#564](https://github.com/Hancapo/HikariHopper/pull/564), [#566](https://github.com/Hancapo/HikariHopper/pull/566), [#568](https://github.com/Hancapo/HikariHopper/pull/568), [#666](https://github.com/Hancapo/HikariHopper/pull/666), [#673](https://github.com/Hancapo/HikariHopper/pull/673), [#674](https://github.com/Hancapo/HikariHopper/pull/674))
- Listed everything in a YMAP under its own heading beside the world: MLO instances, car generators, grass and prop batches, LOD lights, timecycle modifiers and occluders, besides its entities. Pick one to see its box in the world and change it in the Inspector. ([#668](https://github.com/Hancapo/HikariHopper/pull/668), [#671](https://github.com/Hancapo/HikariHopper/pull/671), [#761](https://github.com/Hancapo/HikariHopper/pull/761))
- Drew a project’s own models, textures, object types, interiors and grass in the world, in its maps and in place of the game’s files of the same name. They have a folder in the Asset Browser, and what you change in them, here before saving or in another tool, shows in the world at once. ([#661](https://github.com/Hancapo/HikariHopper/pull/661), [#663](https://github.com/Hancapo/HikariHopper/pull/663), [#669](https://github.com/Hancapo/HikariHopper/pull/669), [#755](https://github.com/Hancapo/HikariHopper/pull/755), [#758](https://github.com/Hancapo/HikariHopper/pull/758))
- Kept your changes to the game’s own textures and models in the project: with one open, they show in the world before you save, and Save puts a copy in the mod’s folder and leaves the game’s RPFs alone. Open the file from the world or the Files side, change it, and press Ctrl+S there or back in the world. ([#756](https://github.com/Hancapo/HikariHopper/pull/756), [#767](https://github.com/Hancapo/HikariHopper/pull/767))
- Gave projects a file of their own in the mod’s folder, a small .hhproj made the first time the folder is opened, with their name, their game and DLC level, and files used from other folders. Change them in Project settings; the project opens in Legacy or Enhanced, at its DLC level, and its maps are saved for the edition its models and textures are for. ([#660](https://github.com/Hancapo/HikariHopper/pull/660), [#759](https://github.com/Hancapo/HikariHopper/pull/759), [#765](https://github.com/Hancapo/HikariHopper/pull/765))
- Converted a project from Legacy to Enhanced, or back: **Convert to Enhanced…** in the project’s menu makes its models, textures and particles for the other edition in a new folder, along with everything else in the mod. The original isn’t touched, models exported badly are repaired on the way, and any file that couldn’t be converted is listed with the reason. ([#766](https://github.com/Hancapo/HikariHopper/pull/766))
- Opened a mod’s folder as a project beside the world, or made a new one: its YMAPs show in the world, and its drawables, texture dictionaries, static collisions and other files are listed in a tree, a click from opening. New maps are saved into it, and files added or deleted there show up on their own. ([#659](https://github.com/Hancapo/HikariHopper/pull/659), [#664](https://github.com/Hancapo/HikariHopper/pull/664), [#665](https://github.com/Hancapo/HikariHopper/pull/665), [#677](https://github.com/Hancapo/HikariHopper/pull/677), [#718](https://github.com/Hancapo/HikariHopper/pull/718), [#760](https://github.com/Hancapo/HikariHopper/pull/760))
- Placed objects in the world and saved them as YMAPs. Click an object in the Asset Browser, then click where it goes, turning it with the wheel. Save them all from the project’s menu beside the world, or right-click one there to save it where you like. ([#559](https://github.com/Hancapo/HikariHopper/pull/559), [#576](https://github.com/Hancapo/HikariHopper/pull/576), [#652](https://github.com/Hancapo/HikariHopper/pull/652), [#658](https://github.com/Hancapo/HikariHopper/pull/658), [#676](https://github.com/Hancapo/HikariHopper/pull/676))
- Hung lamps, clocks, air conditioners and other things made for a wall by their back as you place them on one, with Placement set to Surface. Press R for any other object to choose which of its sides goes against the surface. ([#683](https://github.com/Hancapo/HikariHopper/pull/683), [#685](https://github.com/Hancapo/HikariHopper/pull/685))
- The Move tool is ready to drag each object as soon as you place it. To place several copies in a row, turn on Keep placing copies in Settings → World. Press Esc or right-click to stop. ([#578](https://github.com/Hancapo/HikariHopper/pull/578))
- Added the shadows of lamps and spotlights to the world, for the lights whose flags cast them. The Shadows setting turns them on and off with the sun’s. ([#586](https://github.com/Hancapo/HikariHopper/pull/586))
- Set flags, bunting, awnings, windsocks and air dancers moving in the wind, in the world and when you open their model. Lorries’ canvas, windsocks and parasol tops, which were missing, are drawn too. ([#654](https://github.com/Hancapo/HikariHopper/pull/654), [#655](https://github.com/Hancapo/HikariHopper/pull/655), [#656](https://github.com/Hancapo/HikariHopper/pull/656))

#### Red Dead Redemption 2

- Furnished the world’s buildings: saloons, stores, hotels and homes have everything that’s in them, lit as rooms by their own lamps and what comes in through the windows. ([#628](https://github.com/Hancapo/HikariHopper/pull/628))
- Played objects’ animations (.ycd), in the world and when you open their model: waterfalls run, and Strawberry’s water wheel, windmills, ceiling fans and factory engines turn. A .ycd opens as a list of the objects it animates, and the 3D viewer has the same bar as in GTA V to pause them and drag through them. ([#695](https://github.com/Hancapo/HikariHopper/pull/695), [#696](https://github.com/Hancapo/HikariHopper/pull/696))

#### The Witness

- Added The Witness: open its archive to see its textures, lightmaps and models, and press F6 to fly over the whole island, lit and coloured as in the game. The puzzles on the panels aren’t shown, as the game draws them in code. ([#599](https://github.com/Hancapo/HikariHopper/pull/599), [#605](https://github.com/Hancapo/HikariHopper/pull/605))

### Changed

- Reworked the grass of GTA V’s and RDR2’s worlds: it takes the light as in the games, where half its blades were nearly black, and sways and leans in gusts that roll over the fields. It thins out little by little with distance instead of ending, with up to twice the plants, and reaches up to 1.8× farther in GTA V. ([#701](https://github.com/Hancapo/HikariHopper/pull/701))
- Moved a model’s embedded textures into the Details panel, beside the model instead of over it. Picking one shows where the model uses it, a double-click opens it large, and in GTA V each change shows on the model at once and is undone and saved with it. ([#607](https://github.com/Hancapo/HikariHopper/pull/607), [#609](https://github.com/Hancapo/HikariHopper/pull/609))
- Moved Maps and Properties from the status bar to tabs on the left and right edges of the world view. The Asset Browser below the world and the Files and Details panels in the model viewer use the same compact tabs. ([#577](https://github.com/Hancapo/HikariHopper/pull/577))
- Moved the Select, Move, Rotate and Scale tools to a column on the left of the world view, apart from snapping at the top, and moved undo and redo to the Edit menu, which no longer lists the files’ commands there. ([#635](https://github.com/Hancapo/HikariHopper/pull/635), [#640](https://github.com/Hancapo/HikariHopper/pull/640))
- Gave the world’s tools Blender’s keys: G moves, R rotates, S scales, and W goes back to selecting. W and S take their tool when tapped, and fly the camera when held, as A, D, Q and E do. ([#636](https://github.com/Hancapo/HikariHopper/pull/636), [#648](https://github.com/Hancapo/HikariHopper/pull/648), [#715](https://github.com/Hancapo/HikariHopper/pull/715))
- Took the keyboard shortcuts out of the tooltips, which now just say what each button does. They’re all in Help → Keyboard shortcuts. ([#639](https://github.com/Hancapo/HikariHopper/pull/639))
- Tidied the world’s right-click menu: what you do most comes first, and copying and finding its files are in submenus. It opens right at the pointer. ([#679](https://github.com/Hancapo/HikariHopper/pull/679), [#680](https://github.com/Hancapo/HikariHopper/pull/680))
- Gave the lists you choose from a cleaner look across the app: rows from edge to edge, lined up with their field, with the current choice lit. ([#644](https://github.com/Hancapo/HikariHopper/pull/644))
- Gave every dialog the same look and button order, with an icon on those that ask something and no labels where a field speaks for itself. Delete now says whether files go to the Recycle Bin or are removed from their archive. ([#736](https://github.com/Hancapo/HikariHopper/pull/736))
- Made every menu look and work the same: what can’t be used is faded, icon included, and the arrow keys and Enter work in the menus of the world, the Details panel and the tabs too. ([#742](https://github.com/Hancapo/HikariHopper/pull/742))
- Gave every dropdown the same font, height and arrow, in the dialogs, the Inspector and the Details panel. Those of a collision’s shape and materials now open from the keyboard too. ([#743](https://github.com/Hancapo/HikariHopper/pull/743))
- Made the section names easier to read, with the same font, size and colour in Settings, the dialogs, the menus and the panels. ([#744](https://github.com/Hancapo/HikariHopper/pull/744))
- Lined up the buttons with the fields beside them in the dialogs and the panels, where they came in six heights. ([#745](https://github.com/Hancapo/HikariHopper/pull/745))
- Gave the model viewer’s Details panel the look of the world’s panels: the same background, lists and header, with buttons to go to a bone or a collision shape, and to hide the shape. ([#746](https://github.com/Hancapo/HikariHopper/pull/746))
- Separated the orientation of the world’s move, rotate and scale handles from snapping, with an arrow of its own to choose World or Local. ([#646](https://github.com/Hancapo/HikariHopper/pull/646))
- Showed the commit a dev build was made from, such as “dev f8159a25”, where it used to give the last release’s number. ([#702](https://github.com/Hancapo/HikariHopper/pull/702))

#### Red Dead Redemption 2

- Added the game’s own clouds to the world’s sky, lit by the sun and moon at every hour, with their shadows moving over the land. The world is shown in the game’s sunny weather now, as the clear one it had before has none. ([#621](https://github.com/Hancapo/HikariHopper/pull/621))
- Painted walls, roads and pavements in the world with both of their materials, as the game does: plaster worn down to the brick, wheel tracks in the mud, and dirt over the stones. ([#633](https://github.com/Hancapo/HikariHopper/pull/633))
- Gave cobbles, slabs, brick and mud in the world their real depth, from the same height maps the game uses, with the shade each stone casts on the next. ([#634](https://github.com/Hancapo/HikariHopper/pull/634))
- Balanced the sun and the sky over the world as the game does, and lit it by the glow of the sky round the sun too. A clear day doesn’t burn out the ground any more, its shade has more colour, and the sun still lights the land for a while after it sets. ([#622](https://github.com/Hancapo/HikariHopper/pull/622))
- Lit the shade of the world as the game does: the sky’s light by how open each place is to it, and the colour the ground around sends back. Walls out of the sun aren’t blue any more, and corners, alleys and porches are darker than open ground. ([#616](https://github.com/Hancapo/HikariHopper/pull/616))
- Lit the world by its lamps as the game does, by how each one fades and which side of the walls it’s on. Streets, porches and stations are bright at night, where most lamps barely lit the ground before. ([#627](https://github.com/Hancapo/HikariHopper/pull/627))
- Lit rooms, porches and the streets between houses in the world by the game’s own finer map of how open each place is. Interiors aren’t lit like the street outside any more. ([#623](https://github.com/Hancapo/HikariHopper/pull/623))
- Lit leaves as the game does: the sun shows through them from behind, more or less by the tree, and their shine and occlusion are read from the right maps. Trees aren’t nearly black against the light any more. ([#617](https://github.com/Hancapo/HikariHopper/pull/617))
- Made water, metal and polished wood reflect the sky as it is, down to the glow round the sun, rather than one colour a side. Shaded corners no longer shine with a sky they can’t see. ([#618](https://github.com/Hancapo/HikariHopper/pull/618))
- Reflected the clouds in lakes, metal and polished wood, and counted their light in the shade, which is less blue on a cloudy day. ([#629](https://github.com/Hancapo/HikariHopper/pull/629), [#704](https://github.com/Hancapo/HikariHopper/pull/704))
- Exposed each part of the world for the light around it, and gave it the game’s own soft bloom. Shade is easier to see into on a bright day, and the moon is a disc again instead of a white glare. ([#619](https://github.com/Hancapo/HikariHopper/pull/619))
- Smoothed the world over several frames, as the game does but without its blur: leaves, fences and wires have clean edges instead of dots, and hold still while you look at them. Turn it off with Anti-aliasing in Settings → Graphics. ([#620](https://github.com/Hancapo/HikariHopper/pull/620), [#630](https://github.com/Hancapo/HikariHopper/pull/630))

### Fixed

- Fixed the whole app sometimes freezing for good while a world was open, such as when opening a model from it. ([#598](https://github.com/Hancapo/HikariHopper/pull/598))
- Fixed the whole app freezing while another program, such as a game, keeps the graphics card busy. The 3D view still gets choppy then, but menus and buttons keep working. ([#558](https://github.com/Hancapo/HikariHopper/pull/558))
- Fixed the light of a lamp staying behind while you move it in the world, and lamps not lighting anything until they’re placed. ([#575](https://github.com/Hancapo/HikariHopper/pull/575))
- Fixed tooltips cut off or hidden by the 3D view, such as those of the world’s toolbar. Buttons that are only an icon, such as Back, Refresh and New tab, now all have one. ([#565](https://github.com/Hancapo/HikariHopper/pull/565))
- Fixed tooltips never opening while the frame rate was unlocked and a 3D view was open. ([#567](https://github.com/Hancapo/HikariHopper/pull/567))
- Fixed the menus not opening file and folder dialogs over a 3D view, such as Save as, Extract all textures and Open. ([#610](https://github.com/Hancapo/HikariHopper/pull/610))
- Fixed keyboard shortcuts doing nothing after clicking a button over the world, until you clicked the world again. ([#647](https://github.com/Hancapo/HikariHopper/pull/647))
- Fixed the world dropping to a few frames a second and leaving models out after flying over a lot of it. ([#705](https://github.com/Hancapo/HikariHopper/pull/705))

#### GTA V

- Fixed models made by some exporters not saving, and their changes not showing in the world. What the exporter got wrong, such as broken collision data, is repaired as the model opens; the file changes only when you save it. ([#757](https://github.com/Hancapo/HikariHopper/pull/757))
- Fixed the world showing objects the game only has at other hours or in other weathers, such as open and shut market stalls in the same place. 45 of the game’s YMAPs now come and go with the hour and the weather. ([#720](https://github.com/Hancapo/HikariHopper/pull/720))
- Fixed the world drawing every version of a place at once, such as O’Neil’s farm whole and burnt. Of the YMAPs only scripts load, it now shows those the game has on as it starts, read from its own script. With nothing selected, the Inspector has a check box to show the others, and one each for Cayo Perico and North Yankton, which are in the same place. ([#721](https://github.com/Hancapo/HikariHopper/pull/721), [#722](https://github.com/Hancapo/HikariHopper/pull/722))
- Fixed the city being dark from afar at night with the DLCs on: their 51,681 LOD lights were all missing. ([#723](https://github.com/Hancapo/HikariHopper/pull/723))
- Fixed the YMAPs only scripts load having no LOD lights: Cayo Perico, North Yankton, the mansions and the aircraft carrier light up at night. ([#724](https://github.com/Hancapo/HikariHopper/pull/724))
- Fixed the sea turning white after the app stalls for a moment, and staying so for minutes at a high frame rate. ([#697](https://github.com/Hancapo/HikariHopper/pull/697))
- Fixed interiors being too dark or tinted: their walls, floors and ceilings now take the light of the room and its lamps. The view’s exposure, fog and bloom follow the room you’re in, too. ([#590](https://github.com/Hancapo/HikariHopper/pull/590))
- Fixed a crash in the shader parameters when clicking a value while typing in another. ([#608](https://github.com/Hancapo/HikariHopper/pull/608))
- Fixed most .yft files failing to save: nearly every vehicle, tuning part and prop from GTA V’s updates did. ([#603](https://github.com/Hancapo/HikariHopper/pull/603))
- Fixed the wheels of vehicles and the cylinders of props missing from collisions. ([#601](https://github.com/Hancapo/HikariHopper/pull/601))
- Fixed square dark patches on the ground at night in the world where there are many lamps, such as Vinewood. ([#589](https://github.com/Hancapo/HikariHopper/pull/589))
- Fixed dirt and baked shadows looking inverted, such as the black walls of Los Santos Customs. ([#591](https://github.com/Hancapo/HikariHopper/pull/591))
- Fixed nearly half of the world’s objects and lamps being there twice with the online updates, which made some rooms too bright. The world also draws up to 1.2× faster and uses less memory. ([#592](https://github.com/Hancapo/HikariHopper/pull/592))

#### Red Dead Redemption 2

- Fixed the blue haze over everything dark near the camera in the world, such as the inside of rooms and barns. ([#624](https://github.com/Hancapo/HikariHopper/pull/624))
- Fixed white wheel tracks on the world’s roads, and red and dark rings on porches and in the sky. ([#625](https://github.com/Hancapo/HikariHopper/pull/625))
- Fixed patches of gravel and dirt ending in hard, straight edges on the world’s roads, and too much litter on them. ([#632](https://github.com/Hancapo/HikariHopper/pull/632))
- Fixed the magenta and black checkerboard some things were drawn with in the world, such as the logos on barrels. ([#631](https://github.com/Hancapo/HikariHopper/pull/631))
- Fixed the app closing when a tab goes from RDR2’s world to another game’s. ([#706](https://github.com/Hancapo/HikariHopper/pull/706))

#### Watch Dogs

- Fixed holes at street corners, and sidewalks, curbs, walls and fences on the wrong side of some streets. ([#597](https://github.com/Hancapo/HikariHopper/pull/597))

### Performance

- Made worlds show all their detail 2 to 3 times sooner when you go somewhere new, and keep up better when you fly fast. ([#593](https://github.com/Hancapo/HikariHopper/pull/593))
- Made worlds load their detail about 3× sooner at the display’s refresh rate, and as soon with a frame rate limit or in the background, where it took up to 14× longer. They load between frames now, not as part of them. ([#749](https://github.com/Hancapo/HikariHopper/pull/749))
- Made worlds draw up to 3× faster in RDR2, 1.5× in Watch Dogs and 1.3× in GTA V, by leaving out what’s hidden behind walls and hills. Streets gain the most, wide views the least. ([#595](https://github.com/Hancapo/HikariHopper/pull/595))
- Made moving through worlds up to 2.2× faster in Watch Dogs, 1.9× in GTA V and 1.5× in RDR2, with fewer hitches while flying. ([#596](https://github.com/Hancapo/HikariHopper/pull/596))
- Made Optimize 12× faster for textures. ([#725](https://github.com/Hancapo/HikariHopper/pull/725), [#727](https://github.com/Hancapo/HikariHopper/pull/727))
- Made RDR2’s world draw up to 1.4× faster and Optimize 2× faster for BC1 and BC3 textures, by using the processor’s AVX2 instructions, which the app now requires. ([#751](https://github.com/Hancapo/HikariHopper/pull/751), [#754](https://github.com/Hancapo/HikariHopper/pull/754))
- Made worlds draw about 1.15× faster in GTA V and 1.08× in RDR2 while the camera moves, by working out what’s hidden on several cores at once. ([#752](https://github.com/Hancapo/HikariHopper/pull/752))
- Made the app 8 MB smaller on disk, and lighter in memory, by packing its shaders 6× tighter and unpacking only those of the games you open. ([#750](https://github.com/Hancapo/HikariHopper/pull/750))
- Sped up switching levels of detail and counting visible triangles, vertices and edges in the model viewer. ([#587](https://github.com/Hancapo/HikariHopper/pull/587))
- Took out nearly all the stutter while flying through GTA V’s world: the longest wait between frames over the city is about 5× shorter. ([#707](https://github.com/Hancapo/HikariHopper/pull/707), [#709](https://github.com/Hancapo/HikariHopper/pull/709), [#710](https://github.com/Hancapo/HikariHopper/pull/710), [#711](https://github.com/Hancapo/HikariHopper/pull/711), [#712](https://github.com/Hancapo/HikariHopper/pull/712))
- Reduced memory allocations when streaming the world and updating grass as the camera moves. ([#587](https://github.com/Hancapo/HikariHopper/pull/587))

#### GTA V

- Made moving and turning the camera in the world up to 1.4× faster with the frame rate unlocked. ([#585](https://github.com/Hancapo/HikariHopper/pull/585))
- Made the world change its DLC level about 4× sooner the first time a level is picked, and 1.5× sooner after that. ([#763](https://github.com/Hancapo/HikariHopper/pull/763), [#764](https://github.com/Hancapo/HikariHopper/pull/764))

#### Red Dead Redemption 2

- Made the world show all its detail about 5× sooner when you go somewhere new. It uses more memory while you travel. ([#594](https://github.com/Hancapo/HikariHopper/pull/594))
- Made the world show half its detail in half the time when you go somewhere new, by decrypting and unpacking the game’s files about 5× faster. ([#753](https://github.com/Hancapo/HikariHopper/pull/753))

## [0.5.1] - 2026-12-25

### Added

#### Watch Dogs

- Added street lamps and spotlights that illuminate nearby surfaces in the world viewer. Street lamps switch on at dusk. ([#514](https://github.com/Hancapo/HikariHopper/pull/514))

### Changed

#### Watch Dogs

- Matched the world viewer’s sky, clouds, fog and exposure to the game’s clear weather at every hour. ([#516](https://github.com/Hancapo/HikariHopper/pull/516))
- Lit shaded streets and buildings in the world viewer with the game’s own ambient light, including light bounced off nearby surfaces. ([#517](https://github.com/Hancapo/HikariHopper/pull/517))

### Fixed

- Fixed changes to a game’s archives failing once its world had been opened. The world reloads with your changes the next time you show it. ([#523](https://github.com/Hancapo/HikariHopper/pull/523))
- Fixed the app closing when a model couldn’t be saved. It now says why and keeps your changes. ([#524](https://github.com/Hancapo/HikariHopper/pull/524))
- Fixed the world viewer freezing after long flights. ([#525](https://github.com/Hancapo/HikariHopper/pull/525))
- Fixed graphics errors closing the whole app. The 3D view now stops and says why. ([#537](https://github.com/Hancapo/HikariHopper/pull/537))
- Kept the selection on a visible texture after deleting one from a filtered list. ([#510](https://github.com/Hancapo/HikariHopper/pull/510))
- Fixed compressed files disappearing from size-filtered searches when subfolders were included. ([#511](https://github.com/Hancapo/HikariHopper/pull/511))
- Made Refresh show what other programs changed in an open archive. Tabs also update when the archive they show is replaced. ([#526](https://github.com/Hancapo/HikariHopper/pull/526))
- Stopped replacing a read-only file from leaving a backup copy behind, which blocked replacing it again. ([#527](https://github.com/Hancapo/HikariHopper/pull/527))
- Added a warning before deleting files the Recycle Bin can’t hold. They were deleted for good without asking. ([#528](https://github.com/Hancapo/HikariHopper/pull/528))
- Fixed tabs staying in memory when they were closed during a search or after showing the world. ([#529](https://github.com/Hancapo/HikariHopper/pull/529))
- Fixed search results showing old file sizes after a file changed. ([#530](https://github.com/Hancapo/HikariHopper/pull/530))
- Fixed quality loss when replacing a texture with a DDS that differs only in its sRGB setting. Its pixels are now kept as they are. ([#532](https://github.com/Hancapo/HikariHopper/pull/532))
- Fixed Reset not restoring a shader value after a change was applied to the selected part only. ([#533](https://github.com/Hancapo/HikariHopper/pull/533))
- Fixed text files with a wrong encoding mark losing characters when saved. ([#534](https://github.com/Hancapo/HikariHopper/pull/534))
- Stopped extracting a texture from overwriting a file you didn’t pick. ([#535](https://github.com/Hancapo/HikariHopper/pull/535))
- Fixed missing texture thumbnails after undoing a change while they were loading. ([#536](https://github.com/Hancapo/HikariHopper/pull/536))
- Fixed the model viewer freezing while it extracts textures. ([#538](https://github.com/Hancapo/HikariHopper/pull/538))
- Fixed files dragged or copied out of an archive disappearing before Windows had finished copying them. ([#539](https://github.com/Hancapo/HikariHopper/pull/539))
- Fixed changes to an archive sometimes failing with “Access to the path is denied”. ([#542](https://github.com/Hancapo/HikariHopper/pull/542))

#### Red Dead Redemption 2

- Fixed renaming or replacing an archive failing after you had looked inside it. ([#543](https://github.com/Hancapo/HikariHopper/pull/543))
- Stopped an edit from changing or deleting multiple archive entries that share a path. ([#507](https://github.com/Hancapo/HikariHopper/pull/507))
- Fixed archive saves reporting a failure when only the local filename list couldn’t be updated. ([#508](https://github.com/Hancapo/HikariHopper/pull/508))

#### Watch Dogs

- Fixed sidewalks at street corners and traffic islands spilling onto the road or leaving holes in the world viewer. Sidewalks and curbs no longer sit too high, and thin gaps between merging roads are closed. ([#520](https://github.com/Hancapo/HikariHopper/pull/520))
- Fixed lamps, signs and light beams showing as solid black shapes by day. Decals now blend into what’s behind them, and fences and girders show their gaps. ([#518](https://github.com/Hancapo/HikariHopper/pull/518))
- Fixed steps in the road where streets meet intersections in the world viewer. Roads now curve up towards the middle, as in the game. ([#519](https://github.com/Hancapo/HikariHopper/pull/519))
- Fixed the world viewer loading outdated files after a game update or a new mod. ([#512](https://github.com/Hancapo/HikariHopper/pull/512))
- Fixed stretched and misaligned sidewalk textures in the world viewer. ([#513](https://github.com/Hancapo/HikariHopper/pull/513))
- Fixed terrain covering walkways, steps and building entrances in the world viewer. ([#515](https://github.com/Hancapo/HikariHopper/pull/515))

### Removed

- Removed the “Click a placement to select it” hint from the world viewer. The readout now shows only while something is selected. ([#546](https://github.com/Hancapo/HikariHopper/pull/546))

### Performance

- Made copying and extracting search results up to 40× faster when many are in the same folder. ([#531](https://github.com/Hancapo/HikariHopper/pull/531))

#### GTA V

- Made the world open 1.3× faster after the first time. ([#540](https://github.com/Hancapo/HikariHopper/pull/540))

#### Red Dead Redemption 2

- Made towns stream in up to 2.3× faster in the world viewer. ([#522](https://github.com/Hancapo/HikariHopper/pull/522))
- Made the world open 2× faster after the first time. ([#541](https://github.com/Hancapo/HikariHopper/pull/541))

#### Watch Dogs

- Made the world stream in 4× faster. ([#521](https://github.com/Hancapo/HikariHopper/pull/521))

## [0.5.0] - 2026-12-22

### Added

- Added a move tool to the world viewer. You can undo changes during the session, and the original map stays untouched. ([#422](https://github.com/Hancapo/HikariHopper/pull/422))
- Added rotation, scaling and snapping to the world viewer. ([#423](https://github.com/Hancapo/HikariHopper/pull/423))
- Added a toolbar to the world viewer and a readout of the selected object’s position, rotation or scale. ([#421](https://github.com/Hancapo/HikariHopper/pull/421))
- Made Esc clear the selection in the world viewer. ([#500](https://github.com/Hancapo/HikariHopper/pull/500))
- Added Explorer bookmarks for folders and locations inside archives. Middle-click a bookmark to open it in a new tab. ([#490](https://github.com/Hancapo/HikariHopper/pull/490), [#493](https://github.com/Hancapo/HikariHopper/pull/493))
- Added filters for file type and size to Explorer search. ([#495](https://github.com/Hancapo/HikariHopper/pull/495))
- Added Open recent to the File menu. It remembers the last 10 files across sessions, including files inside archives. ([#494](https://github.com/Hancapo/HikariHopper/pull/494))
- Added Reopen closed tab to the Explorer tab menu. You can restore the last 10 tabs, one at a time. ([#491](https://github.com/Hancapo/HikariHopper/pull/491))
- Added a search box to filter textures by name. ([#483](https://github.com/Hancapo/HikariHopper/pull/483))
- Added filters for texture format, resolution, alpha and mipmaps. ([#487](https://github.com/Hancapo/HikariHopper/pull/487))
- Added texture sorting by name, resolution, format or file size. Sorting leaves the saved order unchanged. ([#484](https://github.com/Hancapo/HikariHopper/pull/484))
- Marked unsaved textures with a dot and added a filter to show just those textures. Renaming a texture no longer interrupts its preview. ([#489](https://github.com/Hancapo/HikariHopper/pull/489))
- Added a lock to keep zoom and pan in place when switching textures. ([#488](https://github.com/Hancapo/HikariHopper/pull/488))

#### Red Dead Redemption 2

- Added support for creating and editing RPF archives. You can add, rename and delete files and save edits directly inside an archive. ([#438](https://github.com/Hancapo/HikariHopper/pull/438))

#### Watch Dogs

- Added read-only support for the 2014 PC game. You can browse and search archives, preview textures and models, and fly through Chicago. ([#482](https://github.com/Hancapo/HikariHopper/pull/482), [#492](https://github.com/Hancapo/HikariHopper/pull/492), [#497](https://github.com/Hancapo/HikariHopper/pull/497), [#498](https://github.com/Hancapo/HikariHopper/pull/498), [#499](https://github.com/Hancapo/HikariHopper/pull/499), [#502](https://github.com/Hancapo/HikariHopper/pull/502), [#503](https://github.com/Hancapo/HikariHopper/pull/503), [#504](https://github.com/Hancapo/HikariHopper/pull/504))
- Made the sky, fog and city lights change with the time of day. Added moving foliage and reflections on the water. ([#496](https://github.com/Hancapo/HikariHopper/pull/496))

### Changed

- Disabled the options to create archives and texture dictionaries in unsupported locations. ([#436](https://github.com/Hancapo/HikariHopper/pull/436), [#479](https://github.com/Hancapo/HikariHopper/pull/479))

### Fixed

- Stopped texture previews from hiding errors after a failed extraction. ([#469](https://github.com/Hancapo/HikariHopper/pull/469))

#### Red Dead Redemption 2

- Fixed renamed textures losing their usage and tile mode when saved. ([#439](https://github.com/Hancapo/HikariHopper/pull/439))

## [0.4.1] - 2026-12-06

### Added

- Made the 3D viewer show models with their HD textures, as the games swap them in up close. ([#420](https://github.com/Hancapo/HikariHopper/pull/420))
- Made search results draggable out of the app like any other files. ([#414](https://github.com/Hancapo/HikariHopper/pull/414))
- Added a log of what the app does, with the details of any error or crash, kept for two weeks. Help opens its folder. ([#405](https://github.com/Hancapo/HikariHopper/pull/405), [#407](https://github.com/Hancapo/HikariHopper/pull/407))
- Added a performance overlay to the 3D views, showing the frame rate, GPU and CPU usage, video memory and the camera's angle. ([#403](https://github.com/Hancapo/HikariHopper/pull/403), [#425](https://github.com/Hancapo/HikariHopper/pull/425))

#### GTA V

- Made lights flash as in the game: candles flicker, neon buzzes, and alarms and signs blink. ([#410](https://github.com/Hancapo/HikariHopper/pull/410))
- Made lights project their textures, as the game's lamps and spotlights do. ([#411](https://github.com/Hancapo/HikariHopper/pull/411))

### Changed

- Made the search box say where it searches: this folder, this RPF or the whole game. While searching, an X beside it leaves the search. ([#413](https://github.com/Hancapo/HikariHopper/pull/413))
- Made the world keep at most half the graphics card's memory, so cards with less than 8 GB no longer run out. ([#417](https://github.com/Hancapo/HikariHopper/pull/417))
- Let a selection box start from a row past its name, or from anywhere with Alt held. ([#418](https://github.com/Hancapo/HikariHopper/pull/418))
- Made sorting by size list the largest files first. ([#419](https://github.com/Hancapo/HikariHopper/pull/419))

#### GTA V

- Made the world open at the base game until another DLC level is picked. ([#408](https://github.com/Hancapo/HikariHopper/pull/408))

### Fixed

- Greyed out the Edit and View menus' file commands while a tab shows its world. ([#404](https://github.com/Hancapo/HikariHopper/pull/404))

#### GTA V

- Fixed the world crashing after a few minutes of drawing water at a high frame rate. ([#406](https://github.com/Hancapo/HikariHopper/pull/406))
- Made lights come on and fade out as in the game, and kept an interior's light inside it. ([#409](https://github.com/Hancapo/HikariHopper/pull/409))
- Named the DLC level menu's three newest levels instead of showing their folders. ([#402](https://github.com/Hancapo/HikariHopper/pull/402))

### Performance

- Made rooms full of lights draw 2× faster, and city streets at night 1.5× faster. ([#412](https://github.com/Hancapo/HikariHopper/pull/412))
- Made a game opened only for its files use about 15× less memory. ([#415](https://github.com/Hancapo/HikariHopper/pull/415))

## [0.4.0] - 2026-12-03

### Added

- Added a tab menu on a right click, to duplicate the tab or close it, the others or those to its right. ([#368](https://github.com/Hancapo/HikariHopper/pull/368))
- Made undo and redo in the 3D viewer cover embedded texture changes as well as shader parameters, in the order they were made. ([#366](https://github.com/Hancapo/HikariHopper/pull/366))
- Added a setting to unlock the 3D views' frame rate, drawing as fast as the GPU can instead of in step with the display. ([#360](https://github.com/Hancapo/HikariHopper/pull/360))

#### GTA V

- Added the DLC packs' map changes to the world, Cayo Perico among them, and let it be shown at any DLC level from the base game to the latest update. ([#394](https://github.com/Hancapo/HikariHopper/pull/394))
- Made the city and street lights glow at night out to the horizon. ([#351](https://github.com/Hancapo/HikariHopper/pull/351))
- Made the distant city lights light the ground and buildings around the camera. ([#352](https://github.com/Hancapo/HikariHopper/pull/352))
- Added far-off traffic driving along the roads at night, headlights coming and tail-lights going. ([#354](https://github.com/Hancapo/HikariHopper/pull/354))

### Changed

- Made the 3D views draw with Direct3D 12 directly, instead of through WebGPU. ([#342](https://github.com/Hancapo/HikariHopper/pull/342), [#343](https://github.com/Hancapo/HikariHopper/pull/343), [#344](https://github.com/Hancapo/HikariHopper/pull/344), [#345](https://github.com/Hancapo/HikariHopper/pull/345), [#361](https://github.com/Hancapo/HikariHopper/pull/361), [#362](https://github.com/Hancapo/HikariHopper/pull/362), [#378](https://github.com/Hancapo/HikariHopper/pull/378), [#399](https://github.com/Hancapo/HikariHopper/pull/399))
- Made embedded textures edited from the 3D viewer save with its other changes, a fragment's or a drawable dictionary's too. ([#365](https://github.com/Hancapo/HikariHopper/pull/365))
- Gave Settings its own Display and Graphics groups, with the graphics card the 3D views draw with under Display. ([#382](https://github.com/Hancapo/HikariHopper/pull/382))
- Made Open model, from a right click in a world, open the model in a new tab beside the world's. ([#390](https://github.com/Hancapo/HikariHopper/pull/390))
- Listed every game under its own heading in File › Open game, as the start page does. ([#367](https://github.com/Hancapo/HikariHopper/pull/367))
- Made the start page list only the games to open. ([#369](https://github.com/Hancapo/HikariHopper/pull/369))
- Added an icon beside each item of the title bar's menus. ([#393](https://github.com/Hancapo/HikariHopper/pull/393))
- Grouped each version's changes in this changelog by game, the whole app's first. ([#397](https://github.com/Hancapo/HikariHopper/pull/397))

#### GTA V

- Made the water near the camera swell with the game's waves. ([#386](https://github.com/Hancapo/HikariHopper/pull/386))
- Made the waves foam where they crest, washing up the beaches only where they break. ([#387](https://github.com/Hancapo/HikariHopper/pull/387), [#398](https://github.com/Hancapo/HikariHopper/pull/398))
- Made the water's ripples drift as the game's do. ([#385](https://github.com/Hancapo/HikariHopper/pull/385))
- Made the water reflect the sky and clouds. ([#384](https://github.com/Hancapo/HikariHopper/pull/384))
- Gave rivers, river mouths, pools and fountains their own water, as in the game. ([#383](https://github.com/Hancapo/HikariHopper/pull/383))
- Added foam to rivers and shores, and made rivers flow in their own colours along their currents. ([#388](https://github.com/Hancapo/HikariHopper/pull/388))
- Made the water's ripples, waves and highlights follow the game's own water tunings and the weather. ([#381](https://github.com/Hancapo/HikariHopper/pull/381))

#### Red Dead Redemption 2

- Named the start page's install Standard, instead of the store it came from. ([#370](https://github.com/Hancapo/HikariHopper/pull/370))

### Fixed

- Made both worlds let go of the models the camera left behind and the draw lists they replaced, so a long flight holds 1.5× less memory and half as much on the GPU. Their shadows no longer flicker with the camera still. ([#340](https://github.com/Hancapo/HikariHopper/pull/340))
- Stopped both worlds dropping models and their shadows as the camera moves. GTA V's trees and props cast their shadows at every distance. ([#339](https://github.com/Hancapo/HikariHopper/pull/339))
- Made files over 256 MB inside an RPF copy, extract and drag out. Copies show their progress by size, with the file in hand and about how long is left. ([#391](https://github.com/Hancapo/HikariHopper/pull/391))
- Made dragging files out of an RPF start at once, instead of freezing the window with many files. Escape cancels the copy. ([#392](https://github.com/Hancapo/HikariHopper/pull/392))
- Fixed the 3D view stopping after the window is minimized and restored. ([#364](https://github.com/Hancapo/HikariHopper/pull/364))
- Fixed the 3D viewer's keys after one of its menus is used, and the parts panel's menu on a right click of another row. Shader parameters… is greyed out for a geometry with nothing to edit. ([#389](https://github.com/Hancapo/HikariHopper/pull/389))
- Let decals, glass and other see-through surfaces be selected in both worlds. Night-only lights can no longer be selected by day, when they aren't drawn. ([#356](https://github.com/Hancapo/HikariHopper/pull/356))
- Made a right click in a world open the selected model's menu instead of selecting what's under the pointer. ([#357](https://github.com/Hancapo/HikariHopper/pull/357))
- Made title-bar menus opened over a world run their items when clicked. ([#338](https://github.com/Hancapo/HikariHopper/pull/338))
- Made Texture filtering apply to a world already open. ([#379](https://github.com/Hancapo/HikariHopper/pull/379))

#### GTA V

- Made the water fog, tint and reflect as the game's does, without the white blotches over open water. ([#380](https://github.com/Hancapo/HikariHopper/pull/380))
- Drew the grass of the game's 199 largest grass maps, missing from the world. ([#396](https://github.com/Hancapo/HikariHopper/pull/396))
- Lit map glass, such as phone boxes, shop windows and glass roofs, as the game does, and drew the vehicle glass on props in the world. ([#350](https://github.com/Hancapo/HikariHopper/pull/350))
- Drew the map glass that uses the glass_pv shader, as the game does. ([#353](https://github.com/Hancapo/HikariHopper/pull/353))
- Drew cables in the world. ([#348](https://github.com/Hancapo/HikariHopper/pull/348))
- Drew fur grass lawns in the world. ([#349](https://github.com/Hancapo/HikariHopper/pull/349))
- Lit props at night as the game does, instead of glowing orange under roofs. ([#355](https://github.com/Hancapo/HikariHopper/pull/355))
- Made shiny surfaces under awnings and bridges and in doorways reflect as much as they should. ([#347](https://github.com/Hancapo/HikariHopper/pull/347))
- Showed trees' leaves from both sides. ([#358](https://github.com/Hancapo/HikariHopper/pull/358))
- Lettered the freeway signs, and shaded the grooves on interior walls instead of drawing purple-blue strips. ([#359](https://github.com/Hancapo/HikariHopper/pull/359))

### Performance

- Made the worlds' worst frames while flying 2.5× shorter. ([#372](https://github.com/Hancapo/HikariHopper/pull/372))
- Stopped the stutters as the worlds let go of models. ([#377](https://github.com/Hancapo/HikariHopper/pull/377))
- Made the worlds' pauses for garbage collection 3× shorter as they stream. ([#346](https://github.com/Hancapo/HikariHopper/pull/346))
- Made 1.5× fewer frames take over 20 ms while flying through a world. ([#371](https://github.com/Hancapo/HikariHopper/pull/371))
- Made the hitch as a world takes in a new set of models 2× shorter. ([#375](https://github.com/Hancapo/HikariHopper/pull/375))
- Made the worlds' models take 1.2× less GPU memory. ([#376](https://github.com/Hancapo/HikariHopper/pull/376))

#### GTA V

- Made preparing the world the first time 1.6× faster. ([#395](https://github.com/Hancapo/HikariHopper/pull/395))

## [0.3.0] - 2026-11-20

### Added

- Added a World side to game tabs, streaming the game's whole map around the camera through its own levels of detail. The status bar's switch or F6 flips to it, or a game's globe on the start page opens it. ([#248](https://github.com/Hancapo/HikariHopper/pull/248), [#249](https://github.com/Hancapo/HikariHopper/pull/249), [#329](https://github.com/Hancapo/HikariHopper/pull/329), [#262](https://github.com/Hancapo/HikariHopper/pull/262), [#265](https://github.com/Hancapo/HikariHopper/pull/265), [#266](https://github.com/Hancapo/HikariHopper/pull/266), [#270](https://github.com/Hancapo/HikariHopper/pull/270), [#272](https://github.com/Hancapo/HikariHopper/pull/272), [#275](https://github.com/Hancapo/HikariHopper/pull/275), [#276](https://github.com/Hancapo/HikariHopper/pull/276), [#277](https://github.com/Hancapo/HikariHopper/pull/277))
- Added picking to both worlds: a click outlines a placement, and a right click names it, opens its model, shows its file in Files or copies its name or coordinates. ([#254](https://github.com/Hancapo/HikariHopper/pull/254), [#261](https://github.com/Hancapo/HikariHopper/pull/261))
- Added water to both worlds, refracting and reflecting the scene: GTA V's ocean, lakes, pools and rivers, and Red Dead Redemption 2's rivers and lakes. ([#260](https://github.com/Hancapo/HikariHopper/pull/260))
- Grew grass around the camera in both worlds, and lit their lamps after dark, each at its own hours. GTA V's 3D viewer lights models with their own lights too. ([#253](https://github.com/Hancapo/HikariHopper/pull/253), [#258](https://github.com/Hancapo/HikariHopper/pull/258))
- Added ambient occlusion to both worlds. ([#316](https://github.com/Hancapo/HikariHopper/pull/316))
- Kept the worlds drawing under the title bar's menus, Settings and the other sheets. ([#328](https://github.com/Hancapo/HikariHopper/pull/328), [#327](https://github.com/Hancapo/HikariHopper/pull/327))
- Let a folder open with a game in a tab of its own, keeping the game's keys, textures and search. File › Open folder… opens one, as does a drop on the tab strip. ([#336](https://github.com/Hancapo/HikariHopper/pull/336))

#### GTA V

- Added GTA V's world, drawn with the 3D viewer's GTA shaders. ([#256](https://github.com/Hancapo/HikariHopper/pull/256), [#257](https://github.com/Hancapo/HikariHopper/pull/257), [#263](https://github.com/Hancapo/HikariHopper/pull/263), [#278](https://github.com/Hancapo/HikariHopper/pull/278))
- Showed interiors with their default entity sets, each room lit by its own timecycle modifiers. ([#259](https://github.com/Hancapo/HikariHopper/pull/259), [#279](https://github.com/Hancapo/HikariHopper/pull/279))
- Drew the sky behind the world from the game's own sky dome and timecycle. ([#289](https://github.com/Hancapo/HikariHopper/pull/289))
- Lit the world by the camera's place, with Los Santos's city timecycle and the maps' timecycle boxes. ([#295](https://github.com/Hancapo/HikariHopper/pull/295))
- Fogged the world as the game does, with its fog rays. ([#294](https://github.com/Hancapo/HikariHopper/pull/294))
- Drew the cloud hats over the sky. ([#291](https://github.com/Hancapo/HikariHopper/pull/291))
- Made the world's exposure adapt to the frame in view, as the game's does. ([#304](https://github.com/Hancapo/HikariHopper/pull/304))
- Faded between levels of detail as the game does. ([#273](https://github.com/Hancapo/HikariHopper/pull/273))
- Drew trees with the game's tree shaders, in the world and the 3D viewer: far billboards, camera-facing leaf cards and light through the leaves. Surfaces that paint their own decal are solid, no longer see-through. ([#297](https://github.com/Hancapo/HikariHopper/pull/297))
- Drew coronas on the world's lights. ([#292](https://github.com/Hancapo/HikariHopper/pull/292))
- Drew the sun's lens flare. ([#290](https://github.com/Hancapo/HikariHopper/pull/290))
- Painted the decals of surfaces with the _texdecal and _vertdecal shaders, such as the graffiti on Vespucci beach's palm trunks. ([#302](https://github.com/Hancapo/HikariHopper/pull/302))

#### Red Dead Redemption 2

- Added Red Dead Redemption 2 alongside GTA V, set up from the start page and Settings. ([#237](https://github.com/Hancapo/HikariHopper/pull/237))
- Added browsing, search and extraction for its archives, with folder and file names rebuilt from the names the game is known to use. ([#238](https://github.com/Hancapo/HikariHopper/pull/238), [#239](https://github.com/Hancapo/HikariHopper/pull/239))
- Opened its models in the 3D viewer with the game's own materials, textured from its archetypes', parents' and HD dictionaries. ([#242](https://github.com/Hancapo/HikariHopper/pull/242), [#243](https://github.com/Hancapo/HikariHopper/pull/243), [#244](https://github.com/Hancapo/HikariHopper/pull/244), [#298](https://github.com/Hancapo/HikariHopper/pull/298))
- Added its world, streamed around the camera with the sun's shadow. ([#250](https://github.com/Hancapo/HikariHopper/pull/250), [#251](https://github.com/Hancapo/HikariHopper/pull/251), [#252](https://github.com/Hancapo/HikariHopper/pull/252))
- Opened, edited and saved its texture dictionaries in the texture editor, those inside its read-only archives through Save as. ([#240](https://github.com/Hancapo/HikariHopper/pull/240), [#241](https://github.com/Hancapo/HikariHopper/pull/241), [#274](https://github.com/Hancapo/HikariHopper/pull/274))
- Opened and extracted a model's own textures from its 3D viewer. ([#246](https://github.com/Hancapo/HikariHopper/pull/246))
- Opened collisions, by material, and navmeshes in the 3D viewer. ([#245](https://github.com/Hancapo/HikariHopper/pull/245))
- Listed fragments' parts by physics group, and showed their damaged state with only the breaking pieces swapped. ([#247](https://github.com/Hancapo/HikariHopper/pull/247))
- Drew the day and night sky behind the world. ([#305](https://github.com/Hancapo/HikariHopper/pull/305), [#306](https://github.com/Hancapo/HikariHopper/pull/306), [#315](https://github.com/Hancapo/HikariHopper/pull/315))
- Lit and exposed the world in the game's own units, with its filmic tone mapping. ([#307](https://github.com/Hancapo/HikariHopper/pull/307), [#313](https://github.com/Hancapo/HikariHopper/pull/313))
- Fogged the world with its height fog, out past 10 km and over the sky. ([#309](https://github.com/Hancapo/HikariHopper/pull/309), [#312](https://github.com/Hancapo/HikariHopper/pull/312))
- Laid the game's aerial perspective over the world. ([#308](https://github.com/Hancapo/HikariHopper/pull/308))
- Drew sunbeams through the fog. ([#310](https://github.com/Hancapo/HikariHopper/pull/310))
- Faded the distant land with its far haze. ([#311](https://github.com/Hancapo/HikariHopper/pull/311))
- Graded the frame's colours as the game does, with its gradient filter, night-time blue shift and weather colour tables. ([#314](https://github.com/Hancapo/HikariHopper/pull/314), [#330](https://github.com/Hancapo/HikariHopper/pull/330))

### Changed

- Replaced Extract embedded textures with Extract all textures in the 3D viewer, which saves every texture a model is drawn with. ([#333](https://github.com/Hancapo/HikariHopper/pull/333))
- Made the 3D viewer show edited textures on a model after each save in the texture editor, instead of once it closes. ([#334](https://github.com/Hancapo/HikariHopper/pull/334))
- Made the free camera turn by raw mouse motion, with the pointer hidden and held in the view while dragging. ([#267](https://github.com/Hancapo/HikariHopper/pull/267), [#269](https://github.com/Hancapo/HikariHopper/pull/269))
- Paced the 3D view's frames at a steady fraction of the display's refresh rate on fast and variable refresh displays. ([#271](https://github.com/Hancapo/HikariHopper/pull/271))
- Limited Show in Explorer to files and folders on disk. ([#332](https://github.com/Hancapo/HikariHopper/pull/332))
- Renamed the parts panel's geometry badge to Geometry. ([#331](https://github.com/Hancapo/HikariHopper/pull/331))

#### GTA V

- Cut out fences, leaves and hair with the game's sub-sampled alpha, with soft edges instead of a hard cut. ([#299](https://github.com/Hancapo/HikariHopper/pull/299))
- Took exposure and tone mapping from the open game's own visualsettings.dat. ([#293](https://github.com/Hancapo/HikariHopper/pull/293))

### Fixed

- Kept the 3D view at the display's frame rate when a frame starts late, instead of dropping to half of it. ([#255](https://github.com/Hancapo/HikariHopper/pull/255))
- Faded in games and archives that open quickly from the start page too. ([#231](https://github.com/Hancapo/HikariHopper/pull/231))
- Stopped updates leaving temporary files in the app's folder. ([#232](https://github.com/Hancapo/HikariHopper/pull/232))

#### GTA V

- Gave models the timecycle's full up ambient on every surface, so their shadowed parts, floors and ground most of all, are no longer too dark. ([#335](https://github.com/Hancapo/HikariHopper/pull/335))
- Lit night-only lamps, windows and signs only in the night hours the game's visualsettings.dat sets, and made metal and glass reflect their environment map. ([#296](https://github.com/Hancapo/HikariHopper/pull/296))
- Read files held by two archives from the one the game registers, so Legacy's LOD pylons, poles and freight cars are no longer magenta. ([#303](https://github.com/Hancapo/HikariHopper/pull/303))

## [0.2.1] - 2026-11-14

### Added

- Added a Graphics page to Settings, to turn anti-aliasing and bloom on or off and set the shadows and texture filtering for every viewer at once. ([#211](https://github.com/Hancapo/HikariHopper/pull/211))
- Added render scale (75% to 200%) and reflection quality to the Graphics page. ([#212](https://github.com/Hancapo/HikariHopper/pull/212))
- Added saving a collision or a navmesh as another file from the 3D viewer. Their menus no longer show a drawable's greyed-out items. ([#226](https://github.com/Hancapo/HikariHopper/pull/226))
- Added a Cache page to Settings, showing how much the texture and search indexes take on disk, to rebuild or delete them. ([#204](https://github.com/Hancapo/HikariHopper/pull/204))
- Added Show in Explorer, for an item or the folder you're in. ([#206](https://github.com/Hancapo/HikariHopper/pull/206))
- Faded the game loading screen out over the opened game. ([#222](https://github.com/Hancapo/HikariHopper/pull/222), [#223](https://github.com/Hancapo/HikariHopper/pull/223))
- Added a faint railway pattern drifting slowly behind the start page. ([#203](https://github.com/Hancapo/HikariHopper/pull/203))
- Drew the railway pattern behind the game loading screen too. ([#213](https://github.com/Hancapo/HikariHopper/pull/213), [#221](https://github.com/Hancapo/HikariHopper/pull/221))

#### GTA V

- Drew fur grass and cables with the game's own shaders in the 3D viewer. ([#210](https://github.com/Hancapo/HikariHopper/pull/210))

### Changed

- Moved Settings' groups into a sidebar running the height of the dialog, and set the footers of Settings and About in the app's font. ([#208](https://github.com/Hancapo/HikariHopper/pull/208))
- Made the 3D viewer's footer taller, with its controls spaced evenly and a layers icon for the level of detail. ([#207](https://github.com/Hancapo/HikariHopper/pull/207))
- Matched the window's close mark to the minimize and maximize marks. ([#224](https://github.com/Hancapo/HikariHopper/pull/224))

#### GTA V

- Shaded vehicle glass with the game's own glass shaders in the 3D viewer: tinted, dirty and reflecting the sky. ([#227](https://github.com/Hancapo/HikariHopper/pull/227))
- Coloured Legacy's V mark sand instead of grey, so it no longer looks disabled next to Enhanced's green. ([#209](https://github.com/Hancapo/HikariHopper/pull/209))

### Fixed

- Made menus in the 3D and text viewers switch as you point along the menu bar, and work with the keyboard, as the explorer's do. ([#225](https://github.com/Hancapo/HikariHopper/pull/225))
- Kept the shader parameters card open until it's closed, and showed it where it belongs straight away. Shader values are now called shader parameters. ([#205](https://github.com/Hancapo/HikariHopper/pull/205))
- Stopped the start page jumping up when the tab strip goes. ([#215](https://github.com/Hancapo/HikariHopper/pull/215))
- Stopped the start page being pushed down as a game it opens starts loading. ([#214](https://github.com/Hancapo/HikariHopper/pull/214))
- Stopped the last tab being cut off as the tabs glide into place after one closes. ([#202](https://github.com/Hancapo/HikariHopper/pull/202))

#### GTA V

- Made the 3D viewer find a model's textures wherever the game holds them, such as a vehicle mod part's shared vehicle textures: 12× fewer models now miss one. They also read 3.5× faster. ([#218](https://github.com/Hancapo/HikariHopper/pull/218))
- Found the textures of DLC map pieces in the 3D viewer, Cayo Perico's island among them: 3× fewer now miss one. ([#219](https://github.com/Hancapo/HikariHopper/pull/219))
- Gave vehicle mod parts and wheels their vehicles' textures in the 3D viewer: 3× fewer now miss one. ([#220](https://github.com/Hancapo/HikariHopper/pull/220))

### Performance

- Made models that share texture dictionaries open up to 6.8× faster in the 3D viewer, which keeps the dictionaries it has read. ([#217](https://github.com/Hancapo/HikariHopper/pull/217))
- Made reading a model for the 3D viewer up to 2.7× faster. ([#216](https://github.com/Hancapo/HikariHopper/pull/216))

## [0.2.0] - 2026-11-12

### Added

- Added editing a picked geometry's shader values in the 3D viewer. ([#157](https://github.com/Hancapo/HikariHopper/pull/157), [#198](https://github.com/Hancapo/HikariHopper/pull/198))
- Added saving shader value changes from the 3D viewer, into the RPF or over the loose file. ([#158](https://github.com/Hancapo/HikariHopper/pull/158), [#192](https://github.com/Hancapo/HikariHopper/pull/192))
- Added File and Edit menus to the 3D and text viewers, with Save as, undo and redo, and extracting a model's embedded textures to DDS files. ([#161](https://github.com/Hancapo/HikariHopper/pull/161))
- Added editing and saving text files in the text viewer, loose or inside RPFs. ([#180](https://github.com/Hancapo/HikariHopper/pull/180))
- Added picking a geometry on the model in the 3D viewer, outlining it. ([#156](https://github.com/Hancapo/HikariHopper/pull/156))
- Let a shader entry shared by several geometries change for all of them or for the picked one alone. ([#159](https://github.com/Hancapo/HikariHopper/pull/159))
- Added resizing textures by percentage, or straight to a quarter, half or double their size. Resize shows the texture before and after, follows the aspect ratio as you type and has a button for the nearest power of two. ([#149](https://github.com/Hancapo/HikariHopper/pull/149))
- Added removing a texture's mipmaps without changing its size. Change format says what each format costs, and warns when it would lose a texture's alpha or colour. ([#150](https://github.com/Hancapo/HikariHopper/pull/150))
- Showed long operations in the explorer and the texture editor with their progress, and let them be cancelled. ([#177](https://github.com/Hancapo/HikariHopper/pull/177), [#178](https://github.com/Hancapo/HikariHopper/pull/178), [#179](https://github.com/Hancapo/HikariHopper/pull/179))
- Added an axes gizmo to the 3D viewer, to look along an axis or orbit the view. ([#155](https://github.com/Hancapo/HikariHopper/pull/155))
- Let the camera fly and frame the view for collisions and navmeshes too. Ped parts are listed head to toe, and buttons that can't be used are clearly faded. ([#146](https://github.com/Hancapo/HikariHopper/pull/146))
- Added licences to About, with the notices for the code HikariHopper includes. The keyboard shortcuts list covers the 3D viewer, the texture editor and the text and image viewers too. ([#147](https://github.com/Hancapo/HikariHopper/pull/147))

#### GTA V

- Painted vehicles in the 3D viewer as the game paints them, with their colour combinations or any of the game's colours for each paint slot. ([#173](https://github.com/Hancapo/HikariHopper/pull/173), [#184](https://github.com/Hancapo/HikariHopper/pull/184), [#188](https://github.com/Hancapo/HikariHopper/pull/188), [#189](https://github.com/Hancapo/HikariHopper/pull/189), [#197](https://github.com/Hancapo/HikariHopper/pull/197))

### Changed

- Moved the 3D viewer's controls over the view and into its footer, in place of the toolbar, with a level of detail list showing each level's triangle count. ([#153](https://github.com/Hancapo/HikariHopper/pull/153))
- Made models open in the 3D viewer with the game's textures straight away. ([#164](https://github.com/Hancapo/HikariHopper/pull/164), [#193](https://github.com/Hancapo/HikariHopper/pull/193))
- Moved the intact and damaged states and the embedded textures into the parts panel, in place of toolbar buttons. ([#152](https://github.com/Hancapo/HikariHopper/pull/152))
- Listed collision materials and navmesh colours in the parts panel, where each can be hidden. ([#148](https://github.com/Hancapo/HikariHopper/pull/148))
- Replaced the 3D viewer's time of day slider with a dial. ([#154](https://github.com/Hancapo/HikariHopper/pull/154))
- Made the shader values card open only when asked for, not with every pick. ([#172](https://github.com/Hancapo/HikariHopper/pull/172))
- Simplified the rename, remove, paste and import dialogs: rename says what's wrong with a name as you type, and a pasted image can replace the selected texture or add a new one. ([#151](https://github.com/Hancapo/HikariHopper/pull/151))
- Showed reflections of the floor below the horizon in the 3D viewer. ([#175](https://github.com/Hancapo/HikariHopper/pull/175))
- Sharpened the 3D viewer's shadows close up. ([#163](https://github.com/Hancapo/HikariHopper/pull/163))
- Ran a steam train while a game loads, in place of the sliding bar. ([#176](https://github.com/Hancapo/HikariHopper/pull/176), [#196](https://github.com/Hancapo/HikariHopper/pull/196))
- Dropped "(Compressed)" from the Type column. ([#183](https://github.com/Hancapo/HikariHopper/pull/183))

#### GTA V

- Made metallic, matte and chrome paints look as they do in the game in the 3D viewer. ([#174](https://github.com/Hancapo/HikariHopper/pull/174))

### Fixed

- Made closing HikariHopper or a tab ask first, instead of losing unsaved changes. ([#195](https://github.com/Hancapo/HikariHopper/pull/195))
- Fixed changing an RPF in the game folder failing right after the game opens. ([#185](https://github.com/Hancapo/HikariHopper/pull/185))
- Made embedded textures open again after saving a model into its RPF. ([#194](https://github.com/Hancapo/HikariHopper/pull/194))
- Made Save as keep the name you type, even with another extension. ([#199](https://github.com/Hancapo/HikariHopper/pull/199))
- Refused an extract of textures whose names collide, before writing anything. ([#191](https://github.com/Hancapo/HikariHopper/pull/191))
- Made clicking the taskbar button minimize HikariHopper, and minimizing, restoring and maximizing animate as in other Windows 11 apps. ([#143](https://github.com/Hancapo/HikariHopper/pull/143))
- Stopped the 3D viewer's exposure changing as the camera moves in or out. ([#162](https://github.com/Hancapo/HikariHopper/pull/162))
- Made glow in the 3D viewer fade smoothly instead of in rings. ([#160](https://github.com/Hancapo/HikariHopper/pull/160))
- Made the parts panel's menu open on the first right click, with lines between its groups. ([#171](https://github.com/Hancapo/HikariHopper/pull/171))
- Made the parts panel's header reach the panel's edge. ([#170](https://github.com/Hancapo/HikariHopper/pull/170))
- Lined up the texture editor dialogs' fields with the dropdowns beside them, and made removing a texture ask with a red Remove button, as deleting a file does. ([#145](https://github.com/Hancapo/HikariHopper/pull/145))

#### GTA V

- Opened navmeshes from the DLC packs in the 3D viewer. ([#144](https://github.com/Hancapo/HikariHopper/pull/144))

### Performance

- Made importing images into a texture dictionary up to 20× faster. ([#182](https://github.com/Hancapo/HikariHopper/pull/182), [#186](https://github.com/Hancapo/HikariHopper/pull/186))

#### GTA V

- Made indexing the game's textures again, after its archives change, 2× faster. ([#187](https://github.com/Hancapo/HikariHopper/pull/187))

## [0.1.0] - 2026-11-09

### Added

- Added a 3D viewer for drawables (.ydr), from Legacy and Enhanced, shading models with GTA V's own shaders. Drawables open in it instead of the texture editor. ([#91](https://github.com/Hancapo/HikariHopper/pull/91), [#106](https://github.com/Hancapo/HikariHopper/pull/106))
- Opened fragments (.yft) and drawable dictionaries (.ydd) in the 3D viewer, wheels and all. ([#94](https://github.com/Hancapo/HikariHopper/pull/94))
- Added a parts panel to the 3D viewer to show or hide a model's parts, in sections such as a vehicle's body, wheels and extras or a ped's head and torso. It also shows a model's lower levels of detail. ([#109](https://github.com/Hancapo/HikariHopper/pull/109), [#137](https://github.com/Hancapo/HikariHopper/pull/137), [#138](https://github.com/Hancapo/HikariHopper/pull/138))
- Added a free camera to the 3D viewer, to fly around and into a model. ([#111](https://github.com/Hancapo/HikariHopper/pull/111))
- Showed a model's skeleton, collision and lights over it in the 3D viewer. ([#112](https://github.com/Hancapo/HikariHopper/pull/112), [#119](https://github.com/Hancapo/HikariHopper/pull/119), [#140](https://github.com/Hancapo/HikariHopper/pull/140))
- Added picking the time of day in the 3D viewer. ([#105](https://github.com/Hancapo/HikariHopper/pull/105))
- Moved the sun and moon along the game's own path across the sky. ([#134](https://github.com/Hancapo/HikariHopper/pull/134))
- Opened a model's embedded textures from the 3D viewer, and showed saved edits on the model. ([#110](https://github.com/Hancapo/HikariHopper/pull/110), [#131](https://github.com/Hancapo/HikariHopper/pull/131))
- Showed a vehicle damaged in the 3D viewer. ([#118](https://github.com/Hancapo/HikariHopper/pull/118))
- Smoothed model edges in the 3D viewer with anti-aliasing. ([#136](https://github.com/Hancapo/HikariHopper/pull/136))
- Showed missing textures as a magenta and black checkerboard in the 3D viewer. ([#124](https://github.com/Hancapo/HikariHopper/pull/124))
- Added a model's triangle, vertex and edge counts to the 3D viewer's status bar. ([#108](https://github.com/Hancapo/HikariHopper/pull/108))
- Showed Windows 11's snap layouts on hovering the maximize button. ([#93](https://github.com/Hancapo/HikariHopper/pull/93))

#### GTA V

- Lit models in the 3D viewer as the game does, with the sun's shadows. ([#96](https://github.com/Hancapo/HikariHopper/pull/96))
- Reflected the scene and the game's sky on models, exposed for the frame. ([#97](https://github.com/Hancapo/HikariHopper/pull/97))
- Shaded vehicles with the game's vehicle shaders, liveries included. ([#98](https://github.com/Hancapo/HikariHopper/pull/98), [#99](https://github.com/Hancapo/HikariHopper/pull/99))
- Shaded terrain with the game's terrain shaders. ([#101](https://github.com/Hancapo/HikariHopper/pull/101), [#104](https://github.com/Hancapo/HikariHopper/pull/104))
- Shaded peds with the game's ped shaders, hair included. ([#139](https://github.com/Hancapo/HikariHopper/pull/139))
- Drew the parallax of normal, spec and decal surfaces. ([#107](https://github.com/Hancapo/HikariHopper/pull/107))
- Drew detail maps, found in the game's mapdetail.ytd. ([#103](https://github.com/Hancapo/HikariHopper/pull/103))
- Added the game's bloom to the 3D viewer. ([#127](https://github.com/Hancapo/HikariHopper/pull/127))
- Found map textures through the game's texture parents. ([#102](https://github.com/Hancapo/HikariHopper/pull/102))
- Looked for textures in mods' RPFs too. ([#122](https://github.com/Hancapo/HikariHopper/pull/122))

### Changed

- Made the 3D viewer show a model at once, adding the game's textures as they're found. ([#123](https://github.com/Hancapo/HikariHopper/pull/123))
- Made dialogs, viewers and wording consistent across the app: the delete, new folder, rename and unsaved changes dialogs match the other sheets, and the start page and shortcuts list name actions as the menus do. ([#133](https://github.com/Hancapo/HikariHopper/pull/133))
- Made the texture editor show a picked texture 3× sooner, without flashing "Decoding texture…". ([#130](https://github.com/Hancapo/HikariHopper/pull/130))

### Fixed

- Made dropping files with names already in the folder ask whether to replace, skip or keep both, instead of cancelling the drop. ([#121](https://github.com/Hancapo/HikariHopper/pull/121))
- Made undo work right after resizing a texture or using a texture editor dialog, without clicking a texture first. ([#125](https://github.com/Hancapo/HikariHopper/pull/125))
- Showed the search box's subfolders toggle only when searching a folder. ([#114](https://github.com/Hancapo/HikariHopper/pull/114))
- Named a recent installation on the start page by its edition, Legacy or Enhanced, instead of its folder. ([#120](https://github.com/Hancapo/HikariHopper/pull/120))

### Performance

- Made the 3D viewer open 3.5× faster. ([#100](https://github.com/Hancapo/HikariHopper/pull/100))

## [0.0.5] - 2026-11-06

### Added

- Made HikariHopper update itself: new versions are offered with what changed in them, and install with a restart. The check at startup can be turned off in Settings. ([#87](https://github.com/Hancapo/HikariHopper/pull/87))
- Added a 3D viewer for collisions (.ybn) and navmeshes (.ynv), showing them where they are in the world. Navmeshes show their kinds of ground, climbs, drops, ladders and cover points, with a legend. ([#90](https://github.com/Hancapo/HikariHopper/pull/90))

### Changed

- Reworked Settings as a page per group, picked from a rail with icons, with an Updates page to check for updates. A game folder is chosen with the folder picker, no longer typed. ([#88](https://github.com/Hancapo/HikariHopper/pull/88))
- Loaded the in-app changelog from GitHub, so it stays up to date between releases. ([#86](https://github.com/Hancapo/HikariHopper/pull/86))
- Made the panels taller, and centred the status bar under them. ([#89](https://github.com/Hancapo/HikariHopper/pull/89))

## [0.0.4] - 2026-11-06

### Added

- Added searching the current folder, the current RPF or the whole game, nested RPFs included, with plain text, wildcards or regular expressions. ([#77](https://github.com/Hancapo/HikariHopper/pull/77))
- Added copying and pasting files and folders, in and out of RPFs and to and from Windows Explorer. Ctrl+C copies the selected files, and folders can be dropped onto the explorer. ([#69](https://github.com/Hancapo/HikariHopper/pull/69))
- Added extracting files and folders to a folder of your choice, or an RPF's whole content at once. ([#68](https://github.com/Hancapo/HikariHopper/pull/68))
- Added renaming files and folders, on disk or inside an RPF. ([#70](https://github.com/Hancapo/HikariHopper/pull/70))
- Added an image viewer for DDS, PNG, JPEG, BMP, TGA and WebP files, with channels, zoom and DDS mips. ([#62](https://github.com/Hancapo/HikariHopper/pull/62))
- Added importing images as new textures in the texture editor, from a picker or dragged from a browser or a zip file. ([#57](https://github.com/Hancapo/HikariHopper/pull/57))
- Made the address bar editable: type or paste a path to go there, or copy the current one, a nested RPF's from the archive file on disk. ([#75](https://github.com/Hancapo/HikariHopper/pull/75))
- Added Properties for files and folders: size and location, a texture dictionary's contents, and an RPF's encryption and file count. ([#71](https://github.com/Hancapo/HikariHopper/pull/71))

### Changed

- Gave the app a new icon: a railway conductor's cap on a brass tile. ([#73](https://github.com/Hancapo/HikariHopper/pull/73))
- Made switching between list and grid animate each item to its new place, keeping your scroll position. ([#80](https://github.com/Hancapo/HikariHopper/pull/80))
- Improved contrast throughout the app, especially on IPS screens. ([#81](https://github.com/Hancapo/HikariHopper/pull/81))
- Showed the open game's edition mark and your selection in the footer, instead of a status light and key hints. ([#82](https://github.com/Hancapo/HikariHopper/pull/82))
- Showed the file's icon and name in the texture editor's and text viewer's headers, and gave image and text files their own icons and type names, such as PNG Image and DDS Texture. ([#63](https://github.com/Hancapo/HikariHopper/pull/63))
- Made the context menu match what you right-click. ([#67](https://github.com/Hancapo/HikariHopper/pull/67))
- Showed files inside an archive at their size in the archive, labelling compressed ones. ([#66](https://github.com/Hancapo/HikariHopper/pull/66))
- Made dialogs and viewers close smoothly, shrinking as they fade out. ([#78](https://github.com/Hancapo/HikariHopper/pull/78))
- Listed only released versions in the in-app changelog; test builds show unreleased changes too. ([#64](https://github.com/Hancapo/HikariHopper/pull/64))
- Named the app a "Modding Toolkit" in the title bar and splash screen. ([#72](https://github.com/Hancapo/HikariHopper/pull/72))
- Removed the window's blue border. ([#55](https://github.com/Hancapo/HikariHopper/pull/55))
- Removed the "ICON FIELD" title from the grid header. ([#79](https://github.com/Hancapo/HikariHopper/pull/79))

### Fixed

- Stopped large text files stuttering as they scroll. ([#61](https://github.com/Hancapo/HikariHopper/pull/61))
- Kept a texture's thumbnail when it's renamed. ([#65](https://github.com/Hancapo/HikariHopper/pull/65))
- Made the changelog scroll with the mouse wheel anywhere over it. ([#60](https://github.com/Hancapo/HikariHopper/pull/60))
- Stopped long paths running under the refresh button. ([#74](https://github.com/Hancapo/HikariHopper/pull/74))

### Removed

- Removed Repair alpha edges from the texture editor, and regrouped its texture menu with icons. ([#56](https://github.com/Hancapo/HikariHopper/pull/56))

## [0.0.3] - 2026-11-03

### Added

- Added a text viewer for TXT, XML, META, JSON, CSV, INI, LUA, LOG and DAT files, with syntax colours, line numbers, find, wrapping and zoom. CSV files open as a table. ([#46](https://github.com/Hancapo/HikariHopper/pull/46))
- Added reordering tabs by dragging them. ([#31](https://github.com/Hancapo/HikariHopper/pull/31))
- Made the other tabs glide into place when one closes. ([#32](https://github.com/Hancapo/HikariHopper/pull/32))
- Showed each game tab's edition as a V, grey for Legacy and green for Enhanced, and its path on hover. ([#26](https://github.com/Hancapo/HikariHopper/pull/26))
- Showed what a drag out of the explorer extracts, and how many, as the cursor itself. ([#23](https://github.com/Hancapo/HikariHopper/pull/23), [#25](https://github.com/Hancapo/HikariHopper/pull/25))
- Gave HikariHopper its own logo and icon. ([#34](https://github.com/Hancapo/HikariHopper/pull/34))
- Made hovering another menu title open that menu while one is open. ([#42](https://github.com/Hancapo/HikariHopper/pull/42))

### Changed

- Made the start page a game launcher, grouped by game and edition. ([#33](https://github.com/Hancapo/HikariHopper/pull/33))
- Opened Settings, About and Keyboard shortcuts inside the main window. Settings shows each installation's status and whether the last game reopens at startup, and About shows the real version. ([#35](https://github.com/Hancapo/HikariHopper/pull/35))
- Opened the texture editor inside the main window too. ([#36](https://github.com/Hancapo/HikariHopper/pull/36))
- Redesigned About around the logo, with a GitHub link and the changelog. ([#51](https://github.com/Hancapo/HikariHopper/pull/51))
- Named tabs after the folder or RPF they show, and stopped the folder tree and path bar repeating the root. ([#43](https://github.com/Hancapo/HikariHopper/pull/43))
- Regrouped the texture preview toolbar, with colour-coded channels and more zoom presets. ([#38](https://github.com/Hancapo/HikariHopper/pull/38))
- Made option groups such as channels, and list or grid, into switches. ([#40](https://github.com/Hancapo/HikariHopper/pull/40))
- Hung menus from their title, casting a soft shadow. ([#30](https://github.com/Hancapo/HikariHopper/pull/30))

### Fixed

- Made switching mips in the texture viewer instant. ([#21](https://github.com/Hancapo/HikariHopper/pull/21))
- Made switching channels in the texture viewer instant. ([#39](https://github.com/Hancapo/HikariHopper/pull/39))
- Stopped a YDR without embedded textures opening an empty texture editor. ([#48](https://github.com/Hancapo/HikariHopper/pull/48))
- Kept Tab and Escape working in a dialog after clicking the title bar. ([#44](https://github.com/Hancapo/HikariHopper/pull/44))
- Stopped opening a texture's context menu making the preview blink or reset to the first mip. ([#22](https://github.com/Hancapo/HikariHopper/pull/22))
- Stopped the folder tree keeping the previous folder outlined after going back to the root. ([#45](https://github.com/Hancapo/HikariHopper/pull/45))
- Showed expand arrows in the folder tree only on RPFs with something inside. ([#19](https://github.com/Hancapo/HikariHopper/pull/19))
- Made the mip slider jump to where you click. ([#20](https://github.com/Hancapo/HikariHopper/pull/20))
- Opened zoom presets under the zoom readout. ([#41](https://github.com/Hancapo/HikariHopper/pull/41))
- Ended long folder names in the folder tree in an ellipsis. ([#27](https://github.com/Hancapo/HikariHopper/pull/27))
- Stopped menu titles keeping a white line after closing, and showed their focus only from the keyboard. ([#29](https://github.com/Hancapo/HikariHopper/pull/29))
- Kept the build machine's folder paths out of release builds. ([#18](https://github.com/Hancapo/HikariHopper/pull/18))

## [0.0.2] - 2026-11-02

### Changed

- Made releases native builds that no longer need the .NET 10 Runtime. ([#14](https://github.com/Hancapo/HikariHopper/pull/14))
- Moved text to Avalonia's own rendering, keeping each font's true letter widths and line heights. ([#13](https://github.com/Hancapo/HikariHopper/pull/13))

## [0.0.1] - 2026-11-02

### Added

- Added an explorer for GTA V Legacy and Enhanced game files, with nested RPF archives, a folder tree, list and grid views, search and tabs.
- Added a texture editor for YTD dictionaries and textures embedded in YDR drawables.

[Unreleased]: https://github.com/Hancapo/HikariHopper/compare/v0.5.1...HEAD
[0.5.1]: https://github.com/Hancapo/HikariHopper/compare/v0.5.0...v0.5.1
[0.5.0]: https://github.com/Hancapo/HikariHopper/compare/v0.4.1...v0.5.0
[0.4.1]: https://github.com/Hancapo/HikariHopper/compare/v0.4.0...v0.4.1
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
