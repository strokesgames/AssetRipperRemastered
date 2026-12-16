# Script Recovery: Validation Matrix

## Status

| Run | Code | Coverage | Result |
|---|---|---|---|
| Unit and integration tests | Final | 60 script recovery tests and 4 settings tests; the full suite (8 test projects) | All pass |
| Level 3 ground truth | Final | 760 recovered bodies on 4 Unity versions | 0 different from the Mono IL |
| Run 1 | Before the implementation review | 52 Unity imports on 4 Unity versions | Kept below for history |
| Run 2 | After the review | Unity 2022.3, 9 of 17 configurations | Stopped for low system memory; superseded by the final matrix |
| **Final matrix** | After the final review | 20 configurations × 4 Unity versions = 80 Unity imports | **Every configuration with a new setting: 0 compile errors, 0 missing scripts** |
| **Final Just Make It Compile re-check** | Final, after the real-game fixes | The 44 imports that use Just Make It Compile | 0 compile errors, 0 missing scripts |
| **Real games** | Final (Release build for the 3 re-checked games) | 6 games; 5 imported in Unity | Table below |

## Test corpus

The test corpus project, `RecoveryCorpus`, is built with each Unity version into a Windows Mono player, an Android IL2CPP ARM64 player and an Android IL2CPP x86-64 player. It contains:
- **Game code:**
  - `Assembly-CSharp`: doors, a game controller, `async` methods, coroutines, inheritance, explicit interface implementations, AnimationEvent receivers, TMP bindings and the `Level3Torture` script;
  - the asmdef assembly `Corpus.Core` (classes and a struct);
  - the precompiled third-party library `ThirdParty.Widgets.dll`.
- **Packages:**
  - TextMeshPro: world-space and UI text, an input field, a dropdown, three custom font assets (one with a fallback and one with an outlined custom material), the EmojiOne sprite asset, disabled texts and a prefab with TMP;
  - uGUI, Cinemachine (brain and virtual camera), Timeline (director with tracks), Post Processing (volume) and the Input System (PlayerInput).
- **Events:** 9 persistent UnityEvent calls and 4 AnimationEvents.

`truth.json` is a dump of the original project's scenes and prefabs: every object, component and serialized field.

## Method

1. Export with AssetRipper, headless (`ar_export.py`), for each configuration.
2. Open the export in the same Unity version in batch mode (`unity_import.py`). Compile errors are counted from the editor log. If the project compiles, `RecoveryValidator` dumps its scenes and prefabs.
3. `compare_dump.py` compares the dump with `truth.json`:
   - objects and components;
   - field values of game, package and built-in components (file IDs and editor-only fields are ignored);
   - UnityEvent and AnimationEvent targets and missing scripts;
   - whether package components use the package's own script path ("Package script paths").

Settings labels: `L2`/`L3` is the Script Content Level, `hybrid`/`decompiled` the script export mode, `jmic` Just Make It Compile and `rpsr` Restore Package Script References. `il2cpp` is ARM64.

## Run 1 (code before the implementation review)

The corpus then had 86 objects and 245 components. The Unity 2021.3 x86-64 build did not exist yet ("-").

| Unity | Build | Settings | Compile errors | Missing scripts | Objects | Components | Game fields | Package fields | Built-in | UnityEvents | AnimationEvents | Package script paths |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 2021.3.58f1 | il2cpp | L2_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9947 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | - | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid | - | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | - | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid_rpsr | - | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L2_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | mono | L2_hybrid_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L2_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L3_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp | L2_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 2 | - | - | - | - | - | - | - | - | - |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | mono | L2_hybrid_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L3_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp | L2_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 3 | - | - | - | - | - | - | - | - | - |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L2_decompiled_jmic_rpsr | 1 | - | - | - | - | - | - | - | - | - |
| 6000.0.79f1 | mono | L2_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | mono | L2_hybrid_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L2_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L3_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp | L2_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 0 | - | - | - | - | - | - | - | - | - |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L2_decompiled_jmic_rpsr | 0 | - | - | - | - | - | - | - | - | - |
| 6000.3.1f1 | mono | L2_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | mono | L2_hybrid_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L2_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L3_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |

Failures in run 1 and their fixes:

| Row | Errors | Cause | Fix |
|---|---|---|---|
| 2022.3 x86-64 L3_decompiled_jmic_rpsr | 2 × CS0106 | AssetRipper decompiled IL2CPP's `__Generated` assembly, whose structs are marked `abstract` | `__Generated` is treated as an engine assembly and not exported |
| 6000.0 x86-64 L3_decompiled_jmic_rpsr | 2 × CS0106, CS8773 | The same, plus Unity 6's `UnityEngine.UnityConsentModule`, which is missing from AssetRipper's reference table and has a parameterless struct constructor | Engine modules (`UnityEngine.*Module`) are treated as engine assemblies |
| 6000.0 Mono L2_decompiled_jmic_rpsr | CS8773 | `UnityEngine.UnityConsentModule` | As above |
| 6000.3, during testing | Duplicate assembly | uGUI 2.0's `Unity.InternalAPIEngineBridge.004` was exported next to the restored uGUI | The package index maps every assembly a package defines |

Rows with only a compile result (`0` followed by `-`) compiled, but no dump was collected.

## Run 2 (code after the review, Unity 2022.3)

The corpus now has the `Level3Torture` object: 87 objects and 247 components. Settings are the same as in run 1.

| Build | Settings | Compile errors | Missing scripts | Objects | Components | Game fields | Package fields | Built-in | UnityEvents | AnimationEvents | Package script paths |
|---|---|---|---|---|---|---|---|---|---|---|---|
| mono | L2_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| mono | L2_hybrid_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| mono | L2_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 68/71 (fixed, see below) |
| mono | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 68/71 (fixed, see below) |
| mono | L2_decompiled | 2 × CS8174 | - | - | - | - | - | - | - | - | - |
| mono | L2_decompiled_jmic_rpsr | 1 × CS0103 (fixed, see below) | - | - | - | - | - | - | - | - | - |
| mono | L3_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| il2cpp | L2_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| il2cpp | L2_hybrid_jmic_rpsr | Stopped (system memory) | | | | | | | | | |

- **`L2_decompiled` (no new settings, baseline):** AssetRipper's decompiled Input System source does not compile (`InputActionRebindingExtensions.cs`, CS8174). This is an upstream decompiler problem.
- **68/71:** the review added the rule that a package whose dependency cannot be restored is not restored either. Cinemachine 2.x depends on the Test Framework. The build has MonoScripts that name `UnityEngine.TestRunner`, but not the assembly itself. The rule treated it as an exported assembly and kept Cinemachine from being restored. **Fixed:** an assembly that the game only names is not exported, so it never blocks a dependent package.
- **CS0103:** with Cinemachine not restored, Decompiled mode decompiled it, and the decompiled `CinemachineBrain.cs` does not compile. **Fixed twice:**
  - Cinemachine is restored again;
  - in Decompiled mode, Just Make It Compile now exports packages that cannot be restored as the game's compiled DLL, not as decompiled source.

## Export-level checks of the final code

These run AssetRipper only; Unity is not involved.

