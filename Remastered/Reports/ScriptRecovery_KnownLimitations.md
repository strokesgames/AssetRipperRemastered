# Script Recovery: Known Limitations

This covers the limitations of the three script recovery features as delivered: Script Content Level 3, Just Make It Compile and Restore Package Script References. It also lists problems found during validation that are outside these features. Those are documented here, not fixed, except the two in decompiled multiplayer code, which the decompiler now rewrites.

## Script Content Level 3

| Limitation | Why | Effect |
|---|---|---|
| Native method recovery only on 64-bit x86 builds (Windows, Linux, macOS Intel, Android x86_64) | Cpp2IL 1.0.9 only lifts x86-64 code reliably. Its ARM64 (as registered by AssetRipper), ARMv7 and WASM instruction sets produce no analysis, and 32-bit x86 has no calling-convention model. | On ARM, WebGL and 32-bit games, Level 3 rebuilds compiler-generated members exactly and stubs every other method. The report states the reason. |
| Only straight-line method shapes are recovered | Branches, loops, `switch`, exception handling, general calls, struct copies and static fields cannot be verified from Cpp2IL's analysis. Its own IL generator emits wrong bodies for these, as the test corpus shows. | Most gameplay methods are stubs. Recovered bodies are the simple ones: properties, field stores and increments, constants, constructors with field initializers, empty callbacks and base calls. |
| No Medium or Low confidence output | The rule "never invent semantics" | Methods that could only be guessed are stubs, with the reason in the report |
| Parameters are used only when they arrive in a register that the calling convention determines simply | Cpp2IL's register assignment is wrong for struct parameters on non-Windows platforms and for stack parameters, so each register is checked | Methods that use a parameter after a struct parameter (Android, Linux, macOS), a parameter passed on the stack, or that return a struct are stubs |
| Methods with a call cannot read fields | The analysis can move a field read across the call | Such methods are stubs |
| Generic code and struct instance methods are not analyzed | Generic sharing and unboxed `this` change field offsets, so field resolution cannot be trusted | Stubs |
| Static constructors keep stubs at Level 3 | Static field stores go through the class's static field block, which the analysis does not resolve. The lambda-cache initializer is the exception (exact pattern). | Static initial values are the type defaults |
| No compiler-based compile validation inside AssetRipper | No C# compiler is part of AssetRipper; adding one was out of scope | Decompiler errors are reported, and compile validation is done by importing the export in Unity (validation matrix) |
| No name recovery beyond metadata | IL2CPP metadata keeps the original names unless the game is obfuscated, and inferring names would be a guess | Obfuscated names stay obfuscated |
| Behavioral validation uses ground-truth IL from a Mono build of the same project | Real games have no ground truth | Corpus methods are verified identical; real games are verified for stability and serialization only |
| With Just Make It Compile, recovered bodies are shelled too | By design, recovered method implementations are not exported while this option is enabled | Level 3 then contributes types, signatures and the report |
| Level 3 does not change Mono games | Mono builds contain the original IL | Same output as Level 2, plus the report and serialization check |

## Just Make It Compile

| Limitation | Effect |
|---|---|
| Game logic is removed by design | Every game method is a safe default: no-op, default value, `yield break` or a completed task |
| Static constructors are removed | Static fields start at their type defaults. Removing them prevents arbitrary code from running when the editor loads the assembly. |
| Precompiled third-party libraries are kept as DLLs in Hybrid mode, and only shelled in Decompiled mode | DLLs already compile. Shelling them in Hybrid mode would only remove their behavior. |
| In Decompiled mode, Unity packages that are not restored are exported as the game's compiled DLL, not as source | Decompiled package code often does not compile, and a shell would be a fake copy of the package. For IL2CPP games, the DLL's method bodies are stubs, as in Hybrid mode. |
| UnityEvent targets missing from the game's types get stub methods only for the static modes (Void, Int, Float, String, Bool, Object) | A dynamic-argument event whose target method does not exist is reported, not stubbed |
| Editor scripts do not exist in builds | Nothing can be placed in `Editor` folders. Editor-only code that the game needs must be rewritten by hand. |
| Unity's final validation | Validated by first import on four Unity versions with the test corpus and real games. Other Unity features, such as native plugins or burst-compiled jobs, may need manual work. |
| Only Netcode for GameObjects' IL post-processor output is removed from shells | Other weavers' generated members are kept. Mirror's compiled in Shift At Midnight. |
| A game type named like an engine type that the game's build lacks but the editor has is ambiguous | Among Us: `Rewired.Internal.GUIText` against the editor's obsolete `UnityEngine.GUIText`, 1 error. It happens without the settings too. Fully qualifying all names in shells avoids it, but the decompiler's fully qualified mode drops the namespace of `StructLayout` and `FieldOffset` (1,195 errors in the same game), so it is not used. |

## Restore Package Script References

