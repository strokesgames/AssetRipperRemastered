# Script export architecture and hook map: "Just Make It Compile" (JMIC) and "Restore Package Script References" (RPSR)

> Historical record from 2026-10-11: the research done before Just Make It Compile and Restore Package Script References were implemented, on AssetRipper 2.0.0. Line numbers, file names and the hook map describe the code at that time. The features as built are described in `JustMakeItCompile_Report.md` and `PackageScriptReferenceRestoration_Report.md`.

Read-only research, 2026-10-11, on the working tree (HEAD `beeb50ee1` plus the uncommitted static-mesh changes). Nothing was built or run. The line numbers refer to the current files.
Path legend: `EUP/` = `Source/AssetRipper.Export.UnityProjects/`, `EXP/` = `Source/AssetRipper.Export/`, `PROC/` = `Source/AssetRipper.Processing/`, `IMP/` = `Source/AssetRipper.Import/`, `SL/` = `Source/AssetRipper.SerializationLogic/`, `SGX/` = `Source/AssetRipper.SourceGenerated.Extensions/`, `WEB/` = `Source/AssetRipper.GUI.Web/`, `TST/` = `Source/AssetRipper.Export.Tests/`.
Script Content Levels and the IL2CPP/Cpp2IL import side are documented separately and are not repeated here.

## 0. Hook map at a glance

| Need | Primary hook | Also touch |
|---|---|---|
| Classify package assemblies (skip export) | `EUP/Scripts/ScriptExporter.cs` `GetExportType(string)` :76-100 | add an enum value in `EUP/Scripts/AssemblyExportType.cs` :3-17; `EUP/Scripts/EmptyScriptExportCollection.cs` loop :33-54 (it never calls GetExportType) |
| Redirect `m_Script` to the package GUID with fileID 11500000 | `ScriptExporter.CreateExportPointer(IMonoScript)` :66-74 (the single funnel for every MonoScript pointer) | none; `ShouldExport` (`EUP/Scripts/ScriptExportCollection.cs` :41-51) and the per-assembly loop (:63-85) already drop non-Decompile/Save assemblies |
| `Packages/manifest.json` | `EUP/Project/PackageManifestPostExporter.cs` `DoPostExport` :8-15 / `CreateManifest` :17-20 | `EUP/Project/PackageManifest.cs` :6, :24-62; registration at `EUP/ExportHandler.cs` :140 |
| Stub game method bodies before decompilation | new processor in `EUP/ExportHandler.cs` `GetProcessors()` between :64 and :69 | model it on `PROC/Assemblies/MethodStubbingProcessor.cs` :15-34; force `NullRefReturnProcessor` (:69) to run |
| Two bool settings | `EXP/Configuration/ExportSettings.cs` and/or `PROC/Configuration/ProcessingSettings.cs` | `WEB/Pages/Settings/SettingsPage.g.cs` (generated), `SettingsPage.cs` layout, `Localizations/en_US.json` |
| UnityEvent and AnimationEvent callback names | inside the new processor: `IMonoBehaviour.LoadStructure()` plus walk; `IAnimationClip.Events_C74[i].FunctionName` | `IMP/Structure/Assembly/MonoBehaviourExtensions.cs` :8-15; `Source/AssetRipper.Assets/Traversal/AssetWalker.cs` |

## 1. Script export end to end

### 1.1 Call chain
- **Load and process** happen together when the files are loaded: `WEB/GameFileLoader.cs` :52-57 → `ExportHandler.LoadAndProcess` (`EUP/ExportHandler.cs` :146-154) → `Process` (:48-56) runs every processor. The settings page is locked once files are loaded (`WEB/Pages/Settings/SettingsPage.cs` :20-26), so processors may read any setting.
- **Export** (`ExportHandler.Export` :99-130):
  1. `Settings.SetProjectSettings(gameData.ProjectVersion)` (:107).
  2. `new ProjectExporter(Settings, gameData.AssemblyManager)` (:109).
  3. The virtual `BeforeExport` hook (:110, empty at :132-135).
  4. `DoFinalOverrides` (:111).
  5. `projectExporter.Export` (:112).
  6. The post-exporters (:116-119), which `GetPostExporters` lists at :137-144 in this order: ProjectVersion, PackageManifest, StreamingAssets, Dll, PathIdMap.
- **`ProjectExporter.Export`** (`EUP/ProjectExporter.cs` :75-103):
  - `CreateCollections` (:105-124) visits every asset. The first exporter in the type's stack whose `TryCreateCollection` returns true wins (:63-73).
  - `ProjectAssetContainer` is then built over all collections (:82).
  - Only collections with `Exportable` set get `Export()` called (:90-99).
- **Stack order:** in `EXP/ObjectHandlerStack.cs` :44-55 the handler registered last is tried first. For an `IMonoScript` the order tried is:
  1. DeletedAssetsExporter (`EUP/ProjectExporter.Overrides.cs` :195)
  2. EngineAssetsExporter (:189-192)
  3. AnimatorControllerExporter (:177, only claims AnimatorController main assets)
  4. **ScriptExporter** (:174)
  5. DefaultYamlExporter (:63)
