# AssetRipperRemastered

**A more frequently updated version of [AssetRipper](https://github.com/AssetRipper/AssetRipper),** the tool for analyzing Unity game files and turning them back into a Unity project.

AssetRipperRemastered is an unofficial fork. It is not made, endorsed or supported by the AssetRipper maintainers.

## Why this fork

The goal is simple: **an AssetRipper that keeps up.**

- **Upstream changes arrive sooner.** AssetRipper's improvements are merged in regularly, instead of waiting for the next official release.
- **Fixes ship faster.** Bugs found on real games are fixed here directly. Each update comes with tests run on real Unity versions and real games.
- **Nothing is taken away.** Everything AssetRipper does still works the same. With the extra settings described below left off, exports match AssetRipper's.

## Also included

A few extra export features are included as well. All of them are optional, in the settings page:

| Feature | What it does |
|---|---|
| **Static Mesh Separation** (on by default) | Unity merges static geometry into "Combined Mesh" objects when it builds a game. This splits them back into the individual meshes and rewires every renderer. |
| **Script Content Level 3** | Recovers IL2CPP method bodies, but only where the result can be checked against the game's machine code. Everything else stays a safe stub, and a report explains why. |
| **Just Make It Compile** | Turns game scripts into compile-safe shells: fields, signatures and Unity callbacks are kept, and method bodies become stubs. The project then compiles on first import. |
| **Restore Package Script References** | Components that use Unity packages, such as TextMeshPro, uGUI, Cinemachine and the Input System, point at the real package scripts. The packages are added to the project's manifest. |

The main window also has a few things upstream doesn't:

| Feature | What it does |
|---|---|
| **Android APK + OBB import** | Pick an APK, then add its main and patch OBB files if the game has them (they're optional). The files are checked against each other and loaded as one game, with the patch overriding the main OBB. See [AndroidApkObbImport.md](Remastered/Reports/AndroidApkObbImport.md). |
| **Export Unity Package** | Exports the game as a single `.unitypackage` instead of a project folder. GUIDs, `.meta` files and folders are kept, so references between assets still work when you import it into any Unity project. See [UnityPackageExport.md](Remastered/Reports/UnityPackageExport.md). |
| **Unity 7 and CoreCLR games (experimental)** | Reads Unity 7's new file formats and detects CoreCLR games as CoreCLR, not Mono. The test project re-imports into Unity 7 with no compile errors and 99.9% of properties intact; shaders, compute shaders and animation clips from Unity 7 builds can't be read yet, and the app warns you when you load a Unity 7 game. See [Unity7CoreClrSupport.md](Remastered/Reports/Unity7CoreClrSupport.md). |
| **MCP server for coding tools** | Start it with `--headless --port 5731 --mcp-tools` and MCP clients such as Claude Code, Codex or Cursor can load games (APK + OBB too), inspect assets, scenes and scripts, look up GUIDs and PathIDs, change settings and run, pause and cancel exports. Answers are small, structured and paged instead of huge logs. Everything stays local; no API key or online service is involved. See [McpServer.md](Remastered/Reports/McpServer.md). |
| **Update check** | When you open AssetRipperRemastered it asks GitHub for the newest release, in the background, and shows a bar at the top of the page if you're out of date. If it can't connect, nothing happens. Turn it off in Settings or with `--no-update-check`. See [UpdateCheck.md](Remastered/Reports/UpdateCheck.md). |
| **Pause, resume and cancel exports** | Exports show a progress bar with Pause, Resume and Cancel buttons. Cancelling cleans up the half-finished export and leaves whatever was already in the folder alone. See [ExportControls.md](Remastered/Reports/ExportControls.md). |

These were tested on Unity 2021.3, 2022.3, 6000.0 and 6000.3, on Mono and IL2CPP builds, and on real games. The results and the known limitations are in [`Remastered/Reports`](Remastered/Reports).

### How these features were made

**No AssetRipper Premium code was decompiled, disassembled or copied to build them.**

- All code here was written from AssetRipper's open-source code.
- Behavior came from Unity's own behavior and from testing exported projects in the Unity editor.
- Where AssetRipper Premium has a similar feature, it was treated as a black box, the way any user sees it. Only these were consulted:
  - its public feature descriptions;
  - the setting names in its interface;
  - the logs and exported projects its runs produced.
- Premium's code was never decompiled or analyzed.

The design notes in [`Remastered/Reports`](Remastered/Reports) describe how each feature works.

## Building

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) (**11.0.101 or newer**).

Build:
```
dotnet build Source/AssetRipper.GUI.Free/AssetRipper.GUI.Free.csproj -c Release
```

Run every test project, or one with `--project`:
```
dotnet test
dotnet test --project Source/AssetRipper.Tests/AssetRipper.Tests.csproj
```

Publish a self-contained Windows build:
```
cd Source/AssetRipper.GUI.Free
dotnet publish -c Release -r win-x64
```

The executable is written to `Source/0Bins/AssetRipper.GUI.Free/Release/win-x64/publish/`.

## Merging upstream changes

This repository keeps AssetRipper's full history, so upstream changes merge normally:
```
git remote add upstream https://github.com/AssetRipper/AssetRipper.git
git fetch upstream
git merge upstream/master
```

## Contact

Questions, bug reports and suggestions: **rtxgorillagames@gmail.com**

Please don't contact the AssetRipper maintainers about this fork.

## Credits and legal

* This project is based on [AssetRipper](https://github.com/AssetRipper/AssetRipper) by ds5678 and its [contributors](https://assetripper.github.io/AssetRipper/articles/Credits.html). If you find it useful, consider [supporting the original project](https://github.com/AssetRipper/AssetRipper#tips).
* Licensed under the [GNU General Public License v3.0](LICENSE.md), like AssetRipper.
* Not affiliated with AssetRipper's maintainers or with the makers of AssetRipper Premium.
* Not sponsored by or affiliated with Unity Technologies or its affiliates. "Unity" is a registered trademark of Unity Technologies or its affiliates in the U.S. and elsewhere.
* Use it on games you made or have the right to analyze.