| Limitation | Effect |
|---|---|
| A package can only be restored if a version with all of the game's used scripts is known: in the embedded index (83 packages, 683 versions, 70,844 scripts, plus the package manifests of 15 editor releases), the local Package Manager cache, or an installed editor | Unknown packages, and packages whose used scripts are in none of the known versions, are exported as before and listed with the unresolved scripts |
| Packages that are neither in the catalog nor in the index are not recognized, for example Unity 6's `com.unity.multiplayer.center` | Their assemblies are exported as before. In Decompiled mode with Just Make It Compile, that is the game's compiled DLL. |
| Builds keep MonoScripts of assemblies that Unity leaves out of the player, such as `UnityEngine.TestRunner` | Nothing is exported for them. Their package is installed only as a dependency of a restored package, for example the Test Framework for Cinemachine 2.x. |
| Scripts in precompiled DLLs inside packages (for example parts of `com.unity.analytics`) are not indexed | Such packages are only restored when the game uses none of those scripts |
| A third-party library that a package lets projects leave out, such as `com.unity.services.wire`'s `websocket-sharp`, does not identify the package | The game's copy is always exported. If the package is restored for its other assemblies, the project has two copies; defining `WIRE_EXCLUDE_WEBSOCKETSHARP` leaves out the package's |
| Version detection is often inferred | Exact evidence exists only when the assembly declares its version, or the game's editor bundles the package. "Matched" means the script fingerprint singles out one version. Otherwise the editor's recommended version is used. Script GUIDs are stable across versions of the same package, so references still resolve, but a game using newer package APIs could need the newer version. |
| Restored packages compile from source next to the game's precompiled DLLs, which Unity references from every assembly | A type in a DLL's global namespace can hide a type the package uses. Shift At Midnight: a global `Box` hides UI Toolkit's `Box` in VFX Graph's editor code, 3 errors. |
| Third-party Asset Store packages are classified (known third-party) but not restored | There is no registry to restore them from. Their assemblies are exported as before. |
| The Package Manager must be able to resolve the restored packages on first open | Online, or with the packages in the local cache |
| Version floors come only from the restored packages' own dependencies | A dependency on a package the game does not use is left to the Package Manager |

## Decompiled multiplayer code

The IL post-processors of Netcode for GameObjects and Mirror add code that IL allows and C# does not. Two decompiler transforms rewrite it in every script export mode that decompiles, without a setting, and only where the compiler would otherwise reject the code. Measured with Roslyn against each game's own DLLs, Hybrid mode, both script recovery settings off, not imported in Unity:

| Error | Cause | Rewrite | Lethal Company | Shift At Midnight Demo |
|---|---|---|---|---|
| CS0507 | The post-processors add overrides that copy the base member's attributes: `protected internal override` of a member in another assembly (Netcode), `public override` of a `protected` member (Mirror) | `OverrideAccessibilityTransform` declares the override with the accessibility C# requires | 49 to 0 | 16 to 0 |
| CS1540 | Netcode adds a static `__rpc_handler_*` method for every RPC, which sets the protected field `__rpc_exec_stage` through its `NetworkBehaviour target` parameter. The compiler only checks method bodies once the declarations compile, so these errors were hidden behind the CS0507 errors. | `ProtectedAccessTransform` casts the receiver to the enclosing class: `((Landmine)target).__rpc_exec_stage = __RpcExecStage.Execute;` | 1,682 to 0 | 0 to 0 |

With both, Lethal Company's decompiled Assembly-CSharp (385 files) and Assembly-CSharp-firstpass (290 files) compile with 0 errors, and Shift At Midnight's Assembly-CSharp (498 files) still does.

The cast follows the compiler's rules for protected access: it is added for fields, properties (only for the accessor the access uses), indexers, methods (called or converted to a delegate, as in `return target.Touch;`) and events that are `protected`, `protected internal` in an assembly that does not grant the game internal access, or `private protected` in one that does, when the receiver's type is a base class of the enclosing class. It is left out, and the access keeps its CS1540, when the receiver cannot be an instance of the enclosing class (an object of a sibling class, or of another instantiation of a generic base class such as a `G<string>` in a class that derives from `G<int>`; the decompiler casts both to the declaring class), when a class between the two declares a member with the same name, which the cast would bind to instead, and when a type parameter of the method has the name of a type parameter of the class, so the cast could not name the class. When the decompiler has already cast the receiver, the new cast wraps that cast instead of replacing it, because the decompiler also writes a call of a conversion operator as a cast. A sweep that decompiled all 717 non-engine assemblies of nine Mono games (Lethal Company, Shift At Midnight Demo, Content Warning, Gorilla Tag, Scam With Your Friends, Dictators, Hollow Knight: Silksong, MR DONALD Demo and People Playground) with and without the transform changed only Lethal Company's Assembly-CSharp, in exactly those 1,682 lines.