- **EngineAssetsExporter** claims any asset in `unity default resources`/`unity_builtin_extra`, or any MonoScript found in the predefined cache. It returns a `SingleRedirectExportCollection` with the E or F engine GUID (`0000000000000000e000000000000000` or `0000000000000000f000000000000000`) and type 0 (`EUP/EngineAssets/EngineAssetsExporter.cs` :73-131, `PredefinedAssetCache.cs` :72-80, :343-354). Examples are the GUISkin and Brush scripts (`SGX/MonoBehaviourExtensions.cs` :19-41). These MonoScripts never reach ScriptExporter.

### 1.2 ScriptExporter and its collections
- **ctor** (`EUP/Scripts/ScriptExporter.cs` :12-23): builds the `ScriptDecompiler` with these settings:
  - LanguageVersion = `ScriptLanguageVersion.ToCSharpLanguageVersion(configuration.Version)`
  - `ScriptTypesFullyQualified`
  - `ScriptContentLevel` is assigned, but ScriptDecompiler never reads it (`ScriptDecompiler.cs` :17).

  It also stores `ExportMode` (:21) and `ReferenceAssemblyDictionary` (:22). The ctor receives the `FullConfiguration`, so it can read any new flag directly.
- **`TryCreateCollection`** (:32-59):
  - The **first** MonoScript it sees becomes the one real collection: a `ScriptExportCollection` when `AssemblyManager.IsSet`, otherwise an `EmptyScriptExportCollection` (:42-50).
  - Every later MonoScript gets `new SingleRedirectExportCollection(asset, CreateExportPointer(script))` (:36-39). That collection is non-exportable (`EUP/SingleRedirectExportCollection.cs` :56), and its pointer is computed eagerly during CreateCollections.
  - Consequence: scripts are exported only if at least one MonoScript reaches ScriptExporter.
- **`ScriptExportCollection` ctor** (`EUP/Scripts/ScriptExportCollection.cs` :16-39):
  - Walks every `IMonoScript` in the bundle and de-duplicates by `MonoScriptInfo(Class, Namespace, AssemblyFixed)` (`MonoScriptInfo.cs` :6-17).
  - Queues `m_export` through `ShouldExport` (:41-51): `GetExportType(script) == Decompile` and the type is present in the assemblies.
- **`ScriptExportCollection.Export`** (:53-132) runs three passes:
  1. **Per assembly** in `AssemblyManager.GetAssemblies()` (:63-85):
     - **Decompile**: writes `Assets/<Scripts|Plugins>/<Asm>/` through `Decompiler.DecompileWholeProject` (:68-76) and records `AssemblyDefinitionDetails`.
     - **Save**: writes `Assets/Plugins/<Asm>.dll` plus a `.meta` (:77-84). `OnAssemblyExported` :134-151 uses a PluginImporter with Any enabled and Editor disabled, and GUID = MD5(name).
     - **Skip**: writes nothing.
  2. **Per `m_export` script** (:87-114):
     - The expected path is `Assets/<Scripts|Plugins>/<Asm>/<namespace as folders>/<NonGenericClassName>.cs` (`ScriptExportCollectionBase.cs` :63-86). "Plugins" is used only for `Assembly-CSharp-firstpass`, `Assembly - CSharp - firstpass`, `Assembly-UnityScript-firstpass` and `Assembly - UnityScript - firstpass`.
     - If ILSpy did not produce that file, a dummy `EmptyScript` `class X : MonoBehaviour` is written instead (:92-103). This is a fake shell, and it can duplicate a class if ILSpy chose a different name.
     - The `.cs.meta` gets GUID = `ScriptHashing.CalculateScriptGuid` and a MonoImporter carrying `executionOrder` (:105-113; `ScriptExportCollectionBase.cs` :93-99). Only `.cs` files that back a MonoScript get a `.meta`; Unity assigns random GUIDs to the other decompiled files.
  3. **`.asmdef`**: when the export version is 2017.3 or later and the assembly is not predefined (:118-129), `EUP/Scripts/AssemblyDefinitions/AssemblyDefinitionExporter.cs` :8-29 writes `<Asm>.asmdef` with no `.meta`. Its fields are `name`, `references` and `allowUnsafeCode: true` (`AssemblyDefinitionAsset.cs` :7-19). `references` = every assembly reference of the module that is not in ReferenceAssemblyDictionary (:16-24).
- **`EmptyScriptExportCollection`** (`EUP/Scripts/EmptyScriptExportCollection.cs` :25-72):
  - Used when no assemblies are loaded: Level 0 or an unknown backend (`IMP/Structure/GameStructure.cs` :90-111).
  - Writes the `EmptyScript` dummy (`EUP/Scripts/EmptyScript.cs` :18-167) for every unique MonoScript except injected ones (:33-54), with **no `GetExportType` check**. As a result it also emits fake engine and package classes. Engine-assembly scripts still get Skip pointers, so their dummies are unreferenced.
  - Also writes the `.asmdef` files (:58-69).
- **Other script outputs:**
  - `EUP/Scripts/DllPostExporter.cs` :11-27 always writes all processed assemblies to `AuxiliaryFiles/GameAssemblies`.
  - The Primary Content export (`Source/AssetRipper.Export.PrimaryContent/Scripts/ScriptExportCollection.cs` :31-123) dumps every DLL and decompiles every assembly into `Scripts/<Asm>/<Asm>.csproj` plus `Scripts.slnx`.
