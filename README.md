# AssetRipper Remastered

An unofficial fork of [AssetRipper](https://github.com/AssetRipper/AssetRipper), the tool for analyzing Unity game files and converting their assets back into a Unity project. It is not made, endorsed or supported by the AssetRipper maintainers.

AssetRipper Remastered keeps everything AssetRipper does and adds four features. Their goal is an exported project that opens in Unity, compiles, and keeps its scenes, components and Inspector data intact.

## What's new

| Feature | What it does |
|---|---|
| **Static Mesh Separation** | Unity merges static geometry into "Combined Mesh" objects when it builds a game. This splits those back into the individual meshes, reuses the original mesh assets where they still exist, and rewires every renderer. |
| **Script Content Level 3** | Recovers IL2CPP method bodies, but only where the result can be verified against the machine code. Everything else stays a safe stub, and a report explains why. On the test corpus, 760 recovered bodies were compared with the original IL: 0 differ. |
| **Just Make It Compile** | Turns game scripts into compile-safe shells. Types, serialized fields, signatures, Unity callbacks and event targets are kept, and method bodies become safe stubs, so the project compiles on first import. |
| **Restore Package Script References** | Detects scripts that come from Unity packages, such as TextMeshPro, uGUI, Cinemachine and the Input System. Components then point at the real package scripts, and the packages are added to `Packages/manifest.json`. The embedded index covers 58 packages in 384 versions. |

All four are in the settings page:
- **Enable Static Mesh Separation** is on by default.
- **Script Content Level 3** is in the Script Content Level dropdown.
- **Just Make It Compile** and **Restore Package Script References** are checkboxes, off by default. The two are independent.

With every new setting off, exports are the same as upstream AssetRipper's.

Each export with Level 3, Just Make It Compile or package restoration also writes `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md`, with a `.json` version. It describes:
- what was recovered or shelled;
- which packages were restored, and why;
- every missing script reference.

## Results

Every exported corpus project was imported into Unity and compared with the original. That covers Unity 2021.3, 2022.3, 6000.0 and 6000.3; Mono, IL2CPP ARM64 and IL2CPP x86-64 builds; and Hybrid and Decompiled script modes:

- **Every configuration with a new setting compiles on first import,** with 0 errors and 0 missing scripts.
- **Game scripts' serialized fields are preserved** at 100 %. UnityEvents and AnimationEvents are all kept.
- **With package restoration,** all package components use the real package scripts. Built-in component data that the packages maintain, such as TextMeshPro meshes and Canvas scaling, matches the original project.

Real games were tested too. Details and limitations are in [`Remastered/Reports`](Remastered/Reports):

| Report | Covers |
|---|---|
| [ScriptRecovery_ValidationMatrix.md](Remastered/Reports/ScriptRecovery_ValidationMatrix.md) | Every test run and its numbers |
| [Level3_Reconstruction_FinalReport.md](Remastered/Reports/Level3_Reconstruction_FinalReport.md) | Script Content Level 3 |
| [JustMakeItCompile_Report.md](Remastered/Reports/JustMakeItCompile_Report.md) | Just Make It Compile |
| [PackageScriptReferenceRestoration_Report.md](Remastered/Reports/PackageScriptReferenceRestoration_Report.md) | Restore Package Script References |
| [StaticMeshSeparation_FinalReport.md](Remastered/Reports/StaticMeshSeparation_FinalReport.md) | Static Mesh Separation |
| [ScriptRecovery_KnownLimitations.md](Remastered/Reports/ScriptRecovery_KnownLimitations.md) | What does not work yet |

## Building

You need the [.NET SDK](https://dotnet.microsoft.com/download) **10.0.401 or newer**. Older .NET 10 SDKs cannot compile this repository.

Build:
```
dotnet build Source/AssetRipper.GUI.Free/AssetRipper.GUI.Free.csproj -c Release
```

Run the tests, one test project at a time:
```
dotnet test Source/AssetRipper.Tests/AssetRipper.Tests.csproj
```

Publish a self-contained Windows build:
```
cd Source/AssetRipper.GUI.Free
dotnet publish -c Release -r win-x64
```

The executable is written to `Source/0Bins/AssetRipper.GUI.Free/Release/win-x64/publish/`.

## Staying up to date with AssetRipper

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
* Not sponsored by or affiliated with Unity Technologies or its affiliates. "Unity" is a registered trademark of Unity Technologies or its affiliates in the U.S. and elsewhere.
* Use it on games you made or have the right to analyze.
