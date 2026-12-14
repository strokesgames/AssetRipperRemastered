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
   - precompiled DLL names are also recorded.
   
   Folders ending in `~` and hidden folders are skipped.
2. **An embedded index** (`PackageScriptIndex.json.zst`, 0.2 MB of Zstandard-compressed JSON; it was a 0.8 MB gzip file before the release build work, see [ReleaseBuild.md](ReleaseBuild.md)), generated from real package files by the explicit test `PackageIndexGenerator`. It is used when the local files do not have a version. It also stores the package manifests of the editors it was generated from: the recommended and minimum version of each package per editor release.

Scanned folders are cached on disk (`%LOCALAPPDATA%\AssetRipper\Cache\PackageScriptIndexCache.json`). An entry is invalidated when its `package.json` or archive changes. Local versions that the embedded index also has are only read when they are chosen, so a first export does not scan every cached version. A broken folder, archive or cache file is skipped with a warning, and package restoration as a whole falls back to "export as before" if it fails.

## Script identity

A MonoScript is matched the way Unity matches it: by assembly, namespace and class name. Unity leaves the namespace empty in builds for files whose class is a struct, interface or enum, so a namespace-less MonoScript is matched by assembly and class when that is unambiguous. A renamed assembly is matched by namespace and class only, and is reported.

## Version detection

A package is restored only if **one version contains every MonoScript that the game's components use, and defines every assembly of the package that the game contains**. If no version does, the package is exported as before and the unresolved scripts or assemblies are listed.

Among the qualifying versions, versions the game cannot have used are excluded first:
- versions that need a newer Unity version;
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
  - a dependency that the index does not describe also keeps it from being restored when the game exports an assembly that probably belongs to it. For example, URP's core package depends on `com.unity.rendering.light-transport`, and the game exports `Unity.Rendering.LightTransport.Runtime`. The match is made when the assembly name contains every word of the package name; engine modules are exempt;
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

The embedded index has 58 packages in 384 versions. The number of versions is in brackets:

com.unity.2d.animation (8), 2d.pixel-perfect (4), 2d.spriteshape (8), 2d.tilemap.extras (8), addressables (7), ads (4), ads.ios-support (2), ai.navigation (9), analytics (4), animation.rigging (7), burst (13), cinemachine (8), collections (6), entities (5), entities.graphics (5), formats.fbx (7), inputsystem (13), localization (6), mathematics (6), mobile.notifications (4), netcode.gameobjects (6), nuget.newtonsoft-json (3), physics (5), polybrush (4), postprocessing (6), probuilder (8), purchasing (8), recorder (6), remote-config (4), render-pipelines.core (10), render-pipelines.high-definition (8), render-pipelines.high-definition-config (8), render-pipelines.universal (10), render-pipelines.universal-config (4), scriptablebuildpipeline (7), services.analytics (5), services.authentication (4), services.cloudsave (3), services.core (4), services.lobby (1), services.relay (1), shadergraph (10), splines (4), test-framework (5), textmeshpro (7), timeline (12), transport (6), ugui (6), visualeffectgraph (8), visualscripting (6), xr.arfoundation (7), xr.core-utils (8), xr.hands (6), xr.interaction.toolkit (14), xr.legacyinputhelpers (5), xr.management (11), xr.oculus (11), xr.openxr (9). Every name except the first starts with `com.unity.`.

Any other package version in the local Package Manager cache, or bundled with an installed editor, is found by scanning. Known third-party libraries are classified, but there is no source to restore them from.

## Results

Details are in `ScriptRecovery_ValidationMatrix.md`. In short:
- **Run 1, all four Unity versions:** with the setting on, every package component used the package's own script (71 of 71), with 0 missing scripts and 0 compile errors in Hybrid mode. Built-in fields, which the real package code maintains, rose from 0.9947–0.9989 to 1.0. IL2CPP exports kept all 245 components instead of 242.
- **Run 2, after the review:** a new dependency rule mistook `UnityEngine.TestRunner` for an exported assembly, which brought Cinemachine down to 68 of 71. That is fixed; the build only names that assembly in MonoScripts. The final code restores Cinemachine with its 3 scripts on Unity 2022.3, and the Test Framework is installed as its dependency.
- Package resolution takes about 160 ms on the corpus, when scanned package folders come from the disk cache.