- **Editor folders:** decompiled code is never routed into Editor folders. The only Editor scripts are AssetRipper's own patches in `Assets/Editor/AssetRipperPatches/` (`EUP/Project/UnityPatches.cs` :7-28).

### 1.3 Script export modes
| `ExportSettings.ScriptExportMode` (`EXP/Configuration/ScriptExportMode.cs`; default Hybrid, `ExportSettings.cs` :25; JSON 0-3) | `GetExportType(string)` result |
|---|---|
| any mode, assembly in ReferenceAssemblyDictionary | **Skip** (:78-81). This check comes first. |
| assembly manager not set | Decompile (:82-85), handled by EmptyScriptExportCollection |
| `Decompiled` (0) | Decompile (:86-89) |
| `Hybrid` (1) | `IsPredefinedAssembly` → Decompile, else Save (:90-95) |
| `DllExportWithRenaming` (2), `DllExportWithoutRenaming` (3) | Save (:96-99). Renaming is not implemented; the dropdown shows NotImplementedYet (`WEB/Pages/Settings/DropDown/ScriptExportModeDropDownSetting.cs` :24). |

### 1.4 Decompiler
- **Settings** (`EUP/Scripts/ScriptDecompiler.cs` :28-48):
  - `SetLanguageVersion`
  - `AlwaysShowEnumMemberValues`
  - `ShowXmlDocumentation`
  - `UseNestedDirectoriesForNamespaces = true`
  - With FullyQualified: `AlwaysUseGlobal` and `UsingDeclarations = false`
- **Driver:** `DecompileProject(peFile, folder, TextWriter.Null)` (:54). Exceptions are only logged (:56-59).
- **Decompiler class:** `CustomWholeProjectDecompiler` (:62-74) derives from `EXP/Scripts/ILSpyWholeProjectDecompiler.cs` :7-35. It uses `NullProjectFileWriter` and `NullAssemblyReferenceClassifier`, so **no .csproj is written**.
- **Per-file hook:** `CreateFile` already drops `UnitySourceGeneratedAssemblyMonoScriptTypes_v1.cs` (:64-71).
- **Output layout** (ILSpy behaviour, checked on a real Primary Content decompile of the 2021.3.58f1 `UnityEngine.CoreModule` from the static-mesh validation exports):
  - One file per top-level type, with the generic arity stripped so that arity overloads share a file (for example `UnityEngine/Events/InvokableCall.cs`).
  - Nested namespace folders.
  - `Properties/AssemblyInfo.cs` holding the assembly attributes (InternalsVisibleTo and so on). The same code path is used for `Assets/Scripts`.
- **Input:** `EXP/Scripts/ILSpyAssemblyResolver.cs` :57-90 builds a PEFile from `manager.GetStreamForAssembly` (the stream cache, `IMP/Structure/Assembly/Managers/BaseManager.cs` :79-97). It caches PEFiles by name for the lifetime of the ScriptExporter (:24). The decompiler therefore sees the IL as it stands after processing.

### 1.5 Which assemblies count as engine or built-in (exact predicates)
- **`ReferenceAssemblies.GetReferenceAssemblies(manager, version)`** (`EUP/Scripts/ReferenceAssemblies.cs` :22-58) returns `Dictionary<name, UnityGuid>` built from four sources:
  - `UnityExtensions` (name → real GUID) (:29-32)
  - the Mono2 or Mono4 BCL list, chosen by `HasMscorlib2` (:33-36, :47-57), mapped to `UnityEngineGUID` (:9)
  - the `Unity` list (UnityEngine plus `UnityEngine.*Module`) (:37-40)
  - `"UnityEngine"`, always added (:43)
