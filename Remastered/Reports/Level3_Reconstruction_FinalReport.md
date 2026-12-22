# Script Content Level 3: Final Report

Design details are in `Level3_Reconstruction_Architecture.md`, and the state before this work is in `Level3_CurrentArchitecture.md` and `ScriptRecovery_Baseline.md`. Limitations are in `ScriptRecovery_KnownLimitations.md`, and every validation run is in `ScriptRecovery_ValidationMatrix.md`.

## Before and after

| | Before | After |
|---|---|---|
| Method bodies | None recovered. In the open-source build, Level 3 was Level 2: the hooks that the closed Premium build fills (`RecoveryProcessingLayers`, `RecoveryOutputFormat`) were never set. | Recovered where the result can be verified. Every other method is a safe stub, and the report gives the reason. |
| By-ref returns | Level 3 skipped `NullRefReturnProcessor`, so stubs kept `ldc.i4.0; conv.u; ret`, which does not compile before C# 11 | Fixed. At Level 3 only stub-shaped bodies are replaced, so recovered bodies are kept. |
| Compiler-generated members | Stubs | Rebuilt exactly from metadata: auto-property accessors, field-like event accessors, iterator `Reset` and `Current`, the lambda cache's static constructor, anonymous type members |
| Report | None | Confidence, recovered patterns, stub reasons, what is proven about the IL2CPP runtime, refused bodies and a serialization check, in `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` and `.json` |
| Settings text | "Not available in the free edition" | "IL2Cpp method bodies are recovered only where the result can be verified …" |

Level 3 does not change Mono games, because they already contain the original IL. Their export is the same as Level 2, plus the report.

## How a body is recovered

1. **Compiler patterns (Exact).** `CompilerGeneratedBodies` and `Level3OutputFormat` rebuild what the C# compiler generates from metadata alone. An auto-property accessor counts as Exact only if the native body really accesses the backing field.
2. **Proven translation (High), x86-64 only.** The engine in `ScriptRecovery/Level3` translates the machine code of a method to IL, evaluates the IL again and accepts it only if both sides have the same results and the same effects in the same order. It handles methods without branches of their own: assignments, arithmetic, direct calls, `new`, strings, static fields, fields of other objects, delegates and constructors. Methods with an exception handler are refused before anything else is looked at. The architecture document describes the steps.
3. **Native shapes (High), x86-64 only.** `NativeMethodRecovery`, the pattern matcher that was here first, gets the methods that the engine gives up. It reads Cpp2IL's ISIL for methods up to 256 bytes and accepts a few straight-line shapes, which it checks against the machine code with the Iced decoder. The engine reviews every body it finds: a body that does something else than the machine code, or whose method has an exception handler, becomes a stub again.
4. **Everything else is a stub** with the reason recorded. Medium and Low confidence are never emitted: methods that could only be guessed stay stubs.

By design, recovered bodies are replaced with stubs again when Just Make It Compile is on. Compiler-generated accessors are kept exactly.

## Ground-truth validation

The corpus project is built with Mono and with IL2CPP for Android x86-64 for four versions of Unity, and with IL2CPP for Windows for one. The explicit test `Level3Validation` compares every recovered body with the original IL. "Identical" means the same instructions. "Equivalent" means that both bodies are proven to do the same, for example because the native compiler put a small method into its caller. The gate is: no different body, every body that cannot be decided is on a reviewed list, no body that the pattern matcher finds is lost, and the five methods with exception handlers are refused.

| Unity | Build | Before | Recovered now | Exact | High | Identical | Equivalent | Different | Undecided |
|---|---|---|---|---|---|---|---|---|---|
| 2021.3.58f1 | Android | 193 of 519 (37.2 %) | 301 (58.0 %) | 75 | 226 | 286 | 15 | 0 | 0 |
| 2022.3.62f3 | Android | 195 of 523 (37.3 %) | 303 (57.9 %) | 75 | 228 | 288 | 15 | 0 | 0 |
| 2022.3.62f3 | Windows | 181 of 523 (34.6 %) | 281 (53.7 %) | 75 | 206 | 270 | 11 | 0 | 0 |
| 6000.0.79f1 | Android | 195 of 523 (37.3 %) | 302 (57.7 %) | 75 | 227 | 287 | 15 | 0 | 0 |
| 6000.3.1f1 | Android | 177 of 472 (37.5 %) | 254 (53.8 %) | 72 | 182 | 246 | 8 | 0 | 0 |

**1,441 recovered bodies, 0 different, 0 undecided.** "Before" is the pattern matcher alone. All 941 bodies that it recovered are still recovered, with the same instructions. The 6000.3 build was made before the `Level3Torture` script was added to the corpus; the others include it.

