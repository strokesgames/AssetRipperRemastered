# Unity 7 and CoreCLR Players

Unity 7 changes two things AssetRipper depends on. Its serialized files use three new format generations (27, 28 and 29) and a new type tree blob version (35). Its Windows players run on CoreCLR instead of Mono: they ship their assemblies, the whole .NET class library included, in a `Managed` folder next to the executable, and their core library is `System.Private.CoreLib`, not `mscorlib`.

This fork reads those files, detects CoreCLR players, loads their assemblies with the right core library and exports projects that a Unity 7 editor can open. Nothing changes for games made with Unity 6 or earlier. Everything here was checked against Unity 7000.0.0a23 (and 7000.0.0a21 and 7000.0.0a13 files that ship with it), which is an alpha, so later Unity 7 versions may change again.

## What changed in the file format

The 48-byte header of generations 23 and later is unchanged in generations 27 to 29, and so is object data: objects decode exactly with their type trees, and `[SerializeReference]` data still uses the registry frame of generation 25.

| Generation | First seen | Change | Confidence | How it is read and written |
|---|---|---|---|---|
| 26 | 7000.0.0a13 | Type tree blobs can have version 35 (see below). | Proven | Version 35 is accepted. |
| 27 (`Unity7EarlyAlpha`) | between 7000.0.0a13 and 7000.0.0a21 | Unknown: no file of this generation has been examined. | Guess | The bytes after the shared subtree table are interpreted only when they match a known layout: the `UserInformation` string alone (generation 26) or two zero counts and the `UserInformation` string (generation 28). Anything else is kept as raw bytes, written back unchanged and reported. Because the layout is not verified, the import also logs a warning once for every generation 27 file whose layout matched. A new generation 27 file is written with the generation 26 layout. |
| 28 (`DataComponentTables`) | 7000.0.0a21 | 8 bytes follow the shared subtree table, before the `UserInformation` string. They are zero in every examined file. | Proven (the bytes), likely (their meaning) | Read as two 32-bit counts. Zero counts are followed by the `UserInformation` string. Non-zero counts, or bytes the layout does not explain, are kept as raw bytes up to the end of the metadata, written back unchanged and reported; objects still load, because nothing after the shared subtree table is needed for them. The writer emits two zero counts. |
| 29 (`DataComponentTablesRevision`) | 7000.0.0a23 | No difference from generation 28 in any examined file. | Likely | Read and written like generation 28. |

The two counts are most likely the sizes of two tables for Unity 7 data components: one that records the owner GameObject of each data component, and one of the managed types of data components. No examined file contains data components, so the layout of their entries is unknown. `SerializedFile.DataComponents` (`DataComponentMetadata`) holds the counts, or the raw bytes when they could not be interpreted. In that case the import logs a warning once per file (`DataComponentDiagnostics`), for example "level0 has data component tables with 2 owner and 1 type entries, whose layout is unknown".

Generation 30 and later are still rejected, as before.

### Type tree blob version 35

Version 35 has the same byte layout as version 33: content hash, size, `tthm`, version, node and string counts, 32-byte nodes, the string buffer and the table of subtree hashes. Version 34 was never seen and is still rejected.

What changed is where meta flags are stored. Nodes inside a shared subtree no longer store the flags they inherit from their ancestors; the node that references the subtree carries them. The inherited bits are `HideInEditor` (0x1), 0x20, `StrongPPtr` (0x40), `IgnoreInMetaFiles` (0x80000), `TransferUsingFlowMappingStyle` (0x200000), `DontAnimate` (0x800000), `DontValidateUTF8` (0x4000000) and `DisallowSerializedPropertyModification` (0x10000000). `AlignBytes` and `AnyChildUsesAlignBytes` are still stored on every node, so reading object data never depended on this. When a version 35 tree is expanded (`TypeTree.GetExpandedNodes`), the referencing node's inherited bits are added to every node of the subtree, and they accumulate across nested subtrees, so expanded trees look like the flat trees of earlier versions. The stored nodes are not changed and are written back as they were. Trees of version 33 and earlier are expanded exactly as before.

Version 35 also uses meta flag bits whose meaning is new: 0x400 marks the field that YAML precedes with `serializedVersion`, 0x200 appears on map, pair and vector nodes, and 0x10000 and 0x20000 appear only on maps (together on string-keyed maps written as YAML mappings). These bits are read and written unchanged; nothing interprets them yet.

## CoreCLR players

### Layout

A Windows CoreCLR player built by Unity 7 looks like this:

- `<Game>.exe`, `UnityPlayer.dll`, `UnityClrProfiler.dll`. There is no `GameAssembly.dll` and no `MonoBleedingEdge` folder.
- `CoreCLR/native/` holds the native runtime (`coreclr.dll`, `clrjit.dll` and others).
- `Managed/` holds every assembly: the game's, the packages', the engine modules, Unity's CoreCLR scripting runtime (`Unity.Scripting`, `Unity.Private.Scripting`, `Unity.Scripting.ObjectTransfer`) and the .NET 10 class library.
- `<Game>_Data/` looks like a Mono player's data folder, without its `Managed` folder.

In the class library, `System.Private.CoreLib` defines `System.Object`. `mscorlib`, `netstandard` and `System.Runtime` only forward types (to `System.Private.CoreLib` or to each other). Unity.Burst, Unity.Collections and Unity.Mathematics are also pure facades now; they forward into engine modules.

### Detection

`WindowsGameStructure` checks the backends in this order, so no Mono or IL2CPP game is classified differently than before:

1. IL2CPP: `GameAssembly.dll` and `global-metadata.dat`, as before.
2. Mono: assemblies in `<Game>_Data/Managed`, as before. If the folder also has the CoreCLR layout, which happens when a Unity 7 build is made into a folder that holds an older Mono build, a warning says that the CoreCLR assemblies are ignored.
3. CoreCLR: a `Managed` folder next to the executable that contains assemblies, together with either `Managed/System.Private.CoreLib.dll` or the native runtime in `CoreCLR/native` (`coreclr.dll`, `libcoreclr.so` or `libcoreclr.dylib`). Only CoreCLR ships `System.Private.CoreLib.dll`, so a Mono player that happens to have another folder named `Managed` is not mistaken for a CoreCLR player.

A detected player is logged ("Found a CoreCLR player with its native runtime. Its assemblies are in ..."), its `ManagedPath` is the `Managed` folder next to the executable, and its backend is the new `ScriptingBackend.CoreClr` (the last value of the enum, so the existing values keep their numbers). The import log says "Files use the 'CoreClr' scripting backend." Assemblies given directly, without a player around them, are reported as CoreCLR when they include `System.Private.CoreLib.dll` and as Mono otherwise.

Only Windows players are detected. The Unity 7 editor examined has no Linux or macOS player support installed, so their layouts are unknown, and Unity 7 Android players use IL2CPP only.

### Loading the assemblies

`CoreClrManager` loads the assemblies of a CoreCLR player. CoreCLR players ship their original IL like Mono players, so everything after loading treats both alike: `ScriptingBackendExtensions.HasOriginalIL` is true for both, the method stubbing and IL2CPP repair processors leave CoreCLR assemblies alone, and Script Content Level 3 reports every CoreCLR method body as Exact ("CoreClr games contain their original IL, so every method body is exact."), as it does for Mono. Cpp2IL and the IL2CPP-only Level 3 analysis are never used.

The difference is the core library. `System.Private.CoreLib` is loaded first and becomes the core library of the runtime context, as it is for the CoreCLR runtime itself. Every facade stays loaded, so no reference falls back to the .NET installation of the machine running the import. If `System.Private.CoreLib.dll` is missing or unreadable, the System.Runtime reference assembly, renamed to `System.Private.CoreLib`, stands in for it; it cannot collide with the game's own `mscorlib` facade.

`IAssemblyManager.Mscorlib` (`CoreLibrary.Find`) returns `System.Private.CoreLib` when it is loaded and `mscorlib` is absent or does not define `System.Object`, and `mscorlib` otherwise, so the result is unchanged for every game without `System.Private.CoreLib`. This matters because several processors add types to or look types up in the core library. Before, they would have used the `mscorlib` facade: the attribute polyfills would have put a second `System.Object`, `String` and the primitive types into it.

## Exporting Unity 7 projects

**Unity's generated registration types are left out of the decompiled scripts.** Unity 7 compiles every script assembly with source generators that add a static serialization registry (`<Assembly>__SFR`) and a static `__UnityModuleInitialization` class to the global namespace. Both are compiled into the game, so the decompiler would write them out, and Unity would generate them again on import: 35 errors (CS0101, CS0111) in the first import of the corpus project. `UnityRegeneratedTypes` recognizes them (global namespace, static, the exact generated name, and a method with Unity's `RequiredByAssembly` attribute from `Unity.Scripting` or `UnityEngine.Scripting`) and `ScriptDecompiler` skips them. Assemblies saved as DLLs keep them, because their module initializers call them.