- **`IsPredefinedAssembly`** (:11-20): Assembly-CSharp, Assembly-CSharp-firstpass, Assembly-CSharp-Editor, Assembly-CSharp-Editor-firstpass, Assembly-UnityScript, Assembly-UnityScript-firstpass. Only this predicate and the dictionary are ever used. `SpecialFileNames.IsProjectAssembly` exists but is unused.
- **Data source:** `AssemblyDataFile.Load()` (`EUP/Scripts/AssemblyDataFile.cs` :8-42) does a floor lookup by version on `ReferenceAssembliesJson`. That JSON is embedded in the NuGet package `AssetRipper.SourceGenerated` 1.4.0, produced from `assemblies.json` by `AssemblyDumper/Passes/Pass557_CreateSourceTpkClass.cs` :40-46. I extracted it: it has 111 version entries.
  - **UnityExtensions:** first populated at 4.6.0f1. Notable entries:
    - UnityEngine.UI = `f5f67c52d1564df4a8936ccd202a3bd8`, listed up to the 2019.2.0a11 and 2019.3.0a2 entries (including 2018.4.31f1 and 2019.1.14f1).
    - UnityEngine.Timeline and UnityEditor.Timeline in the entries from 2017.1.0b1 to 2019.1.0a7.
    - From 2019.2.0b1 only UnityEditor.VR remains, and the list is empty from 2020.1.0a20 onward.
  - **Never listed:** Unity.TextMeshPro, Unity.Timeline, Cinemachine/Unity.Cinemachine, Unity.InputSystem, URP/HDRP (`RenderPipelines`) and Unity.Burst/Collections/Mathematics (0 hits in the JSON). These are therefore treated as game code (Decompile or Save).
  - **Almost never listed:** `System.Runtime.CompilerServices.Unsafe` appears only in four pre-release entries (2021.2.0a19, 2021.2.0b13, 2022.1.0a7, 2022.1.0a10). Everywhere else it is game code too, including the forwarder that `PROC/Assemblies/ForwardingAssemblyGenerator.cs` :24-39 creates when the assembly is missing.
  - **Evidence from a real export:** the Content Warning DLL-mode export from the static-mesh validation runs has `Assets/Plugins/Unity.TextMeshPro.dll` with `.meta` guid `67dfb1fdfb2b407222eda8e23ac8b724` (MD5 of the name). Its prefabs contain `m_Script: {fileID: 1453722849, guid: 67dfb1fd…, type: 3}`.
  - **Data gaps:** the entries 2017.4.18f1, 2017.4.22f1, 2017.4.34f1, 2018.2.4f1, 2018.2.16f1, 2018.3.3f1, 2018.3.6f1, 2018.4.30f1, 2019.1.13f1 and 2019.2.4f1 have an **empty `Unity` list**, and some also have empty UnityExtensions. For games on exactly those patch versions, `UnityEngine.*Module` (and UnityEngine.UI) would be classified as game code.

## 2. MonoScript identity

| AssemblyExportType | fileID | guid | files written |
|---|---|---|---|
| Decompile | 11500000 = `ExportIdHandler.GetMainExportID(115)` (`ScriptExporter.cs` :30, :70; `EUP/ExportIdHandler.cs` :52-64) | MD5(UTF8 asmFixed ‖ ns ‖ class), `ScriptHashing.CalculateScriptGuid` (`EUP/Scripts/ScriptHashing.cs` :84-100) | `.cs` plus `.cs.meta` with the same GUID |
| Save | MD4(`"s\0\0\0"`+ns+class), first int32, little-endian (`ScriptHashing.cs` :19-73) | MD5(assemblyName) (:108-127) | `.dll` plus `.meta` |
| Skip | same MD4 | `ReferenceAssemblyDictionary[asm]` (`ScriptExporter.cs` :71) | none |

- Both hashes use the raw `ClassName_R` (generic names keep the backtick) and `GetAssemblyNameFixed` (`IMP/Structure/Assembly/MonoScriptExtensions.cs` :34-37, which strips `.dll`).
- Known MD4 values are pinned in `TST/ScriptHashingTests.cs` :8-17.

**How a PPtr becomes YAML:**
1. `YamlExporterBase.Export` (`EUP/Project/YamlExporterBase.cs` :11-43) creates a `ProjectYamlWalker`.
2. The MonoBehaviour's `m_Script` PPtr goes to `YamlWalker.VisitPPtr` (`EUP/YamlWalker.cs` :453-456).
3. `ProjectYamlWalker.CreateYamlNodeForPPtr` (`EUP/Project/ProjectYamlWalker.cs` :56-72) handles three cases:
   - PathID 0 → `{fileID: 0}`
   - resolvable → `container.CreateExportPointer(asset)`
   - otherwise → `MetaPtr.CreateMissingReference` (:66-70)
4. `ProjectAssetContainer.CreateExportPointer` (`EUP/ProjectAssetContainer.cs` :64-72) looks the asset up in the asset→collection map (built at :25-31) and calls `collection.CreateExportPointer`. An asset with no collection gets MissingReference.
5. `MetaPtr.ExportYaml` (`EUP/MetaPtr.cs` :11-35) writes `{fileID, guid, type}`; guid and type are omitted when the GUID is zero.

**Where the MonoScript → (guid, fileID) mapping lives:**
- Both MonoScript collection kinds call `ScriptExporter.CreateExportPointer(IMonoScript)` (:66-74):
  - the first script through `ScriptExportCollectionBase.CreateExportPointer`/`GetExportID` (`EUP/Scripts/ScriptExportCollectionBase.cs` :32-52)
  - every other script through the `SingleRedirectExportCollection` pointer (`ScriptExporter.cs` :38; GetExportID at `SingleRedirectExportCollection.cs` :58-62)

**Best override point for RPSR: `ScriptExporter`.**
- Add `AssemblyExportType.Package`. Return it from `GetExportType(string)` for known package assemblies, and in `CreateExportPointer` return `new MetaPtr(MonoScriptDecompiledFileID /*11500000*/, packageGuid, AssetType.Meta)` (serialized as type 3).
- Most exclusions then follow automatically: `ShouldExport` writes no `.cs`/`.meta`, the per-assembly loop neither decompiles nor copies the DLL, and no asmdef is created.
- **Do not** return `Skip` or add package names to ReferenceAssemblyDictionary:
  - :71 indexes the dictionary directly, so a package name would throw KeyNotFound.
  - `AssemblyDefinitionExporter` (:16-24) drops dictionary members from asmdef `references`. Game asmdefs must keep `"Unity.TextMeshPro"` and the like; package asmdef names equal the assembly names.