Stub reasons (Unity 2022.3, Android): control flow 104, not expressible in IL 21, structure passed by value 19, array access 17, by-reference value 15, generic code 10, exception handler, inaccessible member and virtual call 6 each, compiler-generated member 5, constructor chain 4, unknown native function 3, and four others with 1 each.

### Libraries

A test project has only a few hundred methods. The explicit test `EngineValidation` therefore runs the engine on the class library, the engine modules and the packages of the same builds too, which exports never do, and compares with the stripped assemblies that IL2CPP compiled:

| Build | Methods | Recovered | Identical | Equivalent | Undecided | Different |
|---|---|---|---|---|---|---|
| 2021.3.58f1 Android | 54,876 | 14,354 | 12,839 | 1,398 | 116 | 1 |
| 2022.3.62f3 Android | 57,513 | 15,072 | 13,454 | 1,443 | 174 | 1 |
| 2022.3.62f3 Windows | 57,988 | 13,662 | 12,034 | 1,577 | 50 | 1 |
| 6000.3.1f1 Android | 66,909 | 17,673 | 15,794 | 1,642 | 234 | 3 |

The bodies called different belong to three methods, and all three are right:
- `ConfigurationCollectionAttribute..ctor(Type)` has no call of a base constructor in the stripped library. C# needs one, and the added one does nothing.
- `FontAsset.IsBitmap` and `FontAsset.IsColor` call `Enum.HasFlag`, for which IL2CPP has its own code that compares bits.

"Undecided" means that the comparison lacks a rule, mostly for divisions and bit operations that the compiler wrote in another way, or for an instruction such as `sizeof`. Where the comparison could run both bodies, 60 concrete states showed no difference. Three recovered methods of the Android builds had an exception handler that the compiler removed, because the code in their `try` block cannot fail.

Every body that the engine generated in these builds could be proven.

### Can the checks fail?

Eleven rules were broken on purpose, one at a time. The ordinary unit tests notice ten of them; the eleventh, not using the engine at all, is noticed by `Level3Validation`. That test also notices accepted exception handlers, trusted divisions, a wrong calling convention, an inverted condition, wrong constants and a guessed callee.

### Torture script

`Level3Torture.cs` targets the places where a lifter typically goes wrong. The pattern matcher recovered 14 of its methods and rejected 33. The engine recovers 45 of 48, all of them right, including what had to be rejected before: truncating and converting reads (`Low`, `Lo`, `AsByte`, `AsShort`, `ToInt`, `AsFloat`), narrowing stores, a store that the compiler merged into one wider write (`SetBoth`), a swap, static fields, floating-point constants, shifts, negation and widening. The three that are left use the backing field of an auto-property outside its accessors.

### Compiling the result

The corpus builds for 2022.3.62f3 and 6000.0.79f1 were exported at Level 3 in Decompiled mode, before and after this change, and every script assembly was compiled with the C# compiler of the .NET SDK against the assemblies of the Mono player. There are no new errors: the game's own assemblies compile with 0 errors in both, and the errors in `Newtonsoft.Json` (4) and `Unity.InputSystem.ForUI` (2, only 6000.0) were there before. At first, `Debug.Log` was ambiguous in two files; `StrippedNameTransform` was written for that.

The scripts of two games were compiled as well, against the stripped assemblies of each game. In Among Us, `Assembly-CSharp` (1,589 files), `Hazel`, `QRCoder`, `CsvHelper` and `AmongUsCaching` have exactly the errors they had before. In Among Us 3D, 11 assemblies with 4,860 files have 2 more, both on lines that are right: the stripped reference assembly loses the `in` of a delegate's parameter, which the exported source has.

### ARM64 and other platforms

Neither the engine nor the pattern matcher reads ARM64 code. On the ARM64 corpus build (Unity 2022.3), Level 3 rebuilt the 72 compiler-generated members exactly and stubbed the other 400 methods. The report states that native analysis is unavailable.

## Serialization check

`Level3Processor` reads every game MonoBehaviour with the recovered type, which must consume its serialized data exactly. On the 2022.3 x86-64 corpus build:
- 19 of 19 game MonoBehaviours match their recovered layout;
- 11 script types with serialized data;
- 75 of 75 serialized fields preserved;
- 0 fields in incompatible layouts, 0 renamed, 0 unresolved types.

## Unity import results

See `ScriptRecovery_ValidationMatrix.md`. In the final matrix, every Level 3 export with a new setting imported with 0 compile errors and 0 missing scripts. That covers:
- ARM64 and x86-64 builds;
- Unity 2021.3, 2022.3, 6000.0 and 6000.3;
- Hybrid and Decompiled modes, with and without Just Make It Compile and package restoration.

