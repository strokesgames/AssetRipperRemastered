# Restore Package Script References

"Restore Package Script References" is an export setting (a checkbox, off by default) that points components to the real Unity package scripts instead of exporting the package code as part of the game. It also adds the packages to `Packages/manifest.json`. It is independent of Just Make It Compile and of the Script Content Level.

Settings page text:

> **Restore Package Script References.** Detect scripts provided by Unity packages and supported external packages, restore the appropriate package dependency where possible, and reconnect MonoBehaviour references to the real package scripts instead of leaving missing script GUIDs.

## The problem it solves

A Unity build contains the package code compiled into assemblies such as `Unity.TextMeshPro.dll`, but not the package. Without this setting, AssetRipper does one of two things:
- **Hybrid and DLL modes:** it exports the compiled DLL into `Assets/Plugins`.
- **Decompiled mode:** it decompiles the package into `Assets/Scripts`.

Every TextMeshPro, uGUI, Cinemachine, Input System and Timeline component then points to that copy. The project gets a second, frozen copy of the package, often with stub method bodies for IL2CPP games, and it fights with the real package as soon as that package is added.

With the setting on, the components point to the package's own script GUIDs (fileID 11500000 plus the GUID from the package's `.cs.meta`), the package is listed in the manifest, and the game's copy of the package assemblies is not exported. When Unity opens the project, the Package Manager installs the real package, and every component binds to it.

## Classification

`ScriptAssemblyClassifier` assigns every assembly that is loaded or named by a MonoScript to one class:

| Class | Rule |
|---|---|
| Unity built-in | The engine's reference assemblies for the Unity version, engine modules missing from that table (`UnityEngine.*Module`), and IL2CPP's `__Generated` |
| Game source | `Assembly-CSharp*`, any assembly Unity compiled without a version or target framework attribute, and package samples (`*.Samples.*`), which live in Assets |
| Unity package | The package catalog, package name prefixes, any assembly that the package index says a package defines (for example uGUI's `Unity.InternalAPIEngineBridge.004`), and other `Unity.*` names |
| Framework | `System*`, `Mono.*`, `Microsoft.*`, `mscorlib`, `netstandard` |
| Known third-party | DOTween, Photon, Mirror, FMOD, Wwise, Odin, UniTask and other common libraries |
| Unknown external | Other precompiled libraries (versioned, or with a target framework attribute) |

Classification happens when the script recovery context is created, before Just Make It Compile. That way a package is never turned into a fake game class.

## Package script index: where GUIDs come from

GUIDs are never invented, and the catalog table is never used as a source of GUIDs. `PackageScriptIndex` combines:

1. **Local package files** (authoritative): the Unity Package Manager cache, the built-in packages of every installed editor, and the package archives (`.tgz`) that editors ship. Each is read by `PackageFolderScanner`:
   - `package.json` gives the name, version, minimum Unity version and dependencies;
   - runtime `.asmdef` files give the assemblies (editor-only and test assemblies are excluded);
   - each `.cs` file gives the class name (the file name);
   - its `.cs.meta` file gives the GUID;
   - the namespace of the class named like the file is read from the source;
   - precompiled DLL names are also recorded, except DLLs whose names do not identify the package. Only the plugin importer settings in the DLL's `.meta` decide this; the platforms and define constraints of an assembly definition apply to the scripts it compiles, not to the plugins in its folder. Left out are:
     - DLLs that no player can contain: those that only the editor or no platform loads (Roslyn analyzers), and those that only test runs define (`UNITY_INCLUDE_TESTS`). For example, `com.unity.nuget.mono-cecil`'s `Mono.Cecil` is editor-only, so a game's `Mono.Cecil` came from elsewhere and stays exported;
     - third-party libraries that projects can leave out by defining a symbol of their own, such as the `websocket-sharp` of `com.unity.services.wire` (`!WIRE_EXCLUDE_WEBSOCKETSHARP`). Projects do that when they bring their own build of the library, as games with Photon do, so a game's `websocket-sharp` is no evidence of the package. A negated Unity symbol, such as `!UNITY_2021_1_OR_NEWER`, only limits the editor versions and does not count.

     `com.unity.collections` keeps `System.IO.Hashing` and `System.Runtime.CompilerServices.Unsafe` next to its test assembly, enabled for every platform, and players contain them byte for byte, so they stay attributed to it: when collections is restored, the package supplies them.
   
   Folders ending in `~` and hidden folders are skipped.
2. **An embedded index** (`PackageScriptIndex.json.zst`, 0.26 MB of Zstandard-compressed JSON, 8.1 MB uncompressed; Zstandard replaced gzip in the release build work, see [ReleaseBuild.md](ReleaseBuild.md)), generated from real package files by the explicit test `PackageIndexGenerator`. It is used when the local files do not have a version. It also stores the package manifests of the editors it was generated from: the recommended and minimum version of each package per editor release.
   - It covers the catalog's packages and, transitively, every package they depend on, because the planner can only restore a package safely when it knows what the package's dependencies define (see "Manifest and dependencies").
   - The generator reads the same places as an export, plus the folders in `ASSETRIPPER_UNITY_PACKAGE_PATHS`, such as the `Library/PackageCache` folders of Unity projects. It first reads the index it replaces and keeps every version the machine cannot read again, such as the built-in packages of editors that are no longer installed, so regenerating never loses coverage. Versions it reads again come from the package files.

Scanned folders are cached on disk (`%LOCALAPPDATA%\AssetRipper\Cache\PackageScriptIndexCache.json`). An entry is invalidated when its `package.json` or archive changes, and the whole cache when the scanner records something differently (the cache has its own format version). Local versions that the embedded index also has are only read when they are chosen, so a first export does not scan every cached version. A broken folder, archive or cache file is skipped with a warning, and package restoration as a whole falls back to "export as before" if it fails.

## Script identity

A MonoScript is matched the way Unity matches it: by assembly, namespace and class name. Unity leaves the namespace empty in builds for files whose class is a struct, interface or enum, so a namespace-less MonoScript is matched by assembly and class when that is unambiguous. A renamed assembly is matched by namespace and class only, and is reported.

## Version detection

A package is restored only if **one version contains every MonoScript that the game's components use, and defines every assembly of the package that the game contains**. If no version does, the package is exported as before and the unresolved scripts or assemblies are listed.

Among the qualifying versions, versions the game cannot have used are excluded first:
- versions that need a newer Unity version. Many built-in packages of Unity 6000.5 and newer leave the minimum out of `package.json`, so such a copy counts as needing the major and minor version of the editors that bundle it;
- versions older than the game's editor release accepts (its manifest `minimumVersion`);
- versions older than another restored package requires.

The version is then chosen by this evidence, strongest first:

| Evidence | Reported as |
|---|---|
| The package assembly declares its version, for example the Input System's `kAssemblyVersion` constant | Exact |
| The package ships with the editor, and the embedded or local data has the copy bundled with the game's exact editor version | Exact |
| Script fingerprint: builds contain a MonoScript for every script file of an included assembly, and exactly one known version's script files match the game's MonoScripts | Matched |
| The copy bundled with the closest editor of the same major and minor version | Inferred |
| The version the game's editor release recommends (local or embedded editor manifest), else a default table, else the closest older version, else the closest newer one | Inferred |

## Manifest and dependencies

- Restored packages are added to `Packages/manifest.json` with the chosen version. The manifest is written by AssetRipper's existing post-exporter, so the JSON is always valid.
- The dependencies of restored packages are installed by the Package Manager, so the game must not export those assemblies too, or Unity would have two assemblies with the same name:
  - a dependency whose scripts the game does not use is restored along with the package that needs it, and left out of the manifest;
  - a dependency that could not be restored keeps the dependent package from being restored;
  - a dependency that the index does not describe also keeps it from being restored when the game exports an assembly that probably belongs to it, for example `Unity.Rendering.LightTransport.Runtime` for `com.unity.rendering.light-transport`, which URP's core package depends on in Unity 2023.3 to 6000.2. The match is made when the assembly name contains every word of the package name; engine modules are exempt. The embedded index describes every dependency of the catalog's packages that was available when it was generated (light-transport included), so this rule only applies to packages it lacks;
  - when a package is not restored after all, the dependencies restored for it go back to their own decisions. Otherwise nothing would install them and their assemblies would not be exported either.
- Builds keep the MonoScripts of assemblies that Unity leaves out of the player, such as the Test Framework's `UnityEngine.TestRunner`. The game does not contain such an assembly, so nothing is exported for it:
  - it never keeps a dependent package from being restored. For example, Cinemachine 2.x depends on the Test Framework;
  - a package that the game has only these names of is restored only as a dependency, never on its own.
- A package with no used scripts is restored only:
  - in Decompiled mode, where decompiled package code often does not compile;
  - or as a dependency of a restored package.
  
  Otherwise the game's own compiled assembly, which matches its API exactly, is exported as before.

## TextMeshPro

- TextMeshPro scripts are mapped to `com.unity.textmeshpro` before Unity 2023.2, and to `com.unity.ugui` from 2023.2 on, where TextMeshPro became part of uGUI 2.0.
- The GUIDs are identical across these versions. For example, `TextMeshProUGUI` is `f4688fdb7df04437aeb418b961361dc5` in textmeshpro 3.0.6 and in ugui 2.0.0.
- TMP *assets* (font assets, sprite assets, style sheets, settings) are separate from TMP *scripts*: the assets remain exported game assets, and only their script references change. For example, a font asset's `m_Script` points to the package's `TMP_FontAsset` script, so the asset opens with the real package's inspector.

## VR settings

A built VR game contains an `XRGeneralSettings`, which refers to an `XRManagerSettings`, which refers to the loaders (Oculus, OpenXR and others). As single files, which is how the game's assets are exported otherwise, they do not survive in a project that gets `com.unity.xr.management`:
- When the project is opened, the package takes an `XRGeneralSettings` that is the main object of a file for an older format of the settings. It replaces the file with a new one and loses the reference to the manager, because that is the main object of another file. Nothing refers to the loaders any more.
- A build takes its settings only from the new file, so it has no loader and starts without VR. Unity logs exceptions of the VR packages, but reports that the build succeeded.
- The OpenXR plugin creates a new settings file with the default values. The controller profiles that the game uses are off in it.
- A build leaves out the settings of the Oculus plugin, because the editor build settings do not name them.

So when that package is restored, the settings are exported in its current format:
- `Assets/XR/XRGeneralSettingsPerBuildTarget.asset` has the settings and the manager as objects of one file, for the platform of the game. The main object is an `XRGeneralSettingsPerBuildTarget`. This class is in the editor assembly of the package, so a game never has it. The GUID of its script was read from the package. It is the same in all 13 versions that were read, from 4.0.1 to 4.6.1, and in `com.unity.xr.foundation` 7.0.0, which has the scripts since Unity 7. That one saves the platforms in another way, but it still reads the format that is written here and converts it. Version 4.7.0 (Unity 6000.6) was not read. It lies between the two and is treated like them.
- `Assets/XR/Settings/OpenXR Package Settings.asset` has the settings of OpenXR with all their features in the same way, when `com.unity.xr.openxr` is restored too (14 versions read, from 1.3.1 to 1.19.0).
- `ProjectSettings/EditorBuildSettings.asset` names both files and the settings of the Oculus plugin.
- Everything that refers to the settings or the manager points to the new file: scripts, scenes and the preloaded assets in the project settings. There is no second copy.
- When a game has the settings of another platform too, because a script refers to them, they are objects of the same file. As a file of their own they would be replaced as well.

Each package is handled on its own. Some games create their loaders in code and have no `XRGeneralSettings`, but settings of the Oculus plugin. Those are named in the editor build settings too.

Limits:
- Only the platform of the game gets settings. For another platform, choose the loader in Project Settings > XR Plug-in Management.
- With another version of the package, on a platform that AssetRipper does not know a build target group for (such as PlayStation 5 and visionOS), or when a game has several settings and its player settings do not say which one it uses, they are exported as in the game, and the log has a warning.
- An Android project still needs a few player settings before it can be built, because a game does not contain them: the scripting backend IL2CPP, the architecture ARM64, the minimum API level and the graphics APIs. With the loader in place OpenXR checks them, stops the build and lists them in Project Settings > XR Plug-in Management > Project Validation.
- Without Restore Package Script References nothing changes. The project then has the game's own runtime assemblies. Their editor part does not exist, so nothing replaces the settings, and the preloaded assets of the project settings still name them. But the native libraries of the VR plugins come with the packages and are not exported, so a build of such a project cannot start VR. When the packages are added to it by hand, the game's copies of their assemblies have to be deleted. The settings lose their scripts with them, and the loader has to be chosen again. Use Restore Package Script References for VR games.
- A `.unitypackage` has no project settings, so the settings of the Oculus plugin are not named after importing one. Its VR settings files have the paths that the packages use, so a project that already uses VR has files with the same names. Leave them out in the import window of such a project. This was not tried.

## Report

The "Packages" section of `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` lists every package with:
- its assemblies;
- the chosen version and its evidence (Exact, Matched, Inferred);
- whether it was restored and whether it is in the manifest;
- scripts mapped out of scripts used;
- the source of the GUIDs (a local folder or the embedded index);
- the reason.

The JSON report also lists every candidate version with its script fingerprint differences. The missing-script scan reads every Unity YAML file the export wrote. That covers scenes, prefabs and assets, and also animator controllers (state machine behaviours) and timelines. It classifies every MonoBehaviour script reference as:
- game script;
- game assembly;
- package script (TextMeshPro counted separately);
- built-in;
- missing.

## Supported packages

The embedded index has 83 packages in 683 versions, with 70,844 scripts and the package manifests of 15 editor releases (2018.4 to 7000.0 alpha). The number of versions is in brackets:

com.autodesk.fbx (7), 2d.animation (14), 2d.common (11), 2d.path (2), 2d.pixel-perfect (5), 2d.sprite (2), 2d.spriteshape (12), 2d.tilemap (2), 2d.tilemap.extras (12), addressables (11), ads (5), ads.ios-support (3), ai.navigation (10), analytics (4), animation.rigging (8), bindings.openimageio (1), burst (17), cinemachine (11), collections (8), editorcoroutines (3), entities (7), entities.graphics (7), ext.nunit (5), formats.fbx (9), graph-authoring (1), inputsystem (20), localization (8), mathematics (9), mobile.notifications (7), netcode (4), netcode.gameobjects (16), nuget.mono-cecil (4), nuget.newtonsoft-json (6), physics (7), polybrush (6), postprocessing (7), probuilder (12), profiling.core (3), purchasing (11), recorder (10), remote-config (10), remote-config-runtime (4), render-pipelines.core (14), render-pipelines.high-definition (13), render-pipelines.high-definition-config (12), render-pipelines.universal (14), render-pipelines.universal-config (5), rendering.light-transport (1), scriptablebuildpipeline (11), searcher (7), serialization (4), services.analytics (11), services.authentication (10), services.cloudsave (5), services.core (19), services.deployment (3), services.deployment.api (3), services.lobby (4), services.qos (5), services.relay (2), services.wire (12), settings-manager (5), shadergraph (15), splines (6), subsystemregistration (3), test-framework (7), test-framework.performance (4), textmeshpro (7), timeline (15), transport (15), ugui (10), visualeffectgraph (12), visualscripting (8), xr.arfoundation (12), xr.arsubsystems (4), xr.core-utils (10), xr.foundation (1), xr.hands (7), xr.interaction.toolkit (18), xr.legacyinputhelpers (6), xr.management (16), xr.oculus (13), xr.openxr (13). Every name except the first starts with `com.unity.`.

Every dependency of every indexed version is indexed too. The catalog's `com.unity.jobs` (the old Jobs preview package, `Unity.Jobs`) is the only catalog package with no version in the index: no copy was available.

Any other package version in the local Package Manager cache, or bundled with an installed editor, is found by scanning. Known third-party libraries are classified, but there is no source to restore them from.

## Results

Details are in `ScriptRecovery_ValidationMatrix.md`. In short:
- **Run 1, all four Unity versions:** with the setting on, every package component used the package's own script (71 of 71), with 0 missing scripts and 0 compile errors in Hybrid mode. Built-in fields, which the real package code maintains, rose from 0.9947–0.9989 to 1.0. IL2CPP exports kept all 245 components instead of 242.
- **Run 2, after the review:** a new dependency rule mistook `UnityEngine.TestRunner` for an exported assembly, which brought Cinemachine down to 68 of 71. That is fixed; the build only names that assembly in MonoScripts. The final code restores Cinemachine with its 3 scripts on Unity 2022.3, and the Test Framework is installed as its dependency.
- Package resolution takes about 160 ms on the corpus, when scanned package folders come from the disk cache.
- **Dependency coverage:** exports with default settings plus this setting, before and after the index covered the dependencies of catalog packages (Release builds; no Unity import was run):
  - Content Warning (Unity 6000.0.67f1, URP): URP and its core package were not restored before, because the index lacked `com.unity.rendering.light-transport`. Now 13 of 20 packages are restored (7 of 18 before) and 91 scripts are mapped (39 before). `com.unity.render-pipelines.core` and `com.unity.render-pipelines.universal` 17.0.4 are added to the manifest, and Collections, Shader Graph, URP Config and Light Transport are installed as their dependencies, so 15 package DLLs are no longer exported (82 plugins before, 67 now). Two of them are the game's `System.IO.Hashing` and `System.Runtime.CompilerServices.Unsafe`, which are byte-identical to the copies Collections brings. Package script references rose from 4,632 to 5,113 of 18,110, game assembly references fell from 3,432 to 2,951, and missing scripts stayed at 13. The game's `Mono.Cecil` and Photon's `websocket-sharp` are still exported.
  - Content Warning in Decompiled mode, which also restores packages whose scripts no component uses: 19 of 20 packages are restored, all in the manifest, with the same 91 scripts and 5,113 package script references. `com.unity.services.wire` is not among them, and the game's own `websocket-sharp` is exported.
  - Lethal Company (Unity 2022.3.62f2, HDRP): the same 21 packages are restored with the same 146 scripts, and the manifest, the exported plugins and the reference counts are unchanged. Mathematics, which is only installed as a dependency and so is not in the manifest, is reported with 1.2.6, the version Unity 2022.3.62f3 recommends, instead of 1.4.0, which only Unity 6000.5 and newer bundle. `com.unity.profiling.core` and `com.unity.services.qos` are now recognized, and not restored, because no component uses their scripts.
  - The 6000.0.79f1 corpus build: unchanged (5 packages restored, 33 scripts, the same manifest and plugins).
  - The first export after the disk cache's format version changed scans the local package folders again; in these runs that took 28 seconds for Content Warning and 60 seconds for Lethal Company, whose packages are in the Package Manager cache in many versions. Later exports read the cache again (about 1.3 seconds for Content Warning).