- Keep the reference-dictionary check first, so that pre-2019.2 UnityEngine.UI keeps its DLL GUID. Patch the `EmptyScriptExportCollection` loop (:33-54) separately.
- Decide a policy for classes in a package assembly that have no GUID in the table (MissingReference, or decompile).
- The registry must exist before `ProjectExporter` is built (`ExportHandler.cs` :109), because redirect pointers are computed during CreateCollections.
- **Alternative (worse):** an extra `IAssetExporter<IMonoScript>` registered after :174, or in `BeforeExport`, that returns `SingleRedirectExportCollection`. It still needs the GetExportType change, and if every MonoScript happened to be a package script, no ScriptExportCollection would ever be created.
- **GUID source:** nothing in the repo. The baseline report records that the TMP `.cs.meta` GUIDs are identical in textmeshpro 3.0.6 and ugui 2.0.0 (`Reports/ScriptRecovery_Baseline.md` :41-42), and that the UPM cache is at `%LOCALAPPDATA%\Unity\cache\packages`.

## 3. Existing package awareness
- **`PackageManifestPostExporter`** (`EUP/Project/PackageManifestPostExporter.cs` :8-20):
  - Always writes `ExportedProject/Packages/manifest.json`.
  - It goes through `protected virtual PackageManifest CreateManifest(UnityVersion)`, whose only input is the version, to `PackageManifest.CreateDefault` (`PackageManifest.cs` :17-22) and `AddDefaultDependencies` (:24-62).
  - Contents: only the 30 built-in `com.unity.modules.*` packages at "1.0.0" (`androidjni` from 2019.2).
  - `Dependencies` is a `Dictionary<string,string>` (:6) serialized as `{"dependencies":{…}}`, indented and in insertion order (`PackageManifestSerializerContext.cs` :5-9).
  - No packages-lock.json and no scoped registries.
  - `DoPostExport` receives `GameData` and `FullConfiguration`, so the packages in use can be derived there from `gameData.AssemblyManager.GetAssemblies()` and the bundle's MonoScripts.
- **`ProjectVersionPostExporter`** (`EUP/Project/ProjectVersionPostExporter.cs` :9-40) writes `ProjectSettings/ProjectVersion.txt` with `m_EditorVersion:`, plus `m_StandardAssetsVersion: 0` for Unity 5. It writes no revision line.
- **No uGUI, TMP, Cinemachine or Input System awareness anywhere.** A grep for `TextMeshPro|TMPro|ugui|com.unity.` hits only the module list and one test.
- **Hardcoded GUIDs that do exist:**
  - assemblies.json UnityExtensions (§1.5)
  - `UnityEngineGUID` (`ReferenceAssemblies.cs` :9)
  - the D/E/F engine-resource GUIDs (`PredefinedAssetCache.cs` :72-80)
- **Package types recognised by class name:** Timeline and PostProcessing grouping in `PROC/ScriptableObject/ScriptableObjectProcessor.cs` :27-57, through `SGX/MonoBehaviourExtensions.cs` :43-51.

## 4. MonoBehaviour serialized data
- **Read path:**
  - `IMP/AssetCreation/GameAssetFactory.cs` :69-98: if the file has a **type tree**, a SerializableTreeType structure is read immediately (:76-87; field names come from the tree). Otherwise an `UnloadedStructure` is stored (:90).
  - `UnloadedStructure.LoadStructure` (`IMP/Structure/Assembly/Serializable/UnloadedStructure.cs` :66-87) → `MonoScript.GetBehaviourType` (`MonoScriptExtensions.cs` :44-65) → `BaseManager.TryGetSerializableType` (:182-222, cached per FieldSerializer) → FieldSerializer.
  - The extension `monoBehaviour.LoadStructure()` (`IMP/Structure/Assembly/MonoBehaviourExtensions.cs` :8-15) is the entry point.
- **Layout rules** (assembly-derived):
  - Base-type fields come first (`SL/FieldSerializer.cs` :87-101), then the type's own fields in metadata order (:430-437).
  - Field name = `FieldDefinition.Name`, the IL name; auto-property backing fields appear as `<P>k__BackingField` (:229).
  - `[SerializeReference]` fields become managed-reference ids, plus a trailing registry field (:206-215, :109-113).
- **Inclusion rules:** `WillUnitySerialize` (`SL/FieldSerializer.Logic.cs` :43-116).
  - Excluded: static, const, `[NonSerialized]` and readonly fields.
  - Required: public, or `[SerializeField]`/`[SerializeReference]`.
  - Allowed types:
    - string
    - primitives, with version gates at :12-41
    - enums
    - Unity structs
    - `[Serializable]` classes and structs that are not abstract and not interfaces (:298-338; generic instances only from 2020)
    - `UnityEngine.Object` references, which become PPtrs
    - `T[]` and `List<T>` of the above
  - Never delegates or Dictionaries.
  - **Shells must keep** every such field with the same name, type, order and attributes, the field types' `[Serializable]`, and the base-type chain. Methods do not affect layout.
