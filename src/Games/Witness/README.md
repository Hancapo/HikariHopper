# The Witness (2016, PC)

Open **Settings → Games → The Witness** and select the installation folder containing `witness64_d3d11.exe`
and `data-pc.zip`. Return to the launcher and open The Witness. Archive access is read-only.

Try these paths in the explorer's address bar with the game open.

- `data-pc.zip` lists the game's packages, one for each part of the island, and the files outside them.
- A `.texture` opens as an image with its mip levels, and a `.lightmap` as the light baked onto one object.
- A `.mesh` opens in the model viewer with its levels of detail and materials.

The game keeps every file once, whichever package it's in, so a model finds its textures across all of them.

Press **F6** in the game tab to fly over the island. It opens in a few seconds and nothing is cached. It's drawn with the
game's own arithmetic: the light baked onto each object, the sun and its shadows, the light probes, the fog and sky,
the clouds, the sea and its pools, wind in the plants, the grass blade by blade, the exposure, the filmic curve and the
vignette, all read from the installed game. The sun never moves in The Witness, so the hour changes nothing.

## Limits

- The puzzles drawn on the panels are made by the game's code, not stored in its files. A panel shows its background colour.
- The island is shown as a new game starts: doors shut, lasers off, and what the game hides until later left out.
- One light probe shows at a time, faded between; the game blends up to four.
- The sea mirrors what's on the screen and the sky, where the game draws the island again from below.
- The fog boxes inside some caves and buildings, and particles, aren't drawn.
- Skinned models are shown in their stored pose. Their animations aren't read.

## How it's built

[Witfury](../../../GameLibraries.props) reads the formats; this folder turns them into scenes and draws them.

| Folder | What's in it |
| --- | --- |
| `Files` | `data-pc.zip` and its packages as folders, and every file by name |
| `Rendering` | A mesh as a scene, its materials, one shader program per kind of surface, and the frame's values |
| `World` | The island's index, its lightmaps packed into atlases, its light probes, sky and exposure |
| `Shaders` | `common.hlsl` has the lighting every surface shares; each other file is one kind of surface |

Each object has a lightmap of its own, so a placement carries the number of its record (`WorldLodNode.TintValue`)
instead of the material binding a texture. The records and the two atlases are bound with the light (`frame.hlsl`).

The tests that read the real game look for it in `HIKARI_TEST_WITNESS`, or in the app's settings.
