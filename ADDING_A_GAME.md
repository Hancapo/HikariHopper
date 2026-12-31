# Adding a game to HikariHopper

Start with one installation and a read-only archive. That gets the game into Settings, the launcher, tabs, search and extraction. Add editing, viewers and a world independently. HikariHopper compiles the registered games into its Native AOT executable.

## Try the sample

Follow the [build instructions](README.md#building), then run the small end-to-end tests from the repository root.

```powershell
dotnet test --project tests/HikariHopper.Tests.csproj -c Release --filter-class '*ThirdGameTests'
```

[SampleGame.cs](tests/SampleGame.cs) implements a game with one edition. A `.bundle` contains one entry, `note.txt`, whose bytes are the whole file. [ThirdGameTests.cs](tests/ThirdGameTests.cs) creates a temporary installation and exercises the explorer. [SampleGame.Viewers.cs](tests/SampleGame.Viewers.cs) adds empty model and texture fixtures to check viewer selection. Only the test process registers this game.

## Put a game in the app

To try the same archive in the app, use a distinct name and extension so the demo and the fixture can coexist.

1. Create `src/Games/Demo/HikariHopper.Demo.csproj` with the following contents.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="../../Project.props" />
  <PropertyGroup>
    <IsAotCompatible>true</IsAotCompatible>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../Engine/HikariHopper.Engine.csproj" />
  </ItemGroup>
</Project>
```

2. Copy **only** [SampleGame.cs](tests/SampleGame.cs) to `src/Games/Demo/DemoGame.cs`. Use namespace `HikariHopper.Games.Demo`. Change `internal sealed partial class SampleGame()` to `public sealed class DemoGame()`. Replace `Sample` with `Demo`, `sample` with `demo` and `.bundle` with `.demo` throughout the copy. This gives the game its own executable name, settings key and archive extension.
3. Add `<ProjectReference Include="Games/Demo/HikariHopper.Demo.csproj" />` alongside the other games in [the app project](src/HikariHopper.csproj). Add `<Project Path="src/Games/Demo/HikariHopper.Demo.csproj" />` to [the solution](HikariHopper.slnx).
4. Append `new Games.Demo.DemoGame()` to the list passed to `GameCatalog.Register` in [GameModules.cs](src/GameModules.cs). Registration order controls launcher order and which matching executable wins.
5. Build and run the app. In a new empty folder, create an empty file named `Demo.exe` and a text file named `hello.demo`. The app checks for the file name and never runs this marker. Choose that folder in Settings, open Demo Game, then open `hello.demo`. Extract `note.txt` and compare its contents to `hello.demo`. The archive should be read-only and the World control absent.

## Replace the sample reader

Keep the installation rules and adapters in the game project. Keep binary parsing and serialization in the game's format library. For a library that uses CommonFury, pass the same `CommonFuryRoot` and Release configuration as [GameLibraries.props](GameLibraries.props). Scope a new dependency to its consumers. If importing that props file, set `UsesFiveFury` and `UsesRedFury` to `false` for libraries the game does not use.

- Give each game and edition stable IDs. Edition IDs and settings keys must be unique across the catalog. Put the executable, display name and mark colour on each edition. A single unnamed edition appears as Standard.
- By default the app looks for the edition's executable. Override [GameModule.IsInstallation](src/Engine/Core/GameModule.cs) for a game identified by another marker, such as a versioned data file. Return false for inaccessible or unrelated folders. Keep detection cheap because Settings calls it as the user types.
- Implement [GameModule.Load](src/Engine/Core/GameModule.cs) with the detected edition ID and the game's own `ArchiveKeys` type. For an unencrypted game, an empty record works. Use `InstallationProblem` for a reason Settings can show before loading.
- Supply one [ArchiveFormat](src/Engine/Core/Archives/ArchiveFormat.cs) with the leading dot. A unique extension can use a null signature and validate in its reader. Games sharing an extension need distinct four-byte little-endian signatures. The reader must also handle a standalone archive with no game keys.
- Return an [ArchiveNode](src/Engine/Core/Archives/ArchiveNode.cs) with stable entries, paths relative to that archive and an empty root path. Keep the directory tree, enumeration and path lookup consistent. Validate sizes and offsets, stream large files in `CopyTo`, and release open handles in `ReleaseFile`. Reject invalid nested data with `InvalidDataException`.
- Check mixed-case extensions, malformed files, search results and extraction without a game installation. Add a project reference in [the tests](tests/HikariHopper.Tests.csproj) when tests use your game's types directly.

## Add capabilities as they work

**Writing.** Leave `ArchiveFormat.Writing` and `ArchiveNode.Writing` null for read-only formats. For a writable format, expose the same [ArchiveWriting](src/Engine/Core/Archives/ArchiveWriting.cs) instance on both. Test create, reopen, replace, rename, delete and failed saves on disposable copies. Verify untouched entries survive. Implement `ReleaseArchive` and `FileChanged` if the game holds handles or caches files. Empty texture dictionary creation requires both a dictionary format and `NewTextureDictionary`.

**Viewers.** For internal engine APIs, add `<InternalsVisibleTo Include="HikariHopper.Demo" />` in [the engine project](src/Engine/HikariHopper.Engine.csproj), using the real assembly name. Implement [ModelFormat](src/Engine/Rendering/Scene/ModelFormat.cs) and [TextureDictionaryFormat](src/Engine/Textures/TextureDictionaryFormat.cs) through the module. Return null from `Kind` for unsupported names. Specify whether a model is drawable, its nearby dictionaries in priority order and the dictionary extension. If two games share model extensions, keep their name-only rules compatible because the first matching module handles those lookups. Model decoding checks the name and four-byte signature. Dictionary decoding uses the signature alone, so it must be unambiguous. Use `ModelInputs` for installation-dependent lookups. Verify opening from both a folder and a search result.

**Rendering and world.** Start with one decoded asset. Supply material families and lighting where needed. Follow [RDR2's project](src/Games/Rdr2/HikariHopper.Rdr2.csproj) for shader resources, manifest and compilation. Only set `SupportedGame.Landmark` when `BuildWorld` can return a working [WorldIndex](src/Engine/Core/GameWorld.cs). Return null for another game's keys. Test cancellation, cache invalidation, streaming and reopening before enabling the world.

## Keep a game in its own repository

A game can live outside this repository and still compile into the app. Its repository holds only the game, so there is no fork to merge.

```text
PrivateGames.cs                          names the modules
Directory.Build.props                    imports this repository's
Games/Demo/HikariHopper.Demo.csproj      one project per game, named as its assembly
tests/                                   optional, built into the test project
```

Set `HIKARI_PRIVATE_GAMES` to that folder and build as usual. The projects are found by their place, get the engine's internals, and everything builds into the folder's `artifacts`. `PrivateGames.cs` is the only registration:

```csharp
using HikariHopper.Core;

namespace HikariHopper;

internal static partial class GameModules
{
    static partial void AddPrivateGames(List<GameModule> games) => games.Add(new Games.Demo.DemoGame());
}
```

Give each game's project `<InternalsVisibleTo Include="HikariHopper" />` and `HikariHopper.Tests` as the games here do. Such a build is a dev build and never updates itself. `tools/release.ps1` refuses to run while the variable is set.

## Verify the integration

Run the full suite from the test project so the game libraries use their Release configuration.

```powershell
dotnet test --project tests/HikariHopper.Tests.csproj -c Release
```

Check the launcher with the new game both configured and missing. Open the same archive from its game folder and from the file picker. Test search, extraction and any unsupported commands with a small synthetic fixture. For a writable format, reopen the result with the game's library and check its contents. Keep installation files and proprietary assets out of the repository.