- **Write path:** `SerializableStructure.WalkEditor` (`.../Serializable/SerializableStructure.cs` :70-97) calls `walker.EnterField(this, etalon.Name)`, so the YAML keys are the serialized names. Values come from `SerializableValue.WalkEditor` (:810-952).
- **UnityEvents:** nothing in the repo references them yet (a grep for `m_PersistentCalls|m_MethodName` returns nothing).
  - The serialized names, checked in the decompiled 2021.3.58f1 CoreModule (`UnityEngine/Events/PersistentCall.cs` :10-32, `UnityEventBase.cs` :15-17, `PersistentCallGroup.cs` :10-12), nest like this:

    ```
    UnityEventBase
    └─ m_PersistentCalls (PersistentCallGroup)
       └─ m_Calls (List<PersistentCall>)
          └─ PersistentCall
             ├─ m_Target (Object)
             ├─ m_TargetAssemblyTypeName (string)
             ├─ m_MethodName (string)
             ├─ m_Mode
             ├─ m_Arguments
             └─ m_CallState
    ```
  - **Structural access:**
    - `structure.TryGetField`/indexer (`SerializableStructure.cs` :169-215)
    - `SerializableValue.AsStructure` (:121) and `.AsAssetArray` (:225-229; list elements are SerializableStructures)
    - `.AsString` (:107-111)
    - `.AsPPtr` (:124); resolve it with `monoBehaviour.Collection.TryGetAsset(fileID, pathID, out _)` (`Source/AssetRipper.Assets/Collections/AssetCollection.cs` :241)
  - **Easier route:** subclass `AssetWalker` (`EnterField` :47, `ExitField` :56, `VisitPrimitive<T>` :237, `VisitPPtr` :266) and track the current field name.
  - **Applies equally to:** type-tree structures and ScriptableObject assets.
  - **Unavailable when:** the structure cannot be loaded (Level 0 or missing DLLs).
- **AnimationEvents:**
  - `IAnimationClip.Events_C74` is an AssetList of AnimationEvent with no `Has_` guard; each `IAnimationEvent` has a `FunctionName` (Utf8String). This is per the AssetRipper.SourceGenerated 1.4.0 XML docs; the members are unused in the repo.
  - Enumerate with `gameData.GameBundle.FetchAssets().OfType<IAnimationClip>()`.
  - Function names carry no class, so matching must be by method name only.

## 5. Assembly processing (`EUP/ExportHandler.cs` `GetProcessors` :58-97, in order)
| line | processor | what it does (`PROC/Assemblies/…`) |
|---|---|---|
| 61 | AttributePolyfillGenerator | clones missing special attributes into mscorlib (:29-49) |
| 62 | MonoExplicitPropertyRepairProcessor | Mono only: creates properties for explicit interface implementations |
| 63 | ObfuscationRepairProcessor | strips CompilerGenerated from types with speakable names; renames invalid members and backing fields (:19-28) |
| 64 | ForwardingAssemblyGenerator | adds `System.Runtime.CompilerServices.Unsafe`/`System.Runtime.InteropServices` forwarders if absent (:14-64). The Unsafe forwarder is then exported as game code. InteropServices is in Mono4 only for entries after 2017.2.0b2. |
| 65-68 | MethodStubbingProcessor | **only when ImportSettings.ScriptContentLevel == Level1** (this is the Level 1 implementation) |
| 69 | NullRefReturnProcessor(level) | methods returning by ref → `ldnull; throw` (:31-40). Runs only for Mono at Level 1 or below and IL2Cpp at Level 2 or below (:20-27). |
| 70 | UnmanagedConstraintRecoveryProcessor | IL2Cpp only: adds IsUnmanaged constraints |
| 71-74 | NullableRemovalProcessor | if `RemoveNullableAttributes` |
| 75-78 | SafeAssemblyPublicizingProcessor | if `PublicizeAssemblies`; adds `[NonSerialized]` to newly public fields so the layout is kept (:91-96) |
| 79-80 | RemoveAssemblyKeyFileAttributeProcessor, InternalsVisibileToPublicKeyRemover | removes `[AssemblyKeyFile]`; strips `, PublicKey=…` from `[InternalsVisibleTo]` (both caused compile errors) |
| 83-96 | asset processors | SceneDefinition, OriginalPath, MainAsset, AnimatorController, AudioMixer, EditorFormat, StaticMeshSeparation, LightingData, Prefab, Sprite, ScriptableObject |

- **Level 1 stubbing:** `MethodStubbingProcessor` (:15-34):
  - Returns immediately for IL2Cpp (:17-20).
  - Clears the stream cache (:22).
  - Calls `ReplaceMethodBodyWithMinimalImplementation()` on **every method of every type in every module**, including mscorlib and UnityEngine (:24-33).
  - That method comes from AssetRipper.CIL 1.3.2 and delegates to `MethodStubber.FillMethodBodyWithStub`. Its call graph, inspected with a reverse-engineering tool, shows what the stub keeps:
    - only managed methods that have a body are touched
    - auto-property get/set keep their backing-field access, so `[field: SerializeField]` properties stay auto-properties
    - instance constructors initialize fields to defaults and call the base constructor with default arguments
    - out parameters are assigned defaults
    - the method returns `default(T)`
  - By-ref returns still need NullRefReturnProcessor afterwards.
