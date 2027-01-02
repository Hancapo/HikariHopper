<p align="center">
  <img src="src/Assets/Branding/hikarihopper-banner.png" alt="HikariHopper" width="640">
</p>

<p align="center">
  A Windows modding toolkit for <strong>GTA V</strong>, <strong>Red Dead Redemption 2</strong>, <strong>Watch Dogs</strong> and <strong>The Witness</strong>.<br>
  Browse archives, inspect models and textures, and fly through each game's world.
</p>

<p align="center">
  <a href="https://github.com/Hancapo/HikariHopper/releases/latest/download/HikariHopper-win-x64.zip"><img src="https://img.shields.io/badge/Download-Windows%20x64%20%C2%B7%20ZIP-7C83DB?style=for-the-badge" alt="Download the latest HikariHopper for Windows x64 (ZIP)"></a>
</p>

<p align="center">
  <a href="#getting-started">Getting started</a>
  · <a href="https://github.com/Hancapo/HikariHopper/releases">All releases</a>
  · <a href="CHANGELOG.md">Changelog</a>
  · <a href="#building">Build from source</a>
</p>

<p align="center">
  <img src=".github/screenshots/vehicle.png" alt="GTA V vehicle in the 3D viewer with the game's paint colours" width="900">
</p>

## Getting started

1. Extract the ZIP to a folder you can write to and run `HikariHopper.exe`. The app can update itself
   and doesn't require a separate .NET installation. It needs a processor with AVX2 (most Intel ones since 2013 and AMD ones since 2015).
2. Open **Settings → Games** and select the installation folder that contains the files listed below.
3. Open the game from the start page. Press **F6** to switch between **Files** and **World**. The 3D views use Direct3D 12.

| Game | Installation folder contains | Archive support |
| --- | --- | --- |
| Grand Theft Auto V | `GTA5.exe` (Legacy) or `GTA5_Enhanced.exe` (Enhanced) | Read and edit RPF7 |
| Red Dead Redemption 2 | `RDR2.exe` version **1.0.1491.50** only | Read and edit RPF8 |
| [Watch Dogs (2014)](src/Games/WatchDogs/README.md) | `bin\Watch_Dogs.exe` and `data_win64` | FAT/DAT, **read-only** |
| [The Witness (2016)](src/Games/Witness/README.md) | `witness64_d3d11.exe` and `data-pc.zip` | Packages, **read-only** |

**Before editing**, back up the RPF or work on a copy. Saving a file inside an archive can change the archive itself.

## Features

### Find and edit files

Browse nested archives like folders. Press **Ctrl+Shift+F** to search the whole game or **Ctrl+F** to
search the current folder. Select a result and press **Enter** to open it or **Ctrl+Enter** to see
the other files in its folder.

| ![Explorer showing a folder inside a nested archive](.github/screenshots/explorer.png) | ![Texture dictionary with a selected texture and its preview](.github/screenshots/textures.png) |
| --- | --- |
| **Explorer** · Filter by file type or size and bookmark locations inside archives. | **Texture editor** · Inspect colour channels and mip levels, then press **Ctrl+E** to extract a DDS. |

In GTA V and RDR2, you can create archives, add or replace files, and edit text files and texture
dictionaries directly inside an RPF. Use **Save as** to keep a separate copy.

For Watch Dogs, keep each `.fat` index beside its `.dat` file. Built-in file lists resolve known paths
offline. The [Watch Dogs guide](src/Games/WatchDogs/README.md) includes example XBT textures and XBG
models, preview limitations and instructions for adding lists with `DOGSFURY_FILELISTS`.

### Find names and calculate hashes

Open **Tools → Hash Collider** from any tab, including the start page. Choose **JOAAT** or **Murmur64** and
press **Enter**. Type a name to calculate its hash, or enter a hash as decimal, `0x…` or `hash_…` to find
matching strings. Quote a numeric name to treat it as text. Click a result to copy it, or use **Copy all**.

Open the gear and choose **Dictionaries → Add…** to select one or more UTF-8 text files with one name per
line. Check the lists to search and press **Apply**. The tool reads enabled dictionaries in the order shown,
then checks file names from an existing search index. Built-in lists cover shader and parameter
names, technical terms, ambient audio, English (including inflected forms), Spanish, Portuguese, Italian
and Japanese. Each language has its own checkbox. Japanese uses lowercase ASCII romaji only and includes
common variants such as `tokyo` and `toukyou`. Other languages keep accented letters.
The executable embeds the built-in word lists compressed with Brotli and reads them into memory on first use.
**Common words** is a separate, compact English list
for building short phrases of up to four words. **Apply** saves the file paths, search order and checkboxes
across restarts. Missing files stay listed and are skipped until they return. Removing a custom list
leaves its file on disk.

Paste several hashes, or type each one and press **+**, to name them in one search. Each gets a row with its
likeliest name, and **+4** opens the other candidates. Lines, commas and spaces all separate hashes, and `0x`
is optional. **Max results** counts for each hash.
**Copy all** gives a `0xB779A091 = adder` line for every hash with a name. Names marked **Combined** are guesses:
with 32-bit hashes, almost any hash matches some combination of words.

The gear offers three search modes.