**A warning is shown for Unity 7 games.** When the loaded game was made with Unity 7, every page shows a warning bar and the log gets a warning: Unity 7 support is experimental, most assets, scenes and scripts export, but shaders, compute shaders and animation clips may be missing or wrong. Versions newer than the type information (after 6000.7) get a general warning. See `UnityVersionSupport`.

- **Assemblies the editor provides.** The embedded reference assembly table ends with Unity 6. When the core library is `System.Private.CoreLib`, the .NET class library (`mscorlib`, `netstandard`, `System`, `System.Private.CoreLib`, `WindowsBase`, the `Microsoft.*` assemblies that are part of it, and every `System.*` assembly signed with one of the keys the class library is signed with), Unity's CoreCLR scripting runtime, `UnityEngine` and every `UnityEngine.*Module` are treated as reference assemblies: they are neither decompiled nor copied into the project, with or without Restore Package Script References. NuGet libraries such as `Microsoft.Extensions.*` are not part of the class library and are still exported, and so are third-party libraries named `System.*` that are unsigned or signed with another key, such as System.Data.SQLite or System.Reactive. Nothing changes for games whose core library is `mscorlib`.
- **Package manifest.** For Unity 7 and later, the default manifest no longer lists `com.unity.modules.vr`, which Unity 7 does not ship and which would stop the project's packages from resolving. It also lists the modules a Unity 7 project lists by default: accessibility, adaptiveperformance, animationcore, localizationruntime, openimagedenoise, physicscore2d, smartstrings, spritemask, tetgen, timelinefoundation and vectorgraphics. Manifests for earlier versions are unchanged.
- **BuildSettings.** Unity 7 appends `vector<int> m_GraphicsAPIUGKFlags` to the release layout of BuildSettings, so the newest known layout read it 12 bytes short and the object was unreadable. When the remaining bytes are exactly such a vector, the field is skipped and the object is kept. The scenes then get their original paths (for example `Assets/Corpus/Scenes/Main.unity` instead of `Assets/Scenes/level0.unity`) and `EditorBuildSettings.asset` is exported.
- **Primary content export.** The settings that the core library's project needs (`RuntimeMetadataVersion`, no tuple syntax) now also apply to `System.Private.CoreLib`.
- `ProjectVersion.txt` needs no change: it records the version, for example `7000.0.0a23`.

## Known limitations

- **Generation 27** has not been examined. Files that match a known layout are read with it and logged once; files that match neither load, keep their raw bytes and log what was kept.
- **Data components.** The layout of non-empty data component tables is unknown. Such files load, their tables and user information are kept as raw bytes, and a warning names the file. Data components themselves are not supported.
- **Type tree blob version 34** was never seen and is rejected.
- **Asset bundles and type tree stores.** No Unity 7 UnityFS bundle, `.typetreedata` store or content directory was available, so bundle versions written by Unity 7 are not known to be supported.
- **Engine classes whose release layout changed in Unity 7.** Player builds have no type trees, so these classes are read with the newest known layout (6000.7.0a3) and fail. They become unreadable objects, as any layout mismatch does:
  - Shader: `Binding` gains `m_ExtraData`, several parameter structures change and `SerializedSubShader` gains a version field.
  - ComputeShader: new resource and binding layouts. In the examined build this only affects the shaders in the default resources, which are logged as warnings.
  - AnimationClip: version 10 stores `m_MuscleClip` as a relocatable binary blob whose format is unknown.
  - GraphicsSettings: two compute shader references are inserted in the middle and an integer is appended.
  - PlayerSettings and UnityConnectSettings: many changed fields, some with unknown names.
  - MeshRenderer has 4 extra trailing bytes, which are zero and already tolerated.
  New layouts for these classes need a type tree package that covers Unity 7.
- **Linux and macOS CoreCLR players** are not detected, and **Unity 7 IL2CPP** games (the only Android backend) are untested: they use the .NET 10 class library and probably a new metadata version that Cpp2IL may not support. The core library rule above already covers their `System.Private.CoreLib`.
- **Restore Package Script References** has no Unity 7 knowledge yet. Unity 7 ships many packages with the editor at versions such as `7.0.0` (uGUI, Timeline, Input System), Unity.Burst, Unity.Collections and Unity.Mathematics are facades now, and the package script index was built from Unity 6 packages.

## Tests