- **Where JMIC goes:** yield the new processor after :64 and before :69. When JMIC is on, also yield `new NullRefReturnProcessor(ScriptContentLevel.Level1)`, because its gate otherwise skips Mono at Level 2.
- **Requirements for the JMIC processor:**
  - Call `manager.ClearStreamCache()` before mutating anything, as the IL-mutating processors do (for example `MethodStubbingProcessor.cs` :22).
  - Collect callbacks **before** pruning any members. Processors may load structures; `ScriptableObjectProcessor` does so at :101/:117/:171.
  - Unlike MethodStubbingProcessor, do not early-return for IL2Cpp.
- **Restricting stubbing to game assemblies:** Processing cannot reference `ReferenceAssemblies`, which lives in EUP. Either put the processor in EUP (`GetProcessors` can yield any `IAssetProcessor`), or inject a `Func<string,bool>`. Compute the set with `ReferenceAssemblies.GetReferenceAssemblies(gameData.AssemblyManager, gameData.ProjectVersion)` plus `!IsPackage`; these are the same inputs ScriptExporter uses (`ExportHandler.cs` :107).
- **Side effects:** the processed IL also feeds `AuxiliaryFiles/GameAssemblies`, the Hybrid/DLL saves and Primary Content, exactly as Level 1 does today.
- **Export-time alternatives:**
  - just before `DecompileWholeProject` (`ScriptExportCollection.cs` :68-76); this needs `ClearStreamCache`, and the resolver's PEFile cache must not be populated yet
  - per-file filtering in `CustomWholeProjectDecompiler.CreateFile` (`ScriptDecompiler.cs` :64-73), for example to drop `Properties/AssemblyInfo.cs` or package types

## 6. Settings plumbing
- **The three settings classes:**
  - `ImportSettings` (`IMP/Configuration/ImportSettings.cs` :6-50)
  - `ProcessingSettings` (`PROC/Configuration/ProcessingSettings.cs` :5-21)
  - `ExportSettings` (`EXP/Configuration/ExportSettings.cs` :5-76)

  All are `sealed record class` types with auto-properties and initializer defaults.
- **Storage:** each is held as a `JsonDataInstance` in `SingletonData` (`IMP/Configuration/CoreConfiguration.cs` :16-20, :45-50; `EXP/Configuration/FullConfiguration.cs` :11-21, :31-36). `GetStoredValue` returns the same mutable instance (`Source/AssetRipper.Configuration/SingletonDataStorage.cs` :24-34).
- **`Log()` methods:** add the new flags to `ExportSettings.Log` (:63-75) or `ProcessingSettings.Log` (:14-20). The latter currently omits Nullable/Publicize.
- **Where to put the flags:** suggested placement is RPSR in `ExportSettings`, because ScriptExporter and the manifest post-exporter already receive `FullConfiguration`. JMIC can live in either class.
- **Persistence:**
  - `SerializedSettings(Import, Processing, Export)` (`EXP/Configuration/SerializedSettings.cs` :9-50) maps to `AssetRipper.Settings.json` next to the exe (:11-13).
  - It is serialized with the source-generated `SerializedSettingsContext` (:6-10, indented, enums as numbers). New public bool properties serialize automatically, and missing keys keep their initializer defaults.
  - Load: `WEB/GameFileLoader.cs` :101-106 → `LoadFromDefaultPath` (`FullConfiguration.cs` :45-53).
  - Save: on settings POST, saved when `SaveSettingsToDisk` is set and deleted otherwise (`SettingsPage.cs` :319-326). The `/Localization` POST calls `MaybeSaveToDefaultPath` (`WEB/WebApplicationLauncher.cs` :242-253).
  - The headless validation driver `ar_run.py` writes this JSON itself (:21-51); add the new keys there too.
- **GUI form handling:**
  - Routes: `/Settings/Edit` and `/Settings/Update` (`WebApplicationLauncher.cs` :179-184).
  - `HandlePostRequest` (`SettingsPage.cs` :307-330) sets **every** generated bool to `form.ContainsKey(name)`, so an absent key means false (:310-313). It then calls `SetProperty` for the other keys (:314-317).
  - The layout is hand-written. A checkbox is placed with `WriteCheckBoxFor<Prop>(writer, Localization.<Key>[, disabled])`, as at :169-177.
  - Free slots in the Export box (:112-195): the empty column at :160-162 next to ScriptExportMode, and :183-185 or :190-192.
  - `WriteCheckBox` (:230-248) renders only a label, with no description; the id and name equal the property name.
- **SettingsPage.g.cs** is a checked-in file. It is generated by the **console app** `Source/AssetRipper.GUI.SourceGenerator`, not by a Roslyn generator:
  - `Program.Main` (:5-9) re-sorts `Localizations/en_US.json`, then runs `SettingsPageGenerator`.
  - The generator reflects the public instance properties of ImportSettings, ProcessingSettings and ExportSettings, in that order (`SettingsPageGenerator.cs` :108-117; `PropertyData.cs` :12-16).
  - A **bool** gets an entry in `booleanProperties` (:72-82) and a `WriteCheckBoxFor{Name}` method (:84-94).
  - An **enum** gets a `SetProperty` case and `WriteDropDownFor{Name}`, which requires a `{Enum}DropDownSetting` class.
  - Its paths are relative to the bin directory (`Paths.cs` :5-8, `"../../../../"` from `Source/0Bins/Other/AssetRipper.GUI.SourceGenerator/<Config>/`; output path set in the `.csproj` at :5).
  - If the generator cannot be run, hand-edit `SettingsPage.g.cs` in exactly the generated format: one `booleanProperties` line and one `WriteCheckBoxFor…` method per bool, in declaration order.