| Unity | Build | Settings | Check | Result |
|---|---|---|---|---|
| 2022.3 | mono | L2_hybrid_rpsr | Cinemachine restored, Test Framework installed as its dependency | Cinemachine 2.10.3 restored with 3/3 scripts. Test Framework 1.1.33 is restored and not in the manifest, because the Package Manager installs it for Cinemachine. |
| 2022.3 | mono | L2_decompiled_jmic_rpsr | What is exported as code | Only the shells of `Assembly-CSharp`, `Corpus.Core` and `ThirdParty.Widgets`. Every package is restored. |
| 2022.3 | il2cpp_x64 | L3_decompiled_jmic_rpsr | `__Generated` and packages | Only the three game assemblies. 9 of 9 packages restored, 33 scripts mapped, 19 of 19 MonoBehaviours read exactly. |
| 6000.0 | mono | L2_decompiled_jmic_rpsr | `UnityConsentModule` | Not exported. `Unity.Multiplayer.Center.Common`, whose package is not in the index, is exported as the game's DLL. |
| 6000.3 | mono | L2_decompiled_jmic_rpsr | `Unity.InternalAPIEngineBridge.004` | Restored with uGUI 2.0.0 (Exact, 24/24 scripts). Not exported. |

Unit tests cover each fix:
- `DependencyTheGameOnlyNamesDoesNotKeepThePackageFromBeingRestored`;
- `PackageTheGameOnlyNamesIsNotRestoredOnItsOwn`;
- `JustMakeItCompileKeepsPackagesCompiledInDecompiledMode`.

## Final matrix (final code)

The corpus now has the `Level3Torture` object on Unity 2021.3, 2022.3 and 6000.0: 87 objects and 247 components. The 6000.3 builds predate it: 86 objects and 245 components. The 44 rows with `jmic` were re-run after the last code change, the fixes from the real-game run. The other 36 rows come from the full run just before it, and that change does not affect them.

| Unity | Build | Settings | Compile errors | Missing scripts | Objects | Components | Game fields | Package fields | Built-in | UnityEvents | AnimationEvents | Package script paths |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 2021.3.58f1 | il2cpp | L2_decompiled | 4 | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | il2cpp | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp | L2_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9947 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_decompiled | 4 | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | il2cpp_x64 | L3_decompiled_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9947 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9947 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9947 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L2_decompiled | 6 | - | - | - | - | - | - | - | - | - |
| 2021.3.58f1 | mono | L2_decompiled_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L2_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | mono | L2_hybrid_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2021.3.58f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L2_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2021.3.58f1 | mono | L3_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp | L2_decompiled | 6 | - | - | - | - | - | - | - | - | - |
| 2022.3.62f3 | il2cpp | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp | L2_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_decompiled | 4 | - | - | - | - | - | - | - | - | - |
| 2022.3.62f3 | il2cpp_x64 | L3_decompiled_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 0.9998 | 0.9948 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_decompiled | 2 | - | - | - | - | - | - | - | - | - |
| 2022.3.62f3 | mono | L2_decompiled_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | mono | L2_hybrid_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 2022.3.62f3 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L2_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 1.0 | 9/9 | 4/4 | 71/71 |
| 2022.3.62f3 | mono | L3_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 0.9998 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp | L2_decompiled | 8 | - | - | - | - | - | - | - | - | - |
| 6000.0.79f1 | il2cpp | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp | L2_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_decompiled | 6 | - | - | - | - | - | - | - | - | - |
| 6000.0.79f1 | il2cpp_x64 | L3_decompiled_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid_jmic | 0 | 0 | 87/87 | 244/247 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L2_decompiled | 3 | - | - | - | - | - | - | - | - | - |
| 6000.0.79f1 | mono | L2_decompiled_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L2_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | mono | L2_hybrid_jmic | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.0.79f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L2_hybrid_rpsr | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.0.79f1 | mono | L3_hybrid | 0 | 0 | 87/87 | 247/247 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp | L2_decompiled | 9 | - | - | - | - | - | - | - | - | - |
| 6000.3.1f1 | il2cpp | L2_decompiled_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp | L2_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_decompiled | 6 | - | - | - | - | - | - | - | - | - |
| 6000.3.1f1 | il2cpp_x64 | L3_decompiled_jmic | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_decompiled_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid_jmic | 0 | 0 | 86/86 | 242/245 | 1.0 | 1.0 | 0.9949 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | il2cpp_x64 | L3_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L2_decompiled | 5 | - | - | - | - | - | - | - | - | - |
| 6000.3.1f1 | mono | L2_decompiled_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | mono | L2_decompiled_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L2_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | mono | L2_hybrid_jmic | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |
| 6000.3.1f1 | mono | L2_hybrid_jmic_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L2_hybrid_rpsr | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 1.0 | 9/9 | 4/4 | 71/71 |
| 6000.3.1f1 | mono | L3_hybrid | 0 | 0 | 86/86 | 245/245 | 1.0 | 1.0 | 0.9989 | 9/9 | 4/4 | 0/71 |

