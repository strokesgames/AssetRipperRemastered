# Script Content Level 3: Current Architecture and IL2CPP Method-Recovery Feasibility

> Historical record from October 2026: the research done before Script Content Level 3 was implemented, on AssetRipper 2.0.0. "Current" in the title and the `file:line` references describe the code at that time. The design that was built is in `Level3_Reconstruction_Architecture.md`, and its results are in `Level3_Reconstruction_FinalReport.md`.

Repository at HEAD `beeb50ee1` (v2.0.0). All `file:line` references are relative to `Source\` and come from the working tree. `AssetRipper.Export.UnityProjects/ExportHandler.cs` contains the uncommitted static-mesh edits (+1 line after line 17, +4 lines after line 88).

**Concurrent edits.** While this research was running, the start of the Script Recovery work changed four cited files in the working tree:
- `Localizations/en_US.json` (new Level 3 text and new keys),
- `AssetRipper.Export/Configuration/ExportSettings.cs` (new `JustMakeItCompile` and `RestorePackageScriptReferences`),
- `…/DropDown/ScriptContentLevelDropDownSetting.cs` (Level 3 description no longer Premium-gated),
- `…/Settings/SettingsPage.cs` (new "Script recovery options" row).

For those four files, the citations describe the **HEAD** content.
Cpp2IL facts come from inspecting the **referenced NuGet binaries**, without building anything. The inspection used reflection (`GetExportedTypes`) plus ILSpy 11.1 decompilation run from `dotnet fsi` on local copies of the binaries. Cpp2IL members are cited as `Type.Member`.

---

## 0. Key facts

- **Level 3 in this open-source build does nothing for IL2CPP.** `IL2CppManager` only swaps in `RecoveryProcessingLayers` and `RecoveryOutputFormat` (`AssetRipper.Import/Structure/Assembly/Managers/IL2CppManager.cs:43,45,98-100,112-114`). Nothing in the tree assigns them, so both fall back to the defaults.
- **Level 3 currently has one side effect, and it is a regression.** `NullRefReturnProcessor` skips IL2CPP at Level 3 (`AssetRipper.Processing/Assemblies/NullRefReturnProcessor.cs:24-27`). As a result, stubs for by-ref-returning methods keep the null-ref return (`ldc.i4.0; conv.u; ret`, from AssetRipper.CIL `AddNullRef`). That fails to compile before C# 11, and the default `AutoSafe` language setting never selects anything above C# 9 (`ScriptLanguageVersion.cs:52-82`).
- **The referenced Cpp2IL is `AssetRipper.Cpp2IL.Core` 1.0.9.** It is ds5678's fork of SamboyCoding/Cpp2IL, branch `assetripper`, commit `291ce6cb95e9cbe661831c53d5ed8fff833d8318` (`AssetRipper.Import/AssetRipper.Import.csproj:12`). It already ships a full ISIL analysis pipeline (`MethodAnalysisContext.Analyze()`: SSA, type propagation, metadata resolution), an `IlGenerator` (ISIL→CIL), and `AsmResolverDllOutputFormatIlRecovery`. Enabling it takes one assignment, but the generator is best-effort and not "safe" (see §12-13).
- **ISIL is produced only for x86/x64.** AssetRipper registers the legacy `Arm64InstructionSet` (`useNewArm64 = false`, `IL2CppManager.cs:22-30`), and its `GetIsilFromMethod` returns an empty list. The same is true of `ArmV7InstructionSet` and `WasmInstructionSet`. Only `X86InstructionSet` and `NewArmV8InstructionSet` lift to ISIL.
- **Premium's Level 3 appears to ship its own analysis engine.** The Premium reference build's logs for Level 3 runs (`AssetRipper_20260710_000822.log`, `AssetRipper_20260724_164153.log`, both Android ARM64) contain Cpp2IL messages that do **not** exist in the open-source Cpp2IL.Core/LibCpp2IL 1.0.9 binaries: "Running entire .text section through Arm64 disassembler…" and "FieldUtils#GetStaticFieldByOffset…" (checked by string search). So Premium's Level 3 ("traditional decompilation approach", `docs/articles/PremiumFeatures.md:30-36`) uses code that is not in this repo or its packages.

---

## 1. What each Script Content Level does today

| Level | Mono | IL2CPP |
|---|---|---|
| 0 | `DisableScriptImport` (`AssetRipper.Import/Configuration/CoreConfiguration.cs:14`) → backend `Unknown` → `BaseManager` with no assemblies (`AssetRipper.Import/Structure/GameStructure.cs:90-98,117-121`). MonoBehaviours are readable only through embedded type trees. Every MonoScript is still exported as a dummy `MonoBehaviour` (`EmptyScriptExportCollection.cs:33-54`). The label "Scripts are not exported" (`Localizations/en_US.json:195`) is therefore inaccurate. | Same. |
| 1 | Real Mono DLLs. `MethodStubbingProcessor` then replaces **every** body with AssetRipper.CIL `ReplaceMethodBodyWithMinimalImplementation` (`ExportHandler.cs:65-68`, `MethodStubbingProcessor.cs:15-34`), and `NullRefReturnProcessor` turns by-ref returns into `throw null`. | **Identical to Level 2.** `MethodStubbingProcessor` returns early for IL2CPP (`MethodStubbingProcessor.cs:17-20`). |
| 2 (default, `ImportSettings.cs:11`) | Full original IL. `NullRefReturnProcessor` skips Mono at Level 2 and above (`NullRefReturnProcessor.cs:20-23`). | Cpp2IL type shells with `AsmResolverDllOutputFormatDefault` minimal bodies (§3.4), plus `NullRefReturnProcessor`. |
| 3 | Same as Level 2 (no code path differs). | Same as Level 2 in this build (statics are `null`), **minus** `NullRefReturnProcessor`. In Premium the statics are presumably assigned (closed source). |
| 4 | Commented out (`AssetRipper.Import/Configuration/ScriptContentLevel.cs:21-24`). Its localization strings remain (`en_US.json:202-203`). | — |

- **GUI (HEAD):** `ScriptContentLevelDropDownSetting` lists every enum value. For Level 3 in the free edition only the *description* changes, to "Not available in the free edition" (`AssetRipper.GUI.Web/Pages/Settings/DropDown/ScriptContentLevelDropDownSetting.cs:25-27`, `DropDownSetting.cs:7,13-22`). Options are never disabled (`SettingsPage.cs:250-280`), so free users can select it and get the regression above.
- **How "Premium" is detected:** `GameFileLoader.Premium` is true when `ExportHandler` is a subclass (`AssetRipper.GUI.Web/GameFileLoader.cs:40`). The hooks are `ExportHandler.BeforeExport` (`ExportHandler.cs:132-135`) and the overridable `GetProcessors`/`GetPostExporters`.
- The `MonoBehaviourTester` tool hard-codes Level 2 (`AssetRipper.Tools.MonoBehaviourTester/Program.cs:51`).

---

## 2. IL2CPP detection and inputs

- **Platform order:** Windows → Linux → Mac → Android → iOS → Switch → PS4 → WebGL → WebPlayer → WiiU → WindowsPhone, then Mixed for leftover paths (`AssetRipper.Import/Platforms/PlatformChecker.cs:9-65`). The backend is IL2CPP when `HasIl2CppFiles()` holds, that is, when both paths are set and both files exist (`PlatformGameStructure.cs:393-399`). Otherwise it is Mono if managed DLLs are present.
- **Binary and metadata paths per platform:**
  - Windows: `GameAssembly.dll` + `<Game>_Data/il2cpp_data/Metadata/global-metadata.dat` (`WindowsGameStructure.cs:29-44`).
  - Linux: `GameAssembly.so` (`LinuxGameStructure.cs:29-44`).
  - Mac: `Contents/Frameworks/GameAssembly.dylib` (`MacGameStructure.cs:30-46`).
  - iOS: `Payload/<App>.app/<App>` + `Data/Managed/Metadata` (`iOSGameStructure.cs:23-36`).
  - Switch: `exefs/main` (`SwitchGameStructure.cs:27-29`).
  - PS4: `Il2CppUserAssemblies.prx` (`PS4GameStructure.cs:12,31-44`).
  - WindowsPhone: `WindowsPhoneGameStructure.cs:21-36`.
  - **WebGL, WebPlayer, WiiU and Mixed never become IL2CPP** (paths `null`: `WebGLGameStructure.cs:72-74`, `MixedGameStructure.cs:40-42`). A loose GameAssembly plus metadata dropped as a "mixed" input is therefore not supported.
- **Android:** the root must contain `assets/bin/Data` (`AndroidGameStructure.cs:15-19,69-85`). Metadata comes from `assets/bin/Data/Managed/Metadata/global-metadata.dat` (`:28`). The binary is the **first** `libil2cpp.so` found anywhere under `lib/` (`:143-151,178`). There is no ABI preference (arm64-v8a vs armeabi-v7a vs x86). An OBB is supported as an extra data path (`:45-60`).
- **Archives:** `.apk/.zip/.obb/.ipa/.xap/.appx/.vpk` are unzipped to a temporary directory. `.xapk/.apks/.apk+` are unzipped and every inner `.apk` is merged into one directory (`AssetRipper.Import/Structure/ZipExtractor.cs:25-52,66-84`), so split-APK ABI libraries land under `lib/`.
- **Unity version:** `gameStructure.Version ?? Cpp2IlApi.DetermineUnityVersion(UnityPlayerPath, GameDataPath)` (`IL2CppManager.cs:79`). Windows, Linux and Mac leave `Version = null`, so LibCpp2IL works it out from UnityPlayer or the data files. A default version causes a hard failure (`:81-84`).
- **Metadata and binary handling:** AssetRipper only passes the two paths: `Cpp2IlApi.InitializeLibCpp2Il(GameAssemblyPath!, MetaDataPath!, UnityVersion, false)` (`:94`), which reaches `LibCpp2IlMain.LoadFromFileAsContext`. Consequences:
  - Manual CodeRegistration/MetadataRegistration input is disabled.
  - `Cpp2IlApi.Init()` and the plugin manager are **never called**, so no metadata fixup functions (decryption or deobfuscation hooks) run, and the built-in `StrippedCodeRegSupportPlugin` (`Cpp2IL.Plugin.StrippedCodeRegSupport`) is inactive.
  - Binary formats come from `LibCpp2IlBinaryRegistry.RegisterBuiltInBinarySupport()` (`:32`): PE, ELF, Mach-O/universal, NSO, WASM.
  - Instruction sets are registered statically (`:18-30`): X86_32/X86_64 → `X86InstructionSet` (Iced), WASM → `WasmInstructionSet`, ARM_V7 → `ArmV7InstructionSet` (Capstone), ARM_V8 → `Arm64InstructionSet` (Capstone, legacy). Upstream's `Cpp2IlCorePlugin.OnLoad` defaults ARM_V8 to `NewArmV8InstructionSet` (Disarm) unless `CPP2IL_LEGACY_ARM64` is set.
- **Logging:** Cpp2IL `InfoLog`/`WarningLog`/`ErrorLog`/`VerboseLog` are bridged to `LogCategory.Cpp2IL`, with **warnings downgraded to Verbose** (`AssetRipper.Import/Logging/Logger.cs:15-24`).

---

## 3. Cpp2IL integration

### 3.1 Packages actually referenced

There is no `Directory.Packages.props`. Central package management was tried in `d26e81f74` and reverted in `01787539d`.

- `AssetRipper.Cpp2IL.Core` 1.0.9, referenced by `AssetRipper.Import.csproj:12`. Lib TFMs net8/9/10 (net10 used); NuGet package cache entry `assetripper.cpp2il.core/1.0.9`; file version `1.0.9+291ce6cb…`; byte-identical to `0Bins\AssetRipper.GUI.Free\Debug\Cpp2IL.Core.dll`. Its dependencies:
  - `AssetRipper.LibCpp2IL` 1.0.9, which brings `AssetRipper.Primitives` 3.2.0 and the `WasmDisassembler` namespace.
  - `AsmResolver.DotNet` 6.0.1.
  - `AssetRipper.CIL` ≥1.3.1 (resolves to 1.3.2).
  - `AssetRipper.Gee.External.Capstone` 2.3.2 (native capstone).
  - `Disarm` 2022.1.0-master.99.
  - `Iced` 1.21.0.
- No XML docs ship for Cpp2IL or LibCpp2IL.
- Extra feed: `nuget.config` → `https://nuget.samboy.dev/v3/index.json`.
- `AssetRipper.ICSharpCode.Decompiler` 11.1.0.9736 (ILSpy commit `c9f90082…`), referenced by `AssetRipper.Export.csproj:9`.