- **Localization:**
  - Source files: `Localizations/*.json` at the repository root, included as `AdditionalFiles` in `AssetRipper.GUI.Localizations.csproj`.
  - The incremental generator `LocalizationGenerator.cs` :19-82 takes its key set from en_US. Each `snake_key` becomes `public static string PascalKey => CurrentLanguageCode switch { "<lang>" => …, _ => "<English>" }`, with the English text as the summary (:58-76; casing at :84-105).
  - Add new keys to `en_US.json` only; other languages fall back to English.
  - Keys are sorted: `just_make_it_compile` goes after `json` (:114), and `restore_package_script_references` goes between `resources` (:187) and `results` (:188).
  - "Descriptions" are just additional `*_description` keys, used only by dropdowns (`WEB/Pages/Settings/DropDown/DropDownSetting.cs` :11-22).

## 7. Existing tests and helpers
- **`Source/AssetRipper.GUI.Web.Tests/SettingsPageTests.cs`:**
  - Renders `SettingsPage.Instance.WriteInnerContent` and regex-matches `<input … id="X">` (:40-50).
  - Covers three patterns: the checkbox is enabled (:9-13), it reflects the setting with a restore in `finally` (:15-31), and premium checkboxes stay disabled (:33-38).
- **`TST/ExportTests.cs`:**
  - Full-pipeline harness: `new ExportHandler(new()).Export(GameData, "output", VirtualFileSystem)` (:167-177); paths look like `/output/ExportedProject/Assets/...`.
  - `AssembliesHaveCorrectGuid` (:113-165) is the only MonoScript GUID test, and it covers UnityEngine.UI on 5.3-2018 only (the DLL GUID). It builds an in-memory AsmResolver assembly deriving from the stub `UnityEngine.MonoBehaviour` (`Source/UnityEngine` project) and loads it with `MonoManager.Read(stream, "X.dll")`. It creates `collection.CreateMonoScript()` (setting `ClassName_R` and `AssemblyName`) and `collection.CreateMonoBehaviour()` (setting `ScriptP`), then asserts the GUID appears in the `.asset`.
  - Default settings mean Hybrid mode. A Decompiled-mode test needs `ExportSettings.ScriptExportMode = Decompiled`.
- **Collection helper:** `AssetCreator.CreateCollection(version)` (`SGX/AssetCreator.cs` :54-59).
- **Processor-inclusion pattern:** `TST/StaticMeshes/StaticMeshSeparationTests.cs` :683-692 with a `TestExportHandler` that exposes `GetProcessors` (:765-768).
- **Hashing:** `TST/ScriptHashingTests.cs`.
- **Field rules:** `Source/AssetRipper.SerializationLogic.Tests/FieldSerializationTests.cs`, with helpers `ReferenceAssemblies.cs` :6-40 and `SerializableTypes.cs` :5-50. Also `TST/SerializableStructureTests.cs` and `TypeTreeNodeStructTests.cs`.
- **Not tested at all:** decompilation output, the `Assets/Scripts` layout, `.cs.meta` GUIDs in Decompile mode, asmdef, `manifest.json`, `ProjectVersion.txt`.

## 8. Gotchas checklist
1. Only the first MonoScript that reaches ScriptExporter creates the exporting collection, and EngineAssetsExporter claims engine-file MonoScripts first.
2. Returning `Skip` for a package assembly throws at `ScriptExporter.cs` :71 and strips asmdef references (`AssemblyDefinitionExporter.cs` :16-24).
3. `EmptyScriptExportCollection` writes dummies for every script, including engine and package scripts (:33-54).
4. Hybrid and DLL modes copy package DLLs into `Assets/Plugins` (`ScriptExportCollection.cs` :77-84). RPSR must suppress this too, or the types are duplicated.
5. The fallback dummy write (`ScriptExportCollection.cs` :92-103) can create duplicate or fake MonoBehaviour classes when decompilation fails, which is only logged at `ScriptDecompiler.cs` :56-59, or when the file name differs.
6. Every decompiled assembly gets `Properties/AssemblyInfo.cs` (with InternalsVisibleTo and so on).
7. Level 1 stubbing hits all assemblies and skips IL2Cpp. Ref returns need NullRefReturnProcessor. Always clear the stream cache before mutating.
8. Processed assemblies are what reaches `AuxiliaryFiles/GameAssemblies`, the DLL saves and Primary Content.
9. In the settings POST, a missing bool key means false.
10. The assemblies.json gaps (§1.5) and the forwarder assemblies are classified as game code.
11. Pre-2019.2 UnityEngine.UI is already a reference assembly with a DLL GUID. Leave that path unchanged.