- `AssetRipper.IO.Files.Tests/Unity7SerializedFileTests`: hand-built generation 27, 28 and 29 files (empty tables with user information, non-empty tables, unexplained trailing bytes, the three generation 27 cases), each read and written back byte for byte; the writer's two zero counts; generation 30 still rejected; blob version 35 round trips in generations 26 to 29 and version 34 is rejected; inherited flags across nested subtrees for version 35, unchanged behavior for version 33, and stored nodes written back without the inherited flags. The existing tests that write and read an empty file of every generation now also cover 27 to 29.
- `AssetRipper.Export.Tests/Unity7/CoreClrDetectionTests`: CoreCLR players detected from their folder, executable or data folder, with either marker; Mono and IL2CPP players detected as before; a Mono player with another `Managed` folder, and Mono assemblies next to CoreCLR ones, stay Mono; a `Managed` folder without a CoreCLR marker is not CoreCLR; assemblies given directly; `HasOriginalIL` for every backend; the enum value of `CoreClr`.
- `AssetRipper.Export.Tests/Unity7/CoreClrManagerTests`: loading through `GameStructure`; `System.Private.CoreLib` as the core library of the runtime context and of `IAssemblyManager.Mscorlib`; `System.Object` resolving through the `System.Runtime` facade; the stand-in core library; no attribute polyfills in the `mscorlib` facade; `CoreLibrary.Find` for every combination of `mscorlib` and `System.Private.CoreLib`.
- `AssetRipper.Export.Tests/Unity7/CoreClrExportTests`: reference assemblies for CoreCLR and Mono, the export type of class library and game assemblies without package restoration (including `System.*` libraries that are unsigned or signed with a third-party key), the Level 3 report, and the Unity 7 and Unity 6 package manifests.
- `AssetRipper.Export.Tests/Unity7/Unity7AppendedFieldsTests`: a Unity 7 BuildSettings with its appended field is read with its scene list; the same bytes stay unreadable for Unity 6, and other trailing bytes stay unreadable for Unity 7.
- `AssetRipper.Export.Tests/Unity7/DataComponentDiagnosticsTests`: data component tables that could not be interpreted are reported once per file, empty tables are not reported, and generation 27 files are reported once even when their layout is known.
- `AssetRipper.Export.Tests/Unity7/Unity7BuildValidation` (`[Explicit]`, skipped unless `ASSETRIPPER_UNITY7_BUILD` names the folder of a Unity 7 CoreCLR player): every serialized file in the build parses with interpreted data component tables, the game loads without failed files, the backend is CoreCLR, `Assembly-CSharp` loads, `System.Object` resolves into `System.Private.CoreLib`, and every MonoBehaviour of `Assembly-CSharp` matches its script's layout. Run it with `--treenode-filter "/*/*/Unity7BuildValidation/*"`.

## Validation

On the corpus project built with 7000.0.0a23 for Windows (CoreCLR, 262 assemblies, 9 serialized files: 8 of generation 29 and the generation 28 default resources):

- The explicit test passes.
- With default settings, the import detects the CoreCLR player and loads its 262 assemblies. The export takes about 15 seconds and writes 222 files besides `.meta` files: 113 `.asset`, 19 textures, 7 materials, 2 prefabs, the 2 scenes under their original paths, an animator controller, a timeline, 17 decompiled scripts of `Assembly-CSharp` and 53 plugin assemblies. No class library, scripting runtime or engine module assembly is exported. The manifest has 41 modules and no VR module.
- With the Decompiled script export mode, 53 assemblies are decompiled into 2,704 scripts, none of them from the class library.
- The objects left unreadable are the 4 Shaders, the AnimationClip, PlayerSettings, GraphicsSettings and UnityConnectSettings of the player, and 7 ComputeShaders of the default resources (warnings), all listed under Known limitations.
- Beyond the build, 35 serialized files written by Unity 7 (the project's Library, the editor's resources and built-in package samples) parse: 792 type trees, 790 of them version 35 blobs with shared subtrees, all with sequential node indices after expansion. Written back, every file's metadata has its original size and ends with the same data component tables and user information; 12 files are identical byte for byte, and the others differ only where the writer lays out object data anew, as it does for the generation 23 and 26 files in the same set.

### Import into Unity 7

The exported corpus project was imported into a new Unity 7000.0.0a23 project in batchmode and compared with the dump of the original project:

| Check | Result |
|---|---|
| Compile errors | 0 |
| Missing scripts | 0 |
| Objects, scenes, prefabs matched | 86 of 86, 2 of 2, 2 of 2 |
| Components | 244 of 244 (100%) |
| Properties | 8,494 of 8,506 (99.86%); built-in components and package scripts 100% |
| Game script fields | 98.94%: the only losses are `[SerializeReference]` values in `Corpus.Effects` and `Corpus.Core.Inventory`, whose managed types are not restored yet |
| Asset properties | 99.15% |