### 3.2 Pipeline (`IL2CppManager.Initialize`, `:66-122`)

1. `ClearStaticState?.Invoke()` (`:92`; no subscribers in this repo, it is a Premium hook).
2. `InitializeLibCpp2Il`. This builds `Cpp2IlApi.CurrentAppContext`, an `ApplicationAnalysisContext` whose constructor computes `RawBytes` for **every** method (`EnsureRawBytes`) and fills `MethodsByAddress`.
3. Processing layers: `PreProcess` on all, then `Process` on all (`:102-110`).
4. `outputFormat.BuildAssemblies(CurrentAppContext)`, then `Add` each assembly (`:116-121`).
5. The app context is **never released**, so the whole Cpp2IL model stays in memory after load. That also means it is still reachable later (§14).

### 3.3 Layers and formats per level

- **Layers, all levels in this build:** `DefaultProcessingLayers` = `AttributeAnalysisProcessingLayer` + AssetRipper's `MethodOverrideNameFixer` (`:35-39`; `MethodOverrideNameFixer.cs:10-50`, which sets `OverrideName` to the base method's name).
- Level 3 would use `RecoveryProcessingLayers ?? Default` and `RecoveryOutputFormat ?? DefaultOutputFormat`, where `DefaultOutputFormat` is `AsmResolverDllOutputFormatDefault` (`:41,98-100,112-114`).
- `AttributeInjectorProcessingLayer` (Address/Token/FieldOffset attributes) was removed in `42029c063` (2022-12-16).