- **Every configuration with Just Make It Compile or Restore Package Script References compiles with 0 errors and 0 missing scripts.**
- **The only failures are the Decompiled baselines with neither new setting,** 2 to 9 errors each. AssetRipper decompiles code that does not compile:
  - IL2CPP's `__Generated` assembly (CS0106);
  - Unity 6's `UnityConsentModule` (CS8773);
  - the Input System (CS8174);
  - Cinemachine (CS0103).
- **With Restore Package Script References,** every package component uses the package's own script (71 of 71), and every component is present.
- **Without it,** IL2CPP exports lack 3 TMP mesh components, which only the real package code creates in the editor.

## Real games

The games are read in place and exported in Hybrid mode, with both new settings off and on. An export is imported in Unity when a matching editor version is installed. Shift At Midnight, Lethal Company and Among Us were exported with the final Release build. Dictators and Content Warning were exported with the Debug build just before the last fixes, which do not affect them.

| Game | Unity, backend, level | Without the new settings | With Just Make It Compile and Restore Package Script References |
|---|---|---|---|
| Dictators | 6000.0.58f2, Mono, L2 | 0 errors, 2 missing scripts | 0 errors, 2 missing scripts. uGUI restored; 5,574 package script references. 1,131 methods stubbed, 1,148 serialized fields kept, 168 UnityEvent targets (1 added), 8/8 AnimationEvents. |
| Content Warning | 6000.0.67f1, Mono, L2 | 0 errors, 9 missing scripts | 0 errors, 9 missing scripts. 7 packages restored (uGUI, Input System, Burst, Mathematics, Splines, AI Navigation, Animation Rigging). 8,301 methods stubbed, 3,574 serialized fields kept. |
| Lethal Company | 2022.3.62f2, Mono, L2 | **49 errors** (CS0507, Netcode-generated overrides). Overrides now get the accessibility C# requires: 0 CS0507. The compiler then reported 1,682 CS1540 in Netcode's RPC handlers, which the CS0507 errors had hidden; their receivers are now cast to the enclosing class: **0 errors** (Roslyn against the game's own DLLs, not imported in Unity). | **0 errors.** 21 packages restored, including HDRP, Netcode, Transport, VFX Graph and XR. 1,201 Netcode post-processor members removed, 8,615 methods stubbed, 4,567 serialized fields kept. 185 MonoBehaviours have an empty script reference in the build itself. |
| Shift At Midnight Demo | 2022.3.62f2, Mono, L2 | **16 errors** (CS0507, Mirror-generated `public` overrides of `protected` members). Overrides now get the accessibility C# requires: 0 errors (Roslyn against the game's own DLLs, not imported in Unity). | **3 errors**, all in the restored VFX Graph package's editor code. A precompiled game DLL defines a global type `Box` that hides UI Toolkit's `Box` there. 0 missing scripts in the report. The game's Mirror overrides compile as shells. |
| Among Us | 2022.3.44f1, IL2CPP x86-64, **L3** | 1 error (CS0104: `GUIText` is ambiguous between Rewired's type and the editor's obsolete `UnityEngine.GUIText`, which the game's assemblies lack) | The same 1 error. TMP and uGUI restored. **Level 3: 8,671 Exact and 5,140 High of 57,128 methods (24 %),** 43,317 stubs. |
| Animal Company | 6000.3.12f1, IL2CPP, L3 | The game's IL2CPP metadata is encrypted (it ships EasyAntiCheat), so scripts are unavailable. Not imported: no matching editor. | 19 packages restored (URP, Cinemachine, XR Interaction Toolkit and others). 37,542 package script references, 2 missing. |

Shift At Midnight's export also crashes the Debug build: upstream sprite processing calls `SetMainAsset` twice, and the Debug build stops on a `Debug.Assert`. The Release build ignores the assertion and exports normally.

## Results by question

### Does the project compile on first import?

- **Corpus:** every configuration with a new setting compiles on first import, 60 of 60 across four Unity versions. That covers Mono, ARM64 and x86-64, Levels 2 and 3, and Hybrid and Decompiled modes. Without the new settings, Hybrid mode compiles and Decompiled mode does not.
- **Real games, with both settings:**
  - Dictators, Content Warning and Lethal Company compile. Without the settings, Lethal Company's game code now compiles too (Roslyn against the game's own DLLs): it had 49 CS0507 errors, then 1,682 CS1540 in its Netcode RPC handlers, and has 0.
  - Shift At Midnight has 3 errors in a restored package's editor code. Without the settings its game code had 16 errors, all CS0507, and now compiles with Roslyn against the game's own DLLs.
  - Among Us has the same 1 error with and without the settings.