- **Automatic** checks whole names first. It then tries nearby numbers and substitutions (**Inferred**)
  and joins fragments, abbreviations and digits (**Combined**). These guesses sample up to 65,536 names
  per list and 131,072 in total. Raising **Max results** above five for JOAAT also looks for alternatives
  to known names. With only individual ASCII characters as input, HH uses them as an alphabet.
- **Words** uses all eligible words from the enabled lists, including words from different
  files. Choose a starting and ending count from 1 to 64. Narrow the lists before trying many words.
  The number of candidates grows exponentially. Set both counts to 1, prefix to `verus_` and suffix
  to `_spec` to search for a single missing word in `verus_lifeguard_spec` (`0x55F187E9`).
  Separate alternatives with commas. For example, `_,-` tries underscores and hyphens in any order.
  **Optional** lets each gap omit the separator. Clear the field to join words directly.
- **Characters** builds strings from the ASCII characters you specify. Set the minimum length to 10
  to skip shorter strings. Prefixes and suffixes count toward the length in both directed modes.

**Exclude** takes characters to avoid, written together (`#.0123456789`). Words and guessed names containing any
of them are skipped. Prefixes, suffixes and separators you typed are kept.

Lengths are UTF-8 bytes, including separators. **Exact** uses the maximum as the required length.
**Match case** preserves the original spelling for both hashing and searching. Leave **Max results**
empty to run until the patterns finish or you stop the search. Results use memory as they accumulate.
**Pause** keeps your position in the current search. The × on a result removes it from the current list
and from **Copy all**. Matching hashes alone do not establish original names.

Name searches use DirectCompute on Windows with Shader Model 6.0. Murmur64 also requires 64-bit shader
arithmetic. Generating arbitrary 64-bit collisions can take a very long time. Press **Esc** to stop a
search or return to the explorer when idle.

### Inspect models and explore worlds

Open a model and press **P** to show its parts. Use **1–4** to compare levels of detail or **K** to
check collision geometry. On GTA V vehicles, try the game's paint combinations or choose a colour
for each paint slot. You can also select a part, edit its shader parameters and save the model.

| ![Daytime view over Los Santos in GTA V](.github/screenshots/gta-world.jpg) | ![Sunset over a river valley in Red Dead Redemption 2](.github/screenshots/rdr2-world.jpg) |
| --- | --- |
| **Grand Theft Auto V** · Los Santos | **Red Dead Redemption 2** · River valley at sunset |

In **World**, fly with **WASD**, descend with **Q** and climb with **E**. Hold **Shift** to fly faster.
The world loads around the camera as you travel. Change the time of day to see the light shift
across the landscape or watch the street lamps come on in Chicago.

For more controls, open **Help → Keyboard shortcuts**.

### Edit GTA V maps (unreleased)

In a [development build](#building), press **O** in **World** to open the **Asset Browser**.
Pick an object, turn it with the mouse wheel and click to place it. Use **Surface** to align it
with a slope or **Connector** to snap compatible stunt track pieces together.

You can also move, duplicate or delete existing objects. Choose **Save** to select the maps to
write as `.ymap` files in a folder of your choice. The original maps stay in the game archives.

## Building

HikariHopper uses Avalonia and .NET 11. On Windows, install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), 11.0.101 or newer.
The build uses the DirectX Shader Compiler (DXC) from NuGet to compile the HLSL shaders.

Check out all three game libraries. Paths are relative to the HikariHopper repository root.
If a checkout is elsewhere, set its environment variable to the checkout root before building.

| Library | Default path | Environment variable |
| --- | --- | --- |
| FiveFury.NET | `..\..\FiveFury.NET` | `FIVEFURY_ROOT` |
| RedFury.NET | `..\..\RedFury.NET` | `REDFURY_ROOT` |
| DogsFury | `..\..\DogsFury` | `DOGSFURY_ROOT` |
| Witfury | `..\..\Witfury` | `WITFURY_ROOT` |

From the repository root, initialise CommonFury and WDFileLists, then build and run the app.
All three libraries share this checkout of CommonFury, so you can skip their own submodules.

```powershell
git submodule update --init
dotnet build HikariHopper.slnx -c Release
dotnet run --project src -c Release
```

The app's own controls are shown live, in every form, by the control gallery:

```powershell
dotnet run --project tools/ControlGallery -c Release
```

To add support for another title, follow [Adding a game](ADDING_A_GAME.md) for a working example and integration tests.

## Tests

```powershell
dotnet test --solution HikariHopper.slnx -c Release
```

Tests that need game files look in HikariHopper's settings, then check Steam for GTA V Legacy and
RDR2. They skip missing games and work on copies of files they change.

To override detection, set `HIKARI_TEST_LEGACY`, `HIKARI_TEST_RDR2` or `HIKARI_TEST_WATCHDOGS` to the
corresponding installation folder. Set `HIKARI_TEST_SKIP_GAMES=1` to skip all tests that need a game.

## Releasing

Install the Visual Studio C++ build tools for Native AOT and pass a GTA V installation to the
[release script](tools/release.ps1).

```powershell
pwsh tools/release.ps1 -GameRoot "D:\Path\To\Grand Theft Auto V"
```

The script checks compiler warnings, runs `HikariHopper.exe --self-test` and verifies that the app
opens a window. It puts the portable ZIP and update packages in
`artifacts\HikariHopper-<version>-win-x64-updates\` and prints the `gh release create` command.
Keep the ZIP named `HikariHopper-win-x64.zip` so the download button always points to the latest release.
