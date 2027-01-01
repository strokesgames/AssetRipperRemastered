# AssetRipperRemastered

[![Remastered CI](https://github.com/strokesgames/AssetRipperRemastered/actions/workflows/remastered-ci.yml/badge.svg?branch=main)](https://github.com/strokesgames/AssetRipperRemastered/actions/workflows/remastered-ci.yml)
[![Latest release](https://img.shields.io/github/v/release/strokesgames/AssetRipperRemastered?include_prereleases&sort=semver)](https://github.com/strokesgames/AssetRipperRemastered/releases)
[![License: GPL-3.0](https://img.shields.io/github/license/strokesgames/AssetRipperRemastered)](LICENSE.md)

AssetRipperRemastered is an unofficial fork of [AssetRipper](https://github.com/AssetRipper/AssetRipper), the tool for analyzing Unity game files and exporting them as Unity projects. It is updated more often than AssetRipper's official releases: upstream improvements and fixes are merged in regularly instead of waiting for the next release. It also adds optional tools for getting a complete, working Unity project out of a build, such as recovering IL2CPP method bodies, making exported scripts compile, separating static batched meshes and exporting a `.unitypackage`.

AssetRipperRemastered is not made, endorsed or supported by the AssetRipper maintainers.

(star if you found it useful and want to help promote us!)

## Download and run

Download the archive for your platform from the [Releases](https://github.com/strokesgames/AssetRipperRemastered/releases) page. 2.0.0-remastered.1 was a pre-release; every release since 2.0.0-remastered.2 is a regular release.

| Platform | Archive |
|---|---|
| Windows x64 | `AssetRipperRemastered_win_x64.zip` |
| Windows ARM64 | `AssetRipperRemastered_win_arm64.zip` |
| Linux x64 | `AssetRipperRemastered_linux_x64.tar.xz` |
| Linux ARM64 | `AssetRipperRemastered_linux_arm64.tar.xz` |
| macOS Intel | `AssetRipperRemastered_mac_x64.tar.xz` |
| macOS Apple silicon | `AssetRipperRemastered_mac_arm64.tar.xz` |

Each archive has the same layout as AssetRipper's official release archives: the executable (`AssetRipper.GUI.Free.exe` on Windows, `AssetRipper.GUI.Free` elsewhere), the capstone native library and `compile_time.txt`. It is a self-contained native executable, so nothing has to be installed, not even .NET.

1. Extract the archive into a folder you can write to, and keep the three files together.
2. On macOS, clear the quarantine attribute, as with AssetRipper, for example with `xattr -d com.apple.quarantine AssetRipper.GUI.Free libcapstone.dylib`.
3. Run `AssetRipper.GUI.Free.exe` on Windows, or `./AssetRipper.GUI.Free` from a terminal on Linux and macOS. It runs in a console window, and the web interface opens in your default browser at `http://127.0.0.1:<port>`.

Command-line options:

| Option | Effect |
|---|---|
| `--headless` | Do not open a browser window. |
| `--port <n>` | Serve the web interface on this port instead of a random free one. |
| `--log-path <file>` | Write the log to this file instead of next to the executable. |
| `--no-update-check` | Do not ask GitHub for a newer release at startup. |

Files the program writes next to the executable:

| File or folder | Contents |
|---|---|
| `AssetRipper_<date>_<time>.log` | The log of each run. The five newest are kept. |
| `AssetRipper.Settings.json` | Your settings, written only when **Save Settings to Disk** is on in Settings. |
| `Ripped/` | The default export folder. You can pick another one when you export (Export > Export All Files). |
| `temp/` | Scratch files. It can be deleted while the program is not running. |

The version is shown at the bottom of every page, for example "AssetRipperRemastered 2.0.0-remastered.1" followed by the source commit, and in the log ("AssetRipperRemastered Version: ...").

## What's different from AssetRipper

- **Upstream changes arrive sooner.** AssetRipper's improvements and fixes are merged in regularly. The current release, 2.1.0-remastered.2, is AssetRipper 2.1.0 plus the three upstream commits made since that release (up to 2026-12-31).
- **Extra fixes.** Bugs found on real games are fixed here, for example WAV files with empty header sizes, Unity 6 PlayerSettings, the rendering layers of URP lights and decals, decompiled Netcode and Mirror scripts that C# rejected, the baked lighting of Unity 6 games, and games with damaged files, which used to end the whole export. See [CHANGELOG.md](CHANGELOG.md).
- **Extra features**, listed below. Most are optional: settings on the Additional Features tab of the Settings page, new buttons and sections on the Commands page, and the scene viewer in the View menu. The ones marked "Always on" are fixes. Only Static Mesh Separation and the update check are on by default; with Static Mesh Separation and the other new recovery settings off, and a Shader Export Format other than Decompilation (Beta), exports match upstream AssetRipper's, apart from the bug fixes listed in the [changelog](CHANGELOG.md), such as Unity 6 PlayerSettings, rendering layer masks and decompiled scripts that C# would reject.
- **Small behavior changes.** Exports started from the web interface are written to a staging folder next to the destination and replace it only once they are complete, and only one export runs at a time. At startup the program asks GitHub whether a newer AssetRipperRemastered release exists; this can be turned off.

## Features

| Feature | What it does | Details |
|---|---|---|
| **Shader Decompilation** (beta) | The Decompilation (Beta) shader export format: exports shaders as ShaderLab with readable HLSL rebuilt from their compiled programs instead of dummy shaders, from Direct3D 11 (DXBC and DXIL, geometry and tessellation stages included), Vulkan, OpenGL ES/Core and Metal programs, and compute shaders as `.compute` files. Any shader that can't be decompiled gets the usual dummy shader, and a report lists every shader and compute shader with its status. Shader Graph Reconstruction (beta, experimental) also rebuilds editable URP and HDRP Lit and Unlit graphs; they are reconstructions, not the original graphs. | [Report](Remastered/Reports/ShaderDecompilation.md) |
| **Static Mesh Separation** (on by default) | Unity merges static geometry into "Combined Mesh" objects when it builds a game. This splits them back into the individual meshes and rewires every renderer. | [Report](Remastered/Reports/StaticMeshSeparation_FinalReport.md), [spec](Remastered/Reports/StaticMeshSeparation_Spec.md) |
| **Script Content Level 3** | Recovers IL2CPP method bodies, but only where the result can be checked: compiler-generated members are rebuilt from metadata, and methods are translated from x86-64 or ARM64 machine code, with their ifs, loops, lambdas, `try` blocks and `yield return`, and kept only if they are proven to do the same. That gives 91 % of all methods in Among Us their code back, 80 % in Fall Guys and 82 % in Rec Room, which was made with Unity 2019. Everything else stays a safe stub, and a report explains why. | [Report](Remastered/Reports/Level3_Reconstruction_FinalReport.md) |
| **Just Make It Compile** | Turns game scripts into compile-safe shells: fields, signatures and Unity callbacks are kept, and method bodies become stubs, so the exported project compiles on its first import in most cases. | [Report](Remastered/Reports/JustMakeItCompile_Report.md) |
| **Project Repair** | Compiles the scripts of an exported project with the compiler of your installed Unity editor and repairs what does not compile, until there are no errors or nothing helps any more. Then it compares every method with the one from before the repair, and takes back a repair that changes what the code does. No code of the game runs. Unity only opens a copy of the scripts if you allow it, and that runs the editor parts of the game. | [Report](Remastered/Reports/ProjectRepair.md) |
| **Restore Package Script References** | Components that come from Unity packages, such as TextMeshPro, uGUI, Cinemachine and the Input System, point at the real package scripts, and the packages are added to the project's manifest. | [Report](Remastered/Reports/PackageScriptReferenceRestoration_Report.md) |
| **Save HDR Textures as EXR** | Keeps the full brightness of skies, reflection probes and other HDR textures by saving them as EXR files; PNG files cut off everything brighter than white. | [Report](Remastered/Reports/HdrTextureExport.md) |
| **Baked lighting** | Scenes keep their lightmaps, light probes and reflection probes, also in games made with Unity 6, where every scene used to lose them. Always on. Realtime global illumination does not come back. | [Report](Remastered/Reports/BakedLighting.md) |
| **Characters and Animations in GLB Models** | Export Primary Content writes prefabs and scenes as GLB files without skinned meshes. With this setting they get skeletons, skins, blend shapes and animations, ready for Blender. | [Report](Remastered/Reports/CharactersInGlbModels.md) |
| **Scene viewer** | Fly through the scenes and prefabs of a loaded game in the browser, without Unity and without an export, with the lightmaps and lights of the game and the texts on its boards and signs (TextMesh Pro, `UI.Text` and `TextMesh`, in Mono and IL2CPP games). Click on an object to see its components, script fields, mesh and materials, read the C# of its scripts, or save it alone as a GLB file. The shaders of the game do not run, so effects, shadows and reflections are missing. | [Report](Remastered/Reports/SceneViewer.md) |
| **Android APK + OBB import** | Loads an APK together with its optional main and patch OBB files as one game. The files are checked against each other first, and the patch overrides the main OBB. | [Report](Remastered/Reports/AndroidApkObbImport.md) |
| **Export Unity Package** | Exports the game as one `.unitypackage` instead of a project folder. GUIDs, `.meta` files and folders are kept, so references between assets still work after importing it into any Unity project. | [Report](Remastered/Reports/UnityPackageExport.md) |
| **Pause, resume and cancel exports** | Exports show a progress bar with Pause, Resume and Cancel. Cancelling removes the unfinished export and leaves whatever was already in the destination untouched. | [Report](Remastered/Reports/ExportControls.md) |
| **Damaged games** | One damaged file, asset, script assembly, mesh or texture no longer ends the load or the export. Only the broken part is left out, and the start page and the Commands page list it with the reason. Always on. | [Report](Remastered/Reports/ExportControls.md#what-is-left-out) |
| **Unity 6000.6 games** | Sprites that only a sprite atlas stores are exported, atlases keep their sprites, the shader decompiler (beta) reads the new shader formats, and engine libraries that the editor has itself are left out of the project. Always on. | [Report](Remastered/Reports/Unity6000_6Support.md) |
| **Unity 7 and CoreCLR games** (experimental) | Reads Unity 7's new file formats and detects Windows CoreCLR games as CoreCLR, not Mono. Loading a Unity 7 game shows a warning. | [Report](Remastered/Reports/Unity7CoreClrSupport.md) |
| **Update check** | Shows a bar at the top of the page when a newer release exists, and a line in the settings when you're up to date. It never delays startup, and if it can't connect, nothing happens. | [Report](Remastered/Reports/UpdateCheck.md) |
| **Release builds like upstream's** | Six archives with the same layout as AssetRipper's, and a version that names both the AssetRipper version and the Remastered release. | [Report](Remastered/Reports/ReleaseBuild.md) |

The known limitations of the script recovery features are in [ScriptRecovery_KnownLimitations.md](Remastered/Reports/ScriptRecovery_KnownLimitations.md). Every design note and validation report is listed in [Remastered/Reports](Remastered/Reports/README.md).

## Unity version support

AssetRipperRemastered reads what AssetRipper reads. AssetRipper states that it supports global Unity versions from 3.5.0 to 6000.6.X, with support quality varying between versions. A game made with a Unity version newer than AssetRipper's type information (6000.7) loads with a warning that some assets may be missing or read incorrectly.

**Unity 6000.6** stores sprite atlases and shaders in new formats, and both are read. This was checked with one real 6000.6 game and with the Unity 7 alpha, which stores sprite atlases the same way. No 6000.6 editor was available, so no exported project was opened in 6000.6 itself. See [Unity6000_6Support.md](Remastered/Reports/Unity6000_6Support.md).

**Unity 7 is experimental.** Unity 7's new file formats are read, and Windows games built on CoreCLR are detected and their scripts loaded. It was tested only with the Unity 7000.0.0a23 alpha: the test project, built as a CoreCLR game, exported and re-imported into Unity 7 with 0 compile errors, all 244 components and 99.86% of properties intact. Animation clips, some project settings (such as PlayerSettings) and `[SerializeReference]` values are not restored yet. Linux and macOS CoreCLR games are not detected, Unity 7 IL2CPP games are untested, asset bundles were only tested with one small project, and Restore Package Script References does not know Unity 7's packages yet. Loading a Unity 7 game shows this warning on every page:

> This game was made with Unity 7000.0.0a23. Support for Unity 7 is experimental: the game loads, and most assets, scenes and scripts export, but shaders, compute shaders and animation clips may be missing or wrong, and the exported project may need fixes before it opens cleanly in Unity 7.

## Testing

- 9,554 automated tests (TUnit) run on GitHub Actions on every push to `main` ([remastered-ci.yml](.github/workflows/remastered-ci.yml)).
- A test project built with Unity 2021.3, 2022.3, 6000.0 and 6000.3, as Mono and IL2CPP games, is exported and re-imported into the same Unity version, then compared with the original project. A Mono build of it from Unity 6000.5 is checked the same way.
- The same test project built with Unity 7000.0.0a23 as a CoreCLR game is re-imported into Unity 7 (see above), and an exported `.unitypackage` is imported into a new Unity 6000.0 project with 0 import errors.
- Real games, including Content Warning, Lethal Company, Among Us, Among Us 3D, Gorilla Tag and the Shift At Midnight demo.

## Building from source

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) (**11.0.101 or newer**). From the repository root:

```
dotnet build Source/AssetRipper.GUI.Free/AssetRipper.GUI.Free.csproj -c Release
dotnet test
dotnet test --project Source/AssetRipper.Export.Tests/AssetRipper.Export.Tests.csproj
```

`dotnet test` runs every test project; `--project` runs one. Build output goes to `Source/0Bins`. A `dotnet build` executable needs the .NET 11 runtime.

To make a self-contained Native AOT executable like the released one (this needs the [Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/#prerequisites) for your platform):

```
cd Source/AssetRipper.GUI.Free
dotnet publish -c Release -r win-x64
```

The executable is written to `Source/0Bins/AssetRipper.GUI.Free/Release/win-x64/publish/`. To build a release archive the way the release workflow does, use [`Remastered/Tools/package-release.ps1`](Remastered/Tools/package-release.ps1); see [ReleaseBuild.md](Remastered/Reports/ReleaseBuild.md). Supported editors and IDEs are listed in [BUILDING.md](BUILDING.md).

## Contributing

Bug reports, fixes and features are welcome. Read [CONTRIBUTING.md](.github/CONTRIBUTING.md) first: it explains what belongs here and what belongs upstream, how to report a bug, and the rules that keep upstream merges easy. To report a security problem privately, see [SECURITY.md](SECURITY.md).

## Credits and license

- AssetRipperRemastered is based on [AssetRipper](https://github.com/AssetRipper/AssetRipper) by ds5678 and its [contributors](https://github.com/AssetRipper/AssetRipper/graphs/contributors). If you find it useful, consider [supporting the original project](https://github.com/AssetRipper/AssetRipper#tips).
- The shader decompiler builds on [USCSandbox](https://github.com/nesrak1/USCSandbox) by nesrak1 and its fork [UnityShaderDecompiler](https://github.com/qfprom/UnityShaderDecompiler) by qfprom, on uTinyRipper's shader handling, on 3Dmigoto's DXBC disassembler and on SMOL-V by Aras Pranckevičius. Their licenses are in [Source/Licenses](Source/Licenses).
- The first `[SerializeReference]` fix for Unity object fields was based on [AssetRipper-OdinInspector](https://github.com/qfprom/AssetRipper-OdinInspector) by qfprom. AssetRipper now has its own fix for it (AssetRipper/AssetRipper#2457), which this fork uses.
- Licensed under the [GNU General Public License v3.0](LICENSE.md), like AssetRipper. The third-party libraries the program uses and their licenses are listed on the **Licenses** page of the program (linked in the page footer).
- Not affiliated with AssetRipper's maintainers or with the makers of AssetRipper Premium.
- Not sponsored by or affiliated with Unity Technologies or its affiliates. "Unity" is a registered trademark of Unity Technologies or its affiliates in the U.S. and elsewhere.
- Use it only on games you made or have the right to analyze.

## How the extra features were made

**No AssetRipper Premium code was decompiled, disassembled or copied to build them.**

- All code here was written from AssetRipper's open-source code.
- Behavior came from Unity's own behavior and from testing exported projects in the Unity editor.
- Where AssetRipper Premium has a similar feature, it was treated as a black box, the way any user sees it. Only these were consulted:
  - its public feature descriptions;
  - the setting names in its interface;
  - the logs and exported projects its runs produced.
- Premium's code was never decompiled or analyzed.

The design notes in [Remastered/Reports](Remastered/Reports/README.md) describe how each feature works.

## Contact

- Bugs and feature requests: [open an issue](https://github.com/strokesgames/AssetRipperRemastered/issues/new/choose).
- Security problems: see [SECURITY.md](SECURITY.md).
- Anything else: **rtxgorillagames@gmail.com**

Please don't contact the AssetRipper maintainers about this fork.
