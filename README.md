<p align="center"><img src="src/Assets/Branding/hikarihopper-banner.png" alt="HikariHopper" width="640"></p>

<p align="center">
  <a href="https://github.com/Hancapo/HikariHopper/releases/latest"><img src="https://img.shields.io/github/v/release/Hancapo/HikariHopper?style=for-the-badge&label=release" alt="Latest release"></a>
  <a href="https://github.com/Hancapo/HikariHopper/releases"><img src="https://img.shields.io/github/downloads/Hancapo/HikariHopper/total?style=for-the-badge" alt="Downloads"></a>
  <a href="#features"><img src="https://img.shields.io/badge/games-GTA%20V%20%7C%20RDR2%20%7C%20Watch%20Dogs-7C83DB?style=for-the-badge" alt="Games: GTA V, RDR2 and Watch Dogs"></a>
  <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet" alt=".NET 10"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Hancapo/HikariHopper?style=for-the-badge" alt="License"></a>
</p>

<p align="center">
A modding toolkit for games, for Windows.<br>
Browse a game's folders and archives, then open, edit, extract and repack what is inside them.
</p>

<p align="center"><img src=".github/screenshots/vehicle.png" alt="A vehicle in the 3D viewer, painted as the game paints it" width="900"></p>

<table>
  <tr>
    <td width="50%"><img src=".github/screenshots/rdr2-world.jpg" alt="Red Dead Redemption 2's world at sunset, over a river valley"></td>
    <td width="50%"><img src=".github/screenshots/gta-world.jpg" alt="GTA V's world over Los Santos by day"></td>
  </tr>
  <tr>
    <td align="center">Fly through Red Dead Redemption 2's world</td>
    <td align="center">Fly through GTA V's world</td>
  </tr>
  <tr>
    <td width="50%"><img src=".github/screenshots/explorer.png" alt="Browsing a nested archive in the explorer"></td>
    <td width="50%"><img src=".github/screenshots/textures.png" alt="A texture dictionary in the texture viewer"></td>
  </tr>
  <tr>
    <td align="center">Browse folders and archives, nested ones too</td>
    <td align="center">Inspect and extract textures, channel by channel</td>
  </tr>
</table>

## Features

- Browse a game's folders and RPF archives in tabs, with search.
- Browse Watch Dogs FAT/DAT archives, inspect XBT textures and XBG models, and fly through Chicago with F6.
- Fly through GTA V's and Red Dead Redemption 2's worlds, streamed around the camera and lit
  by each game's own sky, fog and time of day.
- Open models, vehicles, collisions and navmeshes in a 3D viewer that draws them with the
  game's own shaders and finds their textures wherever the game keeps them.
- Pick a vehicle's colours, a level of detail or the time of day, and save models back.
- View texture dictionaries by channel and mip, and extract textures as DDS.
- Read and edit text files, loose or inside RPFs.

Supported games include Grand Theft Auto V (Legacy and Enhanced), Red Dead Redemption 2 and
[Watch Dogs (2014)](src/Games/WatchDogs/README.md). Watch Dogs support is read-only.
Watch Dogs archives use built-in file lists to show known paths offline. Set `DOGSFURY_FILELISTS` to add your own lists.

Built with .NET 10 and Avalonia.

## Building

To support another game, see [Adding a game](ADDING_A_GAME.md) for a working example and integration tests.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), this repository's
CommonFury and WDFileLists submodules (`git submodule update --init`), and checkouts of FiveFury.NET,
RedFury.NET and DogsFury beside this repository's parent folder. For other locations,
set `FIVEFURY_ROOT`, `REDFURY_ROOT` and `DOGSFURY_ROOT` to their checkout paths. All three build on
this repository's CommonFury, so their own submodules aren't needed. The shaders are compiled
for Direct3D 12 as the app is built, which needs [Rust](https://rustup.rs) (`cargo`).

```sh
dotnet build HikariHopper.slnx -c Release
dotnet run --project src -c Release
```

## Tests

```sh
dotnet test --solution HikariHopper.slnx
```

Real-asset checks run when `HIKARI_TEST_LEGACY` points to a GTA V Legacy installation; they
only read from it.

## Releasing

Releases are Native AOT builds, so users don't need .NET installed. Publishing needs the
Visual Studio C++ build tools.

```sh
pwsh tools/release.ps1 -GameRoot "D:\Path\To\Grand Theft Auto V"
```

The script publishes the AOT build and fails on any AOT compiler warning. It then runs
`HikariHopper.exe --self-test` on the native binary against the game and checks that the window
opens. [Velopack](https://velopack.io) (`vpk`, pinned in `dotnet-tools.json`) packs it into
`artifacts\`: the zip people download, which updates itself, and the files the app's updater
reads from the GitHub release. The script ends with the `gh release create` command that
publishes them, with the version's changelog section and a download table as the notes.

## License

HikariHopper is released under the [MIT License](LICENSE). Code it adapts from other projects
keeps its own licence, listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