### 3.4 Method bodies the default format emits

`AsmResolverDllOutputFormatDefault.FillMethodBody` calls `methodDefinition.ReplaceMethodBodyWithMinimalImplementation()`, which is AssetRipper.CIL `MethodStubber.FillMethodBodyWithStub` (verified by decompiling). It skips non-managed, abstract, PInvoke, InternalCall and runtime methods, then:

- **Auto-property accessors get real bodies.** A getter or setter whose type has a private `<Name>k__BackingField` with matching type and static-ness gets `ldfld`/`stfld` (a name-based heuristic).
- Struct instance constructors zero every non-fixed-buffer instance field.
- Reference-type constructors call the **first accessible** base constructor, passing default arguments (not necessarily the original one).
- `out` parameters are assigned default (`initobj` or `ldnull; stind.ref`).
- The method then returns `default(T)`. By-ref and pointer return types get `ldc.i4.0; conv.u` (`AddNullRef`).

---

## 4. Assembly reconstruction and resolution

- **`BaseManager`** (`AssetRipper.Import/Structure/Assembly/Managers/BaseManager.cs`):
  - Assemblies live in `m_assemblies`, keyed by name without `.dll` (`:16,99-102`).
  - `Add` registers the assembly in the shared AsmResolver `RuntimeContext`, or throws if it belongs to a different context (`:61-77`). `RuntimeContext` is taken from the first assembly that has one (`:24-31`).
  - `Read` and `Load` handle stream-based and file-based assemblies (`:48-59,104-112`).
  - `FindAssembly` calls the request callback on a miss and caches **negative** results (`:234-248`).
  - `FindType` searches top-level types only, with exact namespace and name (`:250-267`; `ModuleExtensions.cs:7-19`).
  - `IsValid` rejects abstract types (`:136-160`).
  - `TryGetSerializableType` builds `SerializableType` through `FieldSerializer` with per-version caches (`:182-222`).
  - PE streams are built lazily and cached (`:79-92`). Processors must call `ClearStreamCache()` after changing an assembly.
