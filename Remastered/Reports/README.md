# Reports

Design notes, specifications and validation reports for the features AssetRipperRemastered adds to AssetRipper. Each report describes how its feature works, how it was tested and what it cannot do yet. The project overview is in the [README](../../README.md), and every change is listed in the [changelog](../../CHANGELOG.md).

## Loading and exporting

| Report | Contents |
|---|---|
| [AndroidApkObbImport.md](AndroidApkObbImport.md) | Loading an APK with its main and patch OBB files: the GUI, the HTTP API, the validation rules and the tests with a real split build. |
| [UnityPackageExport.md](UnityPackageExport.md) | Exporting a game as one `.unitypackage`: the package format, GUID handling, limitations and the import check in Unity. |
| [CharactersInGlbModels.md](CharactersInGlbModels.md) | Skeletons, skins, blend shapes and animations in the GLB files of Export Primary Content: what is exported, how to use the files in Blender, the log lines, the limits and the comparison with Unity. |
| [SceneViewer.md](SceneViewer.md) | Walking through the scenes and prefabs of a loaded game in the browser: how to use it, what is drawn and what is not, how materials, texture arrays, lightmaps and texts are read, saving single objects, the comparison with Unity, results and limitations. |
| [ExportControls.md](ExportControls.md) | Pausing, resuming and cancelling exports, the staging folder that makes cancelling safe, what a damaged game loses and where that is listed, and the HTTP API. |
| [Unity7CoreClrSupport.md](Unity7CoreClrSupport.md) | Unity 7's new file formats, CoreCLR game detection and loading, the Unity 7 warning, and the re-import into Unity 7 (experimental). |
| [Unity6000_6Support.md](Unity6000_6Support.md) | What Unity 6000.6 changed: sprite atlases without a list of their sprites, the new shader formats, assemblies that the editor provides, and how each one was checked. |
| [Unity6PlayerSettings.md](Unity6PlayerSettings.md) | Reading PlayerSettings (ProjectSettings.asset) from Unity 6 players: the release-only field that the type trees lack, the iOS thermal settings in newer 6000.3 releases, and how the corrected layouts are chosen. |

## Project recovery

| Report | Contents |
|---|---|
| [ShaderDecompilation.md](ShaderDecompilation.md) | Shader Decompilation and Shader Graph Reconstruction (both beta): what is decompiled per graphics API, the dummy shader fallback, the shader recovery report, results and limitations, and credits. |
| [HdrTextureExport.md](HdrTextureExport.md) | Saving HDR textures as EXR: which formats count, what the files contain, the import settings and how it was tested. |
| [BakedLighting.md](BakedLighting.md) | How scenes keep their lightmaps, light probes and reflection probes, what went wrong with Unity 6, how it was tested and what does not come back. |
| [StaticMeshSeparation_Spec.md](StaticMeshSeparation_Spec.md) | What Unity's static batching does to meshes (measured), what AssetRipper Premium's equivalent setting does (observed from its output), and how this implementation reverses batching and where it deliberately differs. |
| [StaticMeshSeparation_FinalReport.md](StaticMeshSeparation_FinalReport.md) | Static Mesh Separation's implementation, validation results and deliberate differences. |
| [Level3_Reconstruction_Architecture.md](Level3_Reconstruction_Architecture.md) | How Script Content Level 3 rebuilds and verifies IL2CPP method bodies, and the rules it never breaks. |
| [Level3_Reconstruction_FinalReport.md](Level3_Reconstruction_FinalReport.md) | Script Content Level 3 results: the ground-truth comparison with Mono builds, the serialization check, the emulator that runs the machine code next to the recovered code, games made with Unity 2018 to 2020, Unity imports, real games and performance. |
| [JustMakeItCompile_Report.md](JustMakeItCompile_Report.md) | Just Make It Compile: how script shells are generated, what they keep, and the results. |
| [PackageScriptReferenceRestoration_Report.md](PackageScriptReferenceRestoration_Report.md) | Restore Package Script References: package classification, where script GUIDs come from, version detection, the manifest and the supported packages. |
| [ProjectRepair.md](ProjectRepair.md) | Repairing the scripts of an exported project with the compiler of the installed Unity editor until they compile, and the check that every method still does the same: how to use it, what it writes, how it works, the results in real games and the limits. |
| [SourceFixes.md](SourceFixes.md) | The fixes that make decompiled scripts of obfuscated, stripped and IL2CPP games compile: what each one changes, what it never touches, and the results in four games. |
| [ScriptRecovery_KnownLimitations.md](ScriptRecovery_KnownLimitations.md) | Known limitations of the three script recovery features, and problems found during validation outside them. |
| [ScriptRecovery_ValidationMatrix.md](ScriptRecovery_ValidationMatrix.md) | Every validation run of the script recovery features: the test corpus, the Unity import matrix and real games. |

## Updates and releases

| Report | Contents |
|---|---|
| [UpdateCheck.md](UpdateCheck.md) | The update check at startup: what is sent, version rules, how to turn it off, and failure behavior. |
| [ReleaseBuild.md](ReleaseBuild.md) | How release archives are built and versioned, how they match AssetRipper's, and how to build one locally. |

## Historical records

These describe the code before a feature was built. They are kept for reference and are not updated.

| Report | Contents |
|---|---|
| [ScriptRecovery_Baseline.md](ScriptRecovery_Baseline.md) | The build, test and environment baseline recorded on 2026-10-11, before the script recovery work. |
| [Level3_CurrentArchitecture.md](Level3_CurrentArchitecture.md) | The October 2026 research into Script Content Levels and IL2CPP method recovery, before Level 3 was implemented. |
| [ScriptRecovery_ExportArchitecture.md](ScriptRecovery_ExportArchitecture.md) | The 2026-10-11 map of the script export code and the hooks used by Just Make It Compile and Restore Package Script References. |