Game fields were preserved at 1.0, package fields at 0.9998 to 1.0. UnityEvents were 9/9 and AnimationEvents 4/4. Level 3 Hybrid without the new settings also compiles. Level 3 Decompiled without them does not, with 4 to 6 errors, because AssetRipper decompiles IL2CPP's `__Generated` assembly and engine modules. With a new setting on, those are treated as engine assemblies.

### Real games

Methods with a body in the games' own assemblies, at Level 3:

| Game | Methods | Before | Now | Exact | High |
|---|---|---|---|---|---|
| Among Us (Unity 2022.3.44, Windows) | 49,912 | 24.1 % | **35.5 %** | 7,240 | 10,494 (was 4,799) |
| of these, `Assembly-CSharp` | 18,270 | 30.2 % | **48.8 %** | 2,633 | 6,289 (was 2,889) |
| Among Us 3D (Unity 2022.3.62, Windows) | 44,510 | 22.9 % | **32.0 %** | 7,476 | 6,750 (was 2,719) |
| of these, `SG.Airlock` | 10,916 | 21.1 % | **30.9 %** | 1,114 | 2,255 (was 1,191) |

No body from before is lost, and all of them have the same instructions as before.

How far the engine gets, counted over all of these methods including the ones that compiler patterns already cover:

| | Among Us | Among Us 3D |
|---|---|---|
| Methods that are not generic and have native code | 48,099 | 42,124 |
| without an exception handler | 46,536 | 40,304 |
| lifted | 13,408 | 10,271 |
| IL generated | 12,146 | 8,773 |
| proven | 12,142 | 8,769 |

So 91 % and 85 % of the lifted methods end as proven bodies. Most of the others contain code of another method that the native compiler put into them. They would need a member that C# cannot name at that place (966 and 606 methods), or a class initialization that nothing in the body causes (9 and 571). The proof refused four bodies of Among Us: three call `BitConverter.GetBytes`, for which IL2CPP leaves out a static constructor that the metadata says is there, and one computes with single bits in a way for which the checker has no rule. 2 bodies of the pattern matcher in Among Us and 10 in Among Us 3D could not be judged, mostly because of parameters whose structure has an unknown layout. They are kept and listed in the report.

The most common stub reasons in Among Us are control flow (10,173), by-reference values, which includes all methods of structures (8,784), structures passed by value (2,943), ambiguous callees (2,303), generic code (1,792) and exception handlers (1,562).

Real games have no original IL, except where they share a library with a Mono game. Among Us 3D shares some with Gorilla Tag, in other versions. Of 2,218 bodies that the engine generated and that exist in both, 1,690 are identical, 459 equivalent, 56 undecided and 13 different. The machine code of these 13 was read: each does exactly what the recovered body says, and the libraries differ, for example in the value of a constant, or in code that a compile-time option removes.

| Other game | Result |
|---|---|
| Animal Company (Unity 6000.3.12, IL2CPP) | The game's IL2CPP metadata is encrypted (it ships EasyAntiCheat), so Cpp2IL cannot read it, AssetRipper has no scripts, and Level 3 has nothing to recover. Unencrypted 6000.3 IL2CPP builds read fine. |

## Performance

Building the assemblies at Level 3, median of three runs on a 16-thread machine that was busy with other work, without loading assets:

| | Before | With the engine |
|---|---|---|
| Among Us, time | 8.5 s | 23.3 s |
| Among Us, processor time of the whole run | 34 s | 111 s |
| Among Us, largest working set | 1,158 MB | 1,663 MB |
| Among Us 3D, time | 7.1 s | 23.7 s |
| Among Us 3D, processor time of the whole run | 26 s | 93 s |
| Among Us 3D, largest working set | 1,461 MB | 1,876 MB |

The work per method is limited by counters. One method of Among Us and seven of Among Us 3D have more code than the limit; no other limit was reached.

Other steps, measured on the Unity 2022.3 corpus before the engine existed:

| Step | Time |
|---|---|
| Level 3 on ARM64 (compiler patterns only, 119 types) | 0.7 s |
| Just Make It Compile afterwards (3 assemblies, 94 types, 308 methods stubbed) | 63 ms |
| Package resolution (9 packages, 33 scripts) | 161 ms |
| Writing the project, x86-64 Decompiled mode | 3.7 s |

## Determinism and thread safety

- Two exports of the same build produce identical `.cs` files and recovery reports.
- Among Us and Among Us 3D give the same bodies, stub reasons and lists with 2 and with 16 threads. No limit depends on time.
- The accessor and compiler-pattern rebuilds, and the native shape matching, mutate shared AsmResolver modules. They run under a lock on the module.