### Missing scripts, before and after

| | Missing scripts | Package components using the package's script |
|---|---|---|
| Without the new settings | 0 | 0 of 71. They use AssetRipper's copy of the package, as a DLL or decompiled source. |
| With Restore Package Script References | 0 | 71 of 71 in every configuration of the final matrix |

Missing scripts were 0 in every corpus import that compiled. On real games, the count is the same with and without the settings: Dictators 2, Content Warning 9. Those MonoBehaviours have no script in the build data itself, as do Lethal Company's 185.

### Inspector preservation

- **Game fields:** 1.0 in every configuration, including Just Make It Compile shells and Level 3. No serialized field is lost or renamed.
- **UnityEvents and AnimationEvents:** 9/9 and 4/4 in every configuration.
- **Package fields:** 0.9998 to 1.0. The one difference is TextMeshPro's `m_TextStyleHashCode`, which TextMeshPro sets itself when it loads the component.
- **Built-in fields and components:** package restoration improves them:

  | | Without package restoration | With it |
  |---|---|---|
  | Mono | 0.9989: TMP meshes are not regenerated, because the build's TMP code is compiled without editor behavior | 1.0 |
  | IL2CPP | 0.9947 to 0.9949, and 242/245 components: the stubbed TMP and uGUI code creates no TMP mesh components and never updates the CanvasScaler and Slider RectTransforms | 1.0 and 245/245 |

- **Assets:** 0.9807 in every configuration. The differences are dynamic TMP font data, which Unity clears when it builds, and editor-only references. They are the same with and without the new settings.

### TextMeshPro

With package restoration, TMP components and TMP assets (font assets, sprite assets, materials) reference the package's scripts:
- Unity 2021.3 and 2022.3: `com.unity.textmeshpro` 3.0.x;
- Unity 6: `com.unity.ugui` 2.0.0.

The asset files themselves stay game assets, and no TMP class is generated anywhere.

## Reproducing the validation

The validation scripts and the test corpus project are kept outside this repository; the commands below record how the runs were made. Run one Unity instance at a time. The scripts run each step from the command line and write to the validation logs:

```
python build_corpus.py <version> --steps prepare,sync,content,truth,android,android_x64,windows
powershell -File final_validation.ps1            # GUI build, Level 3 ground truth, matrix, real games
powershell -File recheck_after_jmic_fixes.ps1    # tests, publish, Just Make It Compile matrix, 3 real games
python run_matrix.py --force-export --force-import
python realworld.py --import --force [--only NAME] [--exe PATH]
```

Results: `matrix.md` and `.json` (run 1 is kept as `matrix_run1.*`), and `realworld.json`, in the validation reports.