| Limitation | Effect |
|---|---|
| Only accesses in static members are rewritten | A protected member accessed through a base-class reference in an instance member still fails with CS1540. Lethal Company and Shift At Midnight have none. |
| The cast assumes the receiver is an instance of the enclosing class | Netcode only calls a handler with an instance of the class that declares it, and the handler casts the receiver to that class to call the RPC anyway, so the behavior is the same. For any other object both versions throw `InvalidCastException`, but the decompiled one throws at the first access, before it sets `__rpc_exec_stage`. A null receiver throws `NullReferenceException` at the same access in both. |
| Just Make It Compile does not rely on the rewrite | It removes Netcode's post-processor members, because Unity runs the post-processor again on the game's code when Netcode is a package. |

## Problems found outside these features (documented, not fixed)

| Problem | Where seen | Effect |
|---|---|---|
| Scene root object order is not preserved | All exports for Unity 2021.3 (64 of 86 roots in place). Unity 2022+ does not serialize root order. | Hierarchy order differs, content is the same |
| A dynamic TMP font asset's atlas texture reference does not resolve in IL2CPP exports | Corpus `LiberationSans SDF` copy referenced by `TMPBadge` | The asset reference shows as missing, and TMP disables that one world-space text when the scene loads |
| Folder loading ignores APK files | Headless and GUI "Load Folder" with a folder containing only an APK | Nothing is loaded. Opening the APK as a file works. |
| Editor-only renderer settings (`m_StitchLightmapSeams`, `m_PreserveUVs`) and transform hints are not in builds | Every export | Defaults are used. Expected for builds. |
| Decompiled mode emits package source that does not compile | Corpus, Unity 2022.3, Decompiled mode without the new settings: the Input System's `InputActionRebindingExtensions.cs` (CS8174, twice) | The project does not compile. With Restore Package Script References the package is restored. With Just Make It Compile it is exported as a DLL. |
| Decompiled mode decompiles IL2CPP's `__Generated` assembly and Unity 6 engine modules missing from AssetRipper's reference table, such as `UnityEngine.UnityConsentModule` | IL2CPP and Unity 6 Decompiled exports | CS0106 (`abstract` struct) and CS8773 (parameterless struct constructor) errors. When one of the new settings is on, these are treated as the engine assemblies they are and are not exported. |
| The Debug build stops on a `Debug.Assert` in sprite processing | Shift At Midnight Demo | `SpriteProcessor` assigns a sprite's main asset twice. The Release build ignores the assertion and exports normally. |
| The game's IL2CPP metadata is encrypted | Animal Company (ships EasyAntiCheat; `global-metadata.dat` does not start with IL2CPP's signature, and Cpp2IL reports a failed magic number check) | No scripts are loaded ("Unknown" backend). The log explains it in one warning after Cpp2IL's exception ("IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with ... instead of IL2CPP's signature AF 1B B1 FA"), and the script recovery report and the MCP `AssembliesUnreadable` finding name the same cause. Unencrypted Unity 6000.3 IL2CPP builds read fine. Its PlayerSettings is read with the corrected Unity 6 layout described in [Unity6PlayerSettings.md](Unity6PlayerSettings.md). Package restoration still works from the MonoScripts. |
| Asset GUIDs and `timeCreated` stamps differ between two exports of the same game | `AssetExportCollection` uses `UnityGuid.NewGuid()` | Exports are not byte-identical. Scripts, the manifest and the recovery report are. |

### Why IL2CPP scripts did not load

When an IL2CPP game ends up with no scripts, `Il2CppMetadataInspector` (in `AssetRipper.Import`) reads the header and the length of `global-metadata.dat` and logs one warning with the cause, followed by what it means: script code and most MonoBehaviour data are not recovered, and every other asset exports normally. The load itself is unchanged. Nothing is inspected when script import is off (`ScriptContentLevel: Level0`) or the game is a Mono or CoreCLR game, and the script recovery report and the MCP finding follow the same rule. The causes it names:

| Cause | How it is recognized |
|---|---|
| Missing | The IL2CPP binary (`GameAssembly.dll`, `libil2cpp.so`) is there, but the metadata file is not. Such a game is not treated as IL2CPP, so this warning is the only sign of it. |
| Could not be read | The file exists but cannot be opened. |
| Encrypted or obfuscated | The file does not start with IL2CPP's signature `AF 1B B1 FA`. The warning shows the four bytes found instead. |
| Unsupported version | The signature is right, but the version is outside the versions Cpp2IL reads (23 to 108, and 112). |
| Truncated | The file is shorter than its header, or than the end of the last section its header describes (pairs of offset and size before version 38, triples of offset, size and count from version 38). |
| Damaged or modified | The header size does not fit the version's layout, or a section has a negative offset or size. |

A header that passes these checks is not blamed, so nothing is logged when the failure lies elsewhere, such as an encrypted binary or metadata whose contents, not its header, were changed. On the corpus (2021.3, 2022.3, 6000.0 at version 31 and 6000.3 at version 39) and on two Steam IL2CPP games, every metadata file reads as complete, and the same files cut by one byte read as truncated.