- **`GameStructure.OnRequestAssembly`** tries the bundle resource `<name>.dll` first, then the platform `Assemblies` dictionary, and otherwise warns "Assembly 'X' hasn't been found" (`GameStructure.cs:141-161`). For IL2CPP that dictionary is always empty: `CollectMainAssemblies` is Mono-only (`PlatformGameStructure.cs:290-309`).
- **`MonoManager`** loads `Managed/*.dll`. It uses the game's mscorlib, or the .NET 10 `System.Runtime` renamed to `mscorlib`, as the core library (`MonoManager.cs:20-97`).
- **IL2CPP:** Cpp2IL `BuildStubAssemblies` names each assembly `AssemblyAnalysisContext.Name` with module `CleanAssemblyName + ".dll"`. It builds the IL2CPP `mscorlib` first and creates the `RuntimeContext` (`DotNetRuntimeInfo.NetCoreApp(9,0)`, corlib = Cpp2IL's mscorlib); `BaseManager` adopts that context.
- **MonoScript name matching:** `GetAssemblyNameFixed` → `SpecialFileNames.FixAssemblyName`, which strips `.dll` and maps `CSharp`/`Boo`/`UnityScript` (and their "- first pass" forms) to `Assembly - X` (`AssetRipper.IO.Files/SpecialFileNames.cs:74-108`).

## 5. What Cpp2IL reconstructs vs what AssetRipper adds

**Cpp2IL** (`AsmResolverAssemblyPopulator`, decompiled), all from global-metadata plus binary registrations:

- Types with flags and nesting. `ConfigureTypeSize` adds packing/size `ClassLayout`.
- Base types; enums use `System.Enum`, with a special case for metadata ≥ 35.
- Interfaces.
- Generic parameters, their attributes and constraints.
- Fields: `Constant` (const and enum values), `FieldRva` (static array initial data), and `FieldOffset` for explicit layout.
- Methods: signature, `ImplAttributes`, parameters with defaults, generic parameters, and `[UnmanagedCallersOnly]`.
- Properties and events with their semantics.
- Explicit interface `MethodImplementations`, plus property definitions synthesized for explicitly implemented interface properties.
- Exported types.
- **Custom attributes:**
  - Metadata **v29 and later** (Unity 2021.2+ era): full constructor arguments and named arguments (`V29AttributeUtils`).
  - **Before v29:** `HasCustomAttributes.AnalyzeCustomAttributeData` keeps only the attribute *types*. It picks the parameterless constructor, or else the first one with **no arguments**, and `AnalyzedCustomAttribute.IsSuitableForEmission` then **drops** every attribute whose constructor has parameters (for example `[Header("…")]` and `[Range]`). It still runs the full `CaCacheGeneratorAnalysis.Analyze()` pipeline per attribute generator, and the result is unused.

**AssetRipper adds** (§6): override names (`MethodOverrideNameFixer`), unmanaged constraints, obfuscation repair, attribute polyfills, forwarder assemblies, and InternalsVisibleTo/KeyFile cleanup. Mono-only explicit-property repair is skipped for IL2CPP because Cpp2IL already handles it (`MonoExplicitPropertyRepairProcessor.cs:20-23`).

---

## 6. Assembly processors (`ExportHandler.GetProcessors`, `ExportHandler.cs:58-80`)

| # | Processor (`AssetRipper.Processing/Assemblies`) | Runs when | Effect |
|---|---|---|---|
| 1 | `AttributePolyfillGenerator` (`:29-49`) | always, if mscorlib exists | Clones embedded polyfill attribute types into mscorlib. |
| 2 | `MonoExplicitPropertyRepairProcessor` (`:18-104`) | Mono only | Creates missing explicit-interface properties. |
| 3 | `ObfuscationRepairProcessor` (`:19-28`) | always | Strips `[CompilerGenerated]` from speakable types; renames or copies accessors to match `get_X`/`I.get_X`; renames `k__BackingField` fields. |
| 4 | `ForwardingAssemblyGenerator` (`:14-64`) | always | Adds `System.Runtime.CompilerServices.Unsafe` and `System.Runtime.InteropServices` forwarders for ILSpy. |
| 5 | `MethodStubbingProcessor` (`:15-34`) | Level 1, **non-IL2CPP only** | Minimal implementation for every method. |
| 6 | `NullRefReturnProcessor` (`:18-41`) | Mono: Level ≤ 1. IL2CPP: Level ≤ 2 | By-ref-returning bodies become `ldnull; throw`. |
| 7 | `UnmanagedConstraintRecoveryProcessor` (`:16-67`) | IL2CPP only | Adds `IsUnmanagedAttribute` to generic parameters used as `T*`. |
| 8 | `NullableRemovalProcessor` | `RemoveNullableAttributes` (default false) | Removes `Nullable`/`NullableContext` attributes. |
| 9 | `SafeAssemblyPublicizingProcessor` | `PublicizeAssemblies` (default false) | Makes members public and adds `[NonSerialized]` to newly public fields. |
| 10 | `RemoveAssemblyKeyFileAttributeProcessor` | always | Removes `AssemblyKeyFileAttribute`. |
| 11 | `InternalsVisibileToPublicKeyRemover` | always | Strips `PublicKey=` from InternalsVisibleTo. |

Removed in the past: `IEnumeratorRepairProcessor`, which made IL2CPP `MoveNext` public (deleted in `b489c3d80`, 2025-02-24).

## 7. MonoBehaviour and MonoScript association (GUIDs in brief)

- **Reading MonoBehaviour data:**
  - With type trees: `SerializableTreeType` is used directly (`AssetRipper.Import/AssetCreation/GameAssetFactory.cs:76-87`).
  - Without them: an `UnloadedStructure` is created (`:88-91`) and later resolved by `ScriptP.GetBehaviourType(manager)`. That calls `GetScriptID(fixedAssembly, ns, ClassName)`, then `IsValid`, then `TryGetSerializableType` (`MonoScriptExtensions.cs:44-65`; `UnloadedStructure.cs:66-87`). On failure it logs a warning with the reason and sets `Structure = null`.
- **Method bodies have no influence on deserialization.** Only type shells and field layouts matter, so Levels 1-3 deserialize identically.
- **GUIDs** (`AssetRipper.Export.UnityProjects/Scripts/ScriptHashing.cs`, `ScriptExporter.cs:66-74`):
  - Decompiled scripts: GUID = `MD5(assemblyNoExt, namespace, class)`, fileID `11500000`.
  - Assemblies saved as DLLs: fileID = `MD4("s\0\0\0"+ns+name)`, GUID = `MD5(assemblyName)`.
  - Unity reference assemblies: known GUIDs from `ReferenceAssemblies` (`:22-45`).

## 8. Export and ILSpy integration

- **Mode** (`ScriptExporter.GetExportType`, `:76-100`), default `Hybrid` (`ExportSettings.cs:25`):
  - Predefined assemblies (`Assembly-CSharp*` and `Assembly-UnityScript*`, `ReferenceAssemblies.cs:11-20`) are decompiled.
  - Other non-reference assemblies are **saved as DLLs** to `Assets/Plugins` with a PluginImporter meta (`ScriptExportCollection.cs:63-85,134-151`). For IL2CPP those are stubbed DLLs.
  - The dropdown labels `DllExportWithRenaming` "Not implemented"; in code it behaves like Save.
  - All processed assemblies are also written to `AuxiliaryFiles/GameAssemblies` (`DllPostExporter.cs:11-27`).
- **ILSpy settings** (`ScriptDecompiler.cs:28-48`):
  - `WholeProjectDecompiler.DecompileProject`, run **per assembly**, writing one file per top-level type.
  - `UseNestedDirectoriesForNamespaces`, `AlwaysShowEnumMemberValues`, `ShowXmlDocumentation`; optional `AlwaysUseGlobal` with `UsingDeclarations=false`.
  - `NullProjectFileWriter`, so no csproj (`ILSpyWholeProjectDecompiler.cs:11-13`, `NullProjectFileWriter.cs`).
  - `ThrowOnAssemblyResolveErrors` is left at the ILSpy default (`true`).
  - Assemblies resolve from in-memory PE streams through `ILSpyAssemblyResolver` (`:57-90`).
  - `UnitySourceGeneratedAssemblyMonoScriptTypes_v1.cs` is suppressed (`ScriptDecompiler.cs:62-73`).
- **Language version** (`AssetRipper.Export/Configuration/ScriptLanguageVersion.cs:52-82`):
  - AutoSafe: C# 9 for 2022.1a3+ or 2021.2b6+, C# 8 for ≥2020.2, C# 7.3 for ≥2019.2, otherwise C# 4.
  - AutoExperimental additionally gives 7.3 for ≥2018.3 and 6 for ≥2017.1.
- **Error handling:**
  - AssetRipper only catches exceptions that escape `DecompileProject` (`ScriptDecompiler.cs:52-59`).
  - ILSpy 11.1 itself is error-tolerant (decompiled). A method failure in `CSharpDecompiler.DecompileBody` is recorded in `Errors` and the body is replaced by a **comment-only block**, which fails to compile for non-void methods. A file failure in `WholeProjectDecompiler.ProcessFiles` is recorded and gets an error comment.
  - **AssetRipper never reads `WholeProjectDecompiler.Errors`**, so these failures are invisible in the log.
  - `ScriptDecompiler.ScriptContentLevel` and `ScriptingBackend` are set but unused (`:17-18`).
- **GUI MonoScript preview** still returns `EmptyScript`, marked "Todo: replace with ILSpy" (`AssetRipper.GUI.Web/Pages/Assets/AssetAPI.cs:473-492`).

## 9. Failure paths and fallbacks

- **Assembly manager initialization fails.** Causes include an unknown Unity version, `LibCpp2ILInitializationException`, `InstructionSetHandlerNotRegisteredException`, or an exception in `BuildAssemblies`. The handler logs "Could not initialize assembly manager…" and the manager is **replaced by `BaseManager`/Unknown** (`GameStructure.cs:102-112`). Every script becomes a dummy, and MonoBehaviours without type trees become unreadable. There is no partial recovery and no per-assembly fallback.
- **A MonoScript type is missing in the decompile path.** `ShouldExport` returns false (`ScriptExportCollection.cs:41-51`). If the type is present but no file was produced at the expected path, an `EmptyScript` is written there (`:87-114`). With no assemblies at all (`!IsSet`), `EmptyScriptExportCollection` writes dummies for everything.
- **Inside Cpp2IL's own IL recovery** (not used in this build): an exception produces `throw new Exception(msg)`, and empty ISIL produces the minimal implementation (§12).

## 10. Current weaknesses (verified)

1. Level 3 is an empty hook in this build and disables the by-ref fix for IL2CPP (§0). It can be selected in the free GUI.
2. There is no ISIL on ARM64 (Android, iOS, Switch, Apple Silicon), ARMv7 or WASM with the current registration. WebGL IL2CPP is never detected.
3. There is no 32-bit calling-convention model: `X64CallingConventionResolver` knows only Microsoft x64 (`rcx,rdx,r8,r9`) and SysV x64 (`rdi,rsi,…`), so x86-32 recovery would be poor.
4. Android has no ABI selection (`AndroidGameStructure.cs:150`). Loose GameAssembly plus metadata input is unsupported.
5. Cpp2IL plugins are never initialized, so there is no stripped-CodeRegistration fallback and no metadata fixup hooks. Manual address input is disabled.
6. Attributes before metadata v29 lose their arguments, and attributes with parameterized constructors are dropped (§5).
7. ILSpy per-method and per-file errors are swallowed silently. There is no compile or IL validation step.
8. Stub semantics are heuristic: the base constructor is the first accessible one, and auto-properties are detected by name only.
9. Global static Cpp2IL state persists for the whole process (`CurrentAppContext`, `SharedState`, `AsmResolverUtils.TypeDefsByIndex`).
10. Type lookup is top-level only (`FindType`). Assembly-miss results are cached permanently (`BaseManager.cs:246`).
11. Cpp2IL warnings are logged at Verbose level, which hides analysis problems.

---

## 11. Git history (script reconstruction, Cpp2IL analysis, Level 3/4)

| Commit | Date | What |
|---|---|---|
| `d872d75cc`, `33bdc2013` | 2021-07-23 | First Cpp2IL integration (Cpp2IL 2021, Mono.Cecil): `MakeDummyDLLs`, `RunAttributeRestorationForAllAssemblies`, `ScanForKeyFunctionAddresses`. |
| **`19d8044ff`** | 2021-11-26 | **Old Level 3/4.** Levels renumbered 0-4; `Il2CppManager` ran `Cpp2IlApi.AnalyseAssembly(AnalysisLevel.IL_ONLY, asm, keyFunctionAddresses, null, true, unsafeAnalysis)` for Level ≥ 3, with `unsafeAnalysis` = Level 4. Used `Samboy063.Cpp2IL.Core` 2021.6.1 (legacy ASM→IL "Actions" engine). The same commit added `MethodStripper` (ILSpy AST transform) for Level 1. |
| `430bfd8d3` | 2022-05-26 | Community work on method stripping to reduce compile errors (#316). |
| `2a19e28c7`, `9fefbc001` | 2022-06-03 | Attribute restoration on ARM toggled; `Il2CppManager.cs` → `IL2CppManager.cs`. |
| **`1ce15b135`** | 2022-11-11 | Switch to AsmResolver plus the Cpp2IL dev branch (2022.1.0-dev.756). **`AnalyseAssembly` removed**; `contentLevel` kept "For when analysis is reimplimented in Cpp2IL" (still at `IL2CppManager.cs:54-57`). Processing layers + `AsmResolverDummyDllOutputFormat`; `useNewArm64 = true`. |
| `42029c063` | 2022-12-16 | `AttributeInjectorProcessingLayer` dropped. |
| `e7a9b7ee2` | 2022-12-26 | `MethodStubbingProcessor` introduced; old ILSpy fix-up transforms deleted (EnsureOutParamsSet, EnsureValidBaseConstructor, FixExplicitInterfaceImplementation, …) — candidates to revive for post-decompile repair. |
| `987df8f50` | 2023-01-14 | "Use Capstone for Arm V8": `useNewArm64 = false`. |
| `3e916493e` | 2023-07-20 | Level 3/4 removed from the enum and UI. |
| `11def9927` | 2024-01-01 | `AsmResolverDummyDllOutputFormat` → `AsmResolverDllOutputFormatDefault`. |
| `e07cd7c38` | 2024-01-23 | Stubbing moved to AssetRipper.CIL. |
| **`89bdb81b9`** | 2024-12-25 | **Current Level 3**: static `Recovery*` hooks plus `ClearStaticState`; GUI description is Premium-only. |
| `9849f2988` → `d112660e4` | 2025-01-16 → 2026-05-25 | Premium docs: "Traditional Il2Cpp Recovery/Analysis", 10-20 % of methods on x86, System/Unity/mscorlib excluded. |
| `b489c3d80`, `fab3242a7`, `df749a726` | 2025-02/03 | Explicit-override recovery; `NullRefReturnProcessor`; `MethodOverrideNameFixer`. |
| `b3d503e81` / `ddb5e47c0` | 2025-07-16 / 07-20 | `useNewArm64 = true` ("Disable Capstone"), **reverted after 4 days** with no reason given. |
| `f5dfad75e` → `39e7088af` | 2025-12-08 → 2026-08-03 | Switch to the `AssetRipper.Cpp2IL.Core` fork; now 1.0.9 ("Fix a regression in Cpp2IL", #2320). |

- Fork history from the NuGet cache: in **1.0.0/1.0.1** (and upstream `2022.1.0-development.1390`), `AsmResolverDllOutputFormatIlRecovery` exists but only emits `throw null`. `IlGenerator`, `SsaForm`, `MetadataInitGuardRemover` and `InterfaceDispatchRecovery` are **absent** there and **present in 1.0.9**, so the real ISIL→IL pipeline is recent.
- The side branches (`generate-sprite-edges`, `serialized-file-version-23`) are unrelated.

---

## 12. Cpp2IL 1.0.9 API surface for method recovery (confirmed by reflection and decompilation)

- **`MethodAnalysisContext`** (`Cpp2IL.Core.Model.Contexts`):
  - Fields: `RawBytes` (`BinarySlice`: `Length`, `AsSpan()`, `ToArray()`), `ConvertedIsil` (`List<Instruction>`), `ControlFlowGraph` (`ISILControlFlowGraph`), `DominatorInfo`, `Locals`, `ParameterLocals`, `ParameterOperands`, `AnalysisWarnings`, `Parameters`, `Definition` (`Il2CppMethodDefinition`), `DeclaringType`.
  - Properties: `UnderlyingPointer`, `Rva`, `IsStatic`, `IsVirtual`, `IsAbstract`, `IsFinal`, `IsNewSlot`, `IsVoid`, `ReturnType`, `BaseMethod`, `Overrides`, `FullName`, `FullNameWithSignature`.
  - Methods: `EnsureRawBytes()`, **`Analyze()`**, `AddWarning()`, **`ReleaseAnalysisData()`** (nulls `ConvertedIsil`, `ControlFlowGraph`, `DominatorInfo`).
  - Tunable: `static int MaxMethodSizeBytes = 18000`; larger methods are skipped with a warning and get empty ISIL.
  - Related types: `ConcreteGenericMethodAnalysisContext`, `NativeMethodAnalysisContext`, `AttributeGeneratorMethodAnalysisContext`.
- **`Analyze()` pipeline, in order:**
  1. `InstructionSet.GetIsilFromMethod` and `GetParameterOperandsFromMethod`.
  2. `new ISILControlFlowGraph` → `StackAnalyzer.Analyze` → `DominatorInfo` → `SsaForm.Build` → `LocalVariables.CreateAll` → `FlagConditionRecovery` → `DeadCodeEliminator`.
  3. `MetadataResolver.ResolveAll` (direct calls through `MethodsByAddress`, key functions, `ThrowHelperRecovery`, `GetLiteralByAddress`/`GetTypeGlobalByAddress`/`GetMethodGlobalByAddress`, `k__BackingField` getter) → `KeyFunctionRecovery` (object_new → `Newobj`, write barrier → `Nop`) → `DeadCodeEliminator`.
  4. `MetadataInitGuardRemover` → `InjectedCheckRemover` (null and bounds checks) → `InterfaceDispatchRecovery`.
  5. `LocalVariables.ResolveTypesAndFields`: a fixpoint, max `MaxTypePropagationLoopCount = 5000`, that throws `DecompilerException` if it does not settle. Inside the loop: `ResolveCallsViaMethodInfo`, `ResolveAmbiguousCalls`, `ResolveVirtualCalls`, `ResolveFieldOffsets`, `RgctxResolver.Run`.
  6. `DelegateInvokeRecovery` → `BooleanFlagSimplifier` → `DeadCodeEliminator` → `SsaSimplifier` → `SsaForm.Remove` → `CopyCoalescer` → `Simplifier.Simplify` → `FloatLiteralRecovery` → `ArrayRecovery` → `LocalVariables.TypeAddressedLocals` → `EqualityBranchInverter` → `CallArgumentTrimmer` → `DeadCodeEliminator` → `LocalVariables.RemoveUnused`.
  - `StackAnalyzer.MaxBlockVisitCount = 500000`. Every pass is public and static, so they can be run selectively.
- **ISIL model** (`Cpp2IL.Core.ISIL`):
  - `Instruction`: `Index`, `OpCode`, `Operands` (`OperandList`), `Destination`, `Sources`, `IsCall`, `IsAssignment`, `IsFallThrough`, `SetOperand(s)`, `AddOperands`, `RemoveOperandAt`, `IsStructurallyEqualTo`.
  - `OpCode` (34 values): Invalid, NotImplemented, Interrupt, Nop, Move, Phi, Call, CallVoid, IndirectCall, Return, Jump, IndirectJump, ConditionalJump, ShiftStack, Add, Subtract, Multiply, Divide, ShiftLeft, ShiftRight, And, Or, Xor, Not, Negate, CheckEqual, CheckGreater, CheckLess, CheckNotEqual, CheckGreaterOrEqual, CheckLessOrEqual, Newobj, NewArr, Throw.
  - **Not representable:** remainder, unsigned or signed variants, conversions, box/unbox/cast, switch, exception handling.
  - Operand types: `Register`, `Immediate` (`Value`/`UnsignedValue`), `FloatLiteral`, `DoubleLiteral`, `StringLiteral`, `StackOffset`, `MemoryOperand` (`Base`, `Index`, `Addend`, `Scale`), `LocalVariable` (`Name`, `Register`, `Type`, `IsThis`, `IsReturn`, `IsMethodInfo`), `FieldReference` (`Field`, `Local`, `Offset`), `ArrayAccess`, `ArrayLength`, `AddressOf`. Contexts can also appear as operands (`MethodAnalysisContext`, `TypeAnalysisContext`, `RuntimeMethodInfoAnalysisContext`), as can `Block` and `Instruction` as branch targets.
- **Graphs** (`Cpp2IL.Core.Graphs`):
  - `ISILControlFlowGraph`: `EntryBlock`, `ExitBlock`, `Blocks`, `Instructions`, `RemoveUnreachableBlocks()`, `RemoveNops()`, `RemoveEmptyBlocks()`, `BuildUseDefLists()`, `MergeCallBlocks()`, `FindBlockByInstruction()`.
  - `Block`: `Predecessors`, `Successors`, `Use`, `Def`, `Instructions`, `BlockType` (OneWay, TwoWay, NWay, Call, TailCall, Return, Fall, Unknown, Interrupt, Entry, Exit).
  - `DominatorInfo`: `Dominators`, `ImmediateDominators`, `PostDominators`, `DominanceFrontier`, `Dominates()`.
  - After `Analyze()`, the **CFG is authoritative**; `IlGenerator` reads `ControlFlowGraph.Blocks`.
- **Addresses and metadata usages:**
  - `ApplicationAnalysisContext`: `MethodsByAddress` (`Dictionary<ulong, List<MethodAnalysisContext>>`, where more than one entry means ICF/deduplicated code), `ConcreteGenericMethodsByRef`, `ThrowHelperNamesByAddress`, `GetOrCreateKeyFunctionAddresses()`, `LibCpp2IlContext`, `Binary`, `Metadata`, `InstructionSet`, `SystemTypes`, `AllTypes`, `Resolve*` methods, `InjectType`/`InjectAssembly`, `PutExtraData`/`GetExtraData`.
  - `BaseKeyFunctionAddresses` exposes `IsKeyFunctionAddress()` and fields such as `il2cpp_codegen_initialize_runtime_metadata`, `il2cpp_object_new`, `il2cpp_value_box`, `il2cpp_object_unbox`, `il2cpp_vm_object_is_inst`, `il2cpp_raise_exception`, `il2cpp_codegen_write_barrier`, `il2cpp_runtime_class_init_*`, and others.
  - `LibCpp2IlContext`: `GetLiteralByAddress`, `GetLiteralGlobalByAddress`, `GetTypeGlobalByAddress`, `GetRawTypeGlobalByAddress`, `GetFieldGlobalByAddress`, `GetMethodGlobalByAddress`, `GetMethodDefinitionByGlobalAddress`, `GetAnyGlobalByAddress`, `CheckForPost27GlobalAt`, `MethodsByPtr`, `GetManagedMethodImplementationsAtAddress`.
  - `MetadataUsage` has `AsType`, `AsMethod`, `AsField`, `AsLiteral` and `AsGenericMethodRef`; `MetadataUsageType` is TypeInfo, Type, MethodDef, FieldInfo, StringLiteral, MethodRef or FieldRva.
  - `Il2CppMethodDefinition`: `MethodPointer`, `Rva`, `MethodOffsetInFile`, `slot`.
  - `Il2CppBinary`: `GetRva`, `MapVirtualAddressToRaw`, `IsExportedFunction`, `GetExportedFunctions`, `GetEntirePrimaryExecutableSection`.
  - `Cpp2IlInstructionSet.PrintAssembly(method)` returns disassembly text.
- **Mapping to AsmResolver:** each context carries `GetExtraData<MethodDefinition>("AsmResolverMethod")`, and likewise `"AsmResolverType"`, `"AsmResolverField"`, `"AsmResolverAssembly"`. `ToMethodDescriptor`, `ToTypeSignature` and `ToFieldDescriptor` live in `Cpp2IL.Core.Utils.AsmResolver`.
- **Processing layers** (`Cpp2IlProcessingLayer`: `Name`, `Id`, `PreProcess`, `Process(appContext, progress)`):
  - `AttributeAnalysisProcessingLayer`.
  - `AttributeInjectorProcessingLayer`: `Cpp2ILInjected.AddressAttribute(RVA, Offset, Length)`, `TokenAttribute`, `FieldOffsetAttribute`.
  - **`CallAnalysisProcessingLayer`**: uses raw ISIL to inject `Cpp2ILInjected.CallAnalysis.{Calls, CalledBy, CallerCount, CallsUnknownMethods, CallsDeduplicatedMethods, DeduplicatedMethod, ContainsInvalidInstructions, ContainsUnimplementedInstructions, CallAnalysisNotSupported}`.
  - **`NativeMethodDetectionProcessingLayer`**: injects `mscorlib Cpp2ILInjected.CppNativeMethods` with a `NativeMethodAnalysisContext` for every unmapped call target.
  - **`StableRenamingProcessingLayer`**: Unhollower-style `OverrideName`; it absorbs `DeobfuscationMapProcessingLayer`.
  - `DeobfuscationMapProcessingLayer`: needs the `deobf-map-path` extra data; accepts a file or http(s) URL, optionally gzip-compressed.
- **Output formats** (`Cpp2IlOutputFormat.DoOutput(ctx, root)`; `AsmResolverDllOutputFormat` exposes `virtual BuildAssemblies`, **`protected abstract FillMethodBody(MethodDefinition, MethodAnalysisContext)`**, `protected virtual FillMethodBodies(AssemblyAnalysisContext)`, and `protected TotalMethodCount`/`SuccessfulMethodCount`):
  - `AsmResolverDllOutputFormatDefault` (`dll_default`).
  - `…Empty` (`dll_empty`, invalid for non-void methods).
  - `…ThrowNull` (`dll_throw_null`).
  - **`…IlRecovery`** (`dll_il_recovery`).
  - `IsilDumpOutputFormat` (`isil` → `IsilDump/<asm>/<ns>/<Type>.txt`, containing disassembly and post-analysis ISIL).
  - `DiffableCsOutputFormat` (`diffable-cs`).
  - `WasmMappingOutputFormat` and `WasmNameSectionOutputFormat`.
- **`AsmResolverDllOutputFormatIlRecovery.FillMethodBody`:**
  - Modules named `UnityEngine.*`, `Unity.*`, `System.*`, `System` or `mscorlib*` get the minimal implementation. This matches the exclusion list in the Premium docs.
  - Otherwise it runs `Analyze()`. Empty ISIL gives the minimal implementation; non-empty ISIL goes to `IlGenerator.GenerateIl`.
  - On an exception the body becomes `throw new Exception(msg)`. A `DecompilerException` logs "Skipping"; anything else logs "Decompiling … failed".
  - It always calls `ReleaseAnalysisData()`. Its counters are non-atomic under `ExecuteParallel`.
- **`IlGenerator.GenerateIl` semantics:** best effort and **not safe**.
  - Unknown operands, unresolved calls ("Method not found @…"), `IndirectCall`/`IndirectJump`, `Phi`, `ShiftStack` and unmanaged memory loads become `ldstr` + `Console.WriteLine` placeholders, with `ldnull` or `ldc.i4.0; conv.i` as fill-in values.
  - Missing arguments are filled with defaults.
  - **Every call is emitted as `call`, never `callvirt`.**
  - A non-void return with no operand becomes `ldnull`.
  - Locals with an unknown type become `object`.
  - `ComputeMaxStackOnBuild = false`.
  - `AnalysisWarnings` are appended as dead `Console.WriteLine` calls after the body.
- **Which instruction sets produce ISIL:**
  - `X86InstructionSet`: yes, but its calling-convention model is x64-only.
  - `NewArmV8InstructionSet`: yes. It uses Disarm and a `[ThreadStatic]` ADRP cache.
  - `Arm64InstructionSet` (the one AssetRipper registers), `ArmV7InstructionSet` and `WasmInstructionSet`: **no**, they return an empty list.
  - `InstructionSetRegistry.RegisterInstructionSet` uses `Dictionary.Add`, so a set cannot be re-registered once the static constructor has run.
- **Version-specific constants:** `MetadataResolver.ResolveVirtualCalls` hard-codes the `Il2CppClass` vtable offset at **312 (64-bit) / 192 (32-bit)** with a 2×pointer stride. On Unity versions with a different layout, a wrong slot is resolved without any error.

## 13. Feasibility of real IL2CPP method-body recovery

**Verdict.** Real recovery is technically available today with the referenced Cpp2IL 1.0.9 and needs no new disassembler or lifter. It works only on x86-64, unless ARM64 is switched to `NewArmV8InstructionSet`, and only as a **strict accept-list** layer on top of `Analyze()`.

The stock `IlGenerator` path (`AsmResolverDllOutputFormatIlRecovery`) is not "safe". It produces plausible-looking but wrong or diagnostic-laden bodies, and failed methods throw at runtime. It would suit a re-enabled "Level 4 (unsafe)". For comparison, the Premium docs report 10-20 % of methods on x86 for Premium's own engine.

A "safe" Level 3 should run `Analyze()`, check the post-pass CFG against a whitelist of shapes, emit IL with its own minimal emitter (or validate `IlGenerator` output), and otherwise keep `ReplaceMethodBodyWithMinimalImplementation()`.

The general precondition for every tier below: `AnalysisWarnings` is empty, no `Invalid`/`NotImplemented`/`Indirect*`/`Phi`/`ShiftStack` opcodes remain, no `MemoryOperand` or `Register` remains, every local is typed, and every call target is a single entry in `MethodsByAddress`.

| Confidence | Shape (single straight-line block unless stated) | ISIL evidence → IL |
|---|---|---|
| **High** | Empty void method | `[Return]` → `ret` (same as the stub, but now "verified"). |
| **High** | Constant return: int, long, bool, char, enum, float, double, string, null | `Move(ret, Immediate/FloatLiteral/DoubleLiteral/StringLiteral)` + `Return`. Type-check against `ReturnType`. |
| **High** | `this` field getter / setter, including non-auto properties | `Return(FieldReference{Local.IsThis})`, or `Move(FieldReference, param)` + `Return` (write barrier already turned into `Nop`). Field must belong to the declaring type's hierarchy. |
| **High/Med** | Static field get/set | `FieldReference` with a static field after `MetadataInitGuardRemover`. Reject if any class-init call remains. |
| **Medium** | Parameter passthrough and simple signed integer arithmetic or comparisons | Typed `LocalVariable`s, `Add`/`Subtract`/`Check*`. Reject when signedness is ambiguous (unsigned types, `%`, shifts). |
| **Medium** | Forwarding call: `return Target(args)` / `Target(args);` | Target non-virtual (static, or sealed/final), args are params, `this` or constants. Emit `callvirt` for instance calls on reference types. Check accessibility, because C++ inlining can expose another type's private members. |
| **Medium** | `new T(args)` | `Newobj` from `KeyFunctionRecovery`, plus a constructor-call match. |
| **Medium/Low** | 2-3 block if/else or ternary on typed bools or ints | `ConditionalJump` after `EqualityBranchInverter`/`FlagConditionRecovery`. |
| **Low** | Virtual or interface calls | Depend on version-specific vtable offsets. `IlGenerator` emits `call`. |

**Out of reach** (reject and keep the stub):

- try/catch/finally, `using`, `lock` and `foreach` with Dispose: ISIL has no exception handling.
- `switch` and jump tables (`IndirectJump`), which also rules out iterator, coroutine and async `MoveNext`.
- Box/unbox, `is`/`as`/casts and `typeof`: these are key functions that are never lowered to IL.
- Remainder, unsigned arithmetic and conversions: no opcode exists.
- Struct by-value copies, hidden return buffers and SIMD moves.
- Pointer and unsafe code.
- Shared generic or RGCTX-heavy code, and generic definitions with pointer 0.
- Closures and LINQ beyond `DelegateInvokeRecovery`.
- Methods over 18000 bytes.
- Calls into ICF-folded methods.
- **All ARM64, ARMv7 and WASM games** under the current registration, and x86-32 (no stack calling-convention model).

**Validation plan:** build the same Unity project once with Mono and once with IL2CPP x64. The Mono IL is ground truth for each method. Diff the recovered bodies against it to measure precision, aiming for ≥ 99 % on the accept-list.

## 14. Exact extension points

1. **`IL2CppManager.RecoveryOutputFormat` / `RecoveryProcessingLayers`** (`IL2CppManager.cs:43,45`, consumed at `:98-100,112-114`).
   - Assign them before `GameStructure.Load`, for example in a static initializer or a custom `ExportHandler` constructor. Alternatively, change the null fallback at `:113` to an in-repo format.
   - `MethodOverrideNameFixer` is `internal`. Reuse it through `[.. IL2CppManager.DefaultProcessingLayers]`.
2. **Subclass `AsmResolverDllOutputFormatDefault`** (or `AsmResolverDllOutputFormat`) and override `FillMethodBody`, plus `FillMethodBodies` for skip lists and statistics. Then:
   - call `methodContext.Analyze()`;
   - inspect `ControlFlowGraph`, `AnalysisWarnings` and `ParameterLocals`;
   - emit the IL, or call `methodDefinition.ReplaceMethodBodyWithMinimalImplementation()` (AssetRipper.CIL) as the fallback;
   - finish with `ReleaseAnalysisData()`.
3. **Alternative post-import hook:** a new `IAssetProcessor` in `ExportHandler.GetProcessors()` (`ExportHandler.cs:58-80`), placed before `NullRefReturnProcessor` (`:69`). It would use the still-alive `Cpp2IlApi.CurrentAppContext` and `GetExtraData<MethodDefinition>("AsmResolverMethod")`, then call `manager.ClearStreamCache()`.
4. **`NullRefReturnProcessor.cs:24-27`:** at Level 3, skip only methods that were actually recovered; for example, still patch bodies that match the `ldc.i4.0; conv.u; ret` stub.
5. **ARM64:** set `useNewArm64` in `IL2CppManager.cs:22-30`. This is static and affects every level. It was previously reverted, so it needs re-validation on large ARM64 games.
6. **UI and enum:** `ScriptContentLevel.cs:17-24` (optionally restore Level 4 and map it to the stock `IlRecovery`), `ScriptContentLevelDropDownSetting.cs:25-27`, and `Localizations/en_US.json:200-203`.
7. **ILSpy feedback loop:** in `ScriptDecompiler.cs:50-60`, read `WholeProjectDecompiler.Errors` and either log them or re-stub the failing methods and re-decompile.
8. **Tunables and debugging:**
   - `MethodAnalysisContext.MaxMethodSizeBytes`, `StackAnalyzer.MaxBlockVisitCount`, `LocalVariables.MaxTypePropagationLoopCount`.
   - `new IsilDumpOutputFormat().DoOutput(Cpp2IlApi.CurrentAppContext, AuxiliaryFilesPath)` as an optional debug `IPostExporter`. It runs `Analyze()` on every method, so it is expensive.
   - The GUI preview (`AssetAPI.cs:485`) could show per-type ILSpy output for checking recovered bodies.
