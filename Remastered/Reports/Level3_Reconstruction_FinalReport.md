# Script Content Level 3: Final Report

Design details are in `Level3_Reconstruction_Architecture.md`, and the state before this work is in `Level3_CurrentArchitecture.md` and `ScriptRecovery_Baseline.md`. Limitations are in `ScriptRecovery_KnownLimitations.md`, and every validation run is in `ScriptRecovery_ValidationMatrix.md`.

## Before and after

| | Before | After |
|---|---|---|
| Method bodies | None recovered. In the open-source build, Level 3 was Level 2: the hooks that the closed Premium build fills (`RecoveryProcessingLayers`, `RecoveryOutputFormat`) were never set. | Recovered where the result can be verified. Every other method is a safe stub, and the report gives the reason. |
| By-ref returns | Level 3 skipped `NullRefReturnProcessor`, so stubs kept `ldc.i4.0; conv.u; ret`, which does not compile before C# 11 | Fixed. At Level 3 only stub-shaped bodies are replaced, so recovered bodies are kept. |
| Compiler-generated members | Stubs | Rebuilt exactly from metadata: auto-property accessors, field-like event accessors, iterator `Reset` and `Current`, the lambda cache's static constructor, anonymous type members |
| Report | None | Confidence, recovered patterns, stub reasons and a serialization check, in `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` and `.json` |
| Settings text | "Not available in the free edition" | "IL2Cpp method bodies are recovered only where the result can be verified …" |

Level 3 does not change Mono games, because they already contain the original IL. Their export is the same as Level 2, plus the report.

## How a body is recovered

1. **Compiler patterns (Exact).** `CompilerGeneratedBodies` and `Level3OutputFormat` rebuild what the C# compiler generates from metadata alone. An auto-property accessor counts as Exact only if the native body really accesses the backing field.
2. **Native shapes (High), x86-64 only.** `NativeMethodRecovery` reads Cpp2IL's ISIL for methods up to 256 bytes. It accepts only straight-line shapes:
   - empty bodies;
   - returns of a constant, field or parameter;
   - field stores and in-place field arithmetic;
   - base constructor calls, with field initializers before them;
   - a base call followed by field stores.

   Each candidate body is then checked against the machine code with the Iced decoder:
   - only listed mnemonics are allowed;
   - the register holding `this` is tracked;
   - every memory read must match an analyzed field load;
   - the stores must equal the analyzed stores as a multiset of offset and size;
   - RIP-relative writes are rejected.

   The candidate is rejected in any of these cases:
   - a field is both read and written, or written twice;
   - a method with a call reads a field;
   - any value is converted (truncated, widened or sign-changed).

   Parameters are matched by name, because the analysis does not keep their order. The register each value came from must also be where the platform's calling convention puts that parameter. If the new body fails `ComputeMaxStack`, the stub is restored.
3. **Everything else is a stub** with the reason recorded. Medium and Low confidence are never emitted: methods that could only be guessed stay stubs.

By design, recovered bodies are replaced with stubs again when Just Make It Compile is on. Compiler-generated accessors are kept exactly.

## Ground-truth validation

The corpus project is built twice per Unity version: once with Mono and once with IL2CPP for Android x86-64. The explicit test `Level3Validation.RecoveredBodiesMatchTheMonoBuild` compares every recovered IL2CPP body instruction by instruction with the original IL in the Mono build.

| Unity | Exact | High | Stub | Recovered | Different from the Mono IL |
|---|---|---|---|---|---|
| 2021.3.58f1 | 75 | 118 | 326 | 193 of 519 (37 %) | 0 |
| 2022.3.62f3 | 75 | 120 | 328 | 195 of 523 (37 %) | 0 |
| 6000.0.79f1 | 75 | 120 | 328 | 195 of 523 (37 %) | 0 |
| 6000.3.1f1 | 72 | 105 | 295 | 177 of 472 (38 %) | 0 |

**760 recovered bodies, 0 different.** Every recovered method also exists in the Mono build. These figures are from the final code, after the final review's fixes. The 6000.3 figures come from builds made before the `Level3Torture` script was added to the corpus; the other three versions include it.

Recovered by pattern (Unity 2022.3):

| Pattern | Methods | | Pattern | Methods |
|---|---|---|---|---|
| iterator Current | 36 | | field arithmetic | 13 |
| empty body | 24 | | auto-property accessor | 9 |
| base constructor | 23 | | field initializer + base constructor | 9 |
| base constructor + field store | 18 | | field-like event accessor | 8 |
| iterator Reset | 18 | | anonymous type property | 2 |
| field store | 16 | | anonymous type constructor | 1 |
| return | 16 | | base call + field store, lambda cache initializer | 1 each |

The most common stub reasons were:
- control flow (141);
- too large for an accepted shape (71);
- a call (17);
- analysis warnings (14);
- unsupported arithmetic instructions (24 in total).

### Torture script

`Level3Torture.cs` targets the places where a lifter typically goes wrong. In Unity 2021.3 and 2022.3:
- **14 methods were recovered, all identical to the Mono IL:** copies between fields, `long` arithmetic, decrement by a constant, mixed-width stores, stores to the second and third field of a pair, and plain getters.
- **33 methods were rejected:**
  - truncating or converting reads: `Low`, `Lo`, `AsByte`, `AsShort`, `ToInt`, `AsFloat`;
  - narrowing stores: `SetLayer`, `SetSmall`;
  - a store the compiler merged into one wider write (`SetBoth`);
  - a swap, whose read and write order cannot be verified;
  - static fields, floating-point constants, branches, shifts, negation and widening of parameters.

Both reviews found real parameter bugs:
- **The torture build:** before the implementation review's fixes, parameters were mapped by position, but the analysis lists them in another order. They are now matched by name, which the torture test covers.
- **The final review:** Cpp2IL's own register assignment is wrong for struct parameters on Android, Linux and macOS, and for stack parameters. For example, in `Set(Vector3 v, int a, int b)` the value of `b` arrives in the register Cpp2IL calls `a`. Each parameter's register is now checked against the platform's calling convention. The unit test `ParameterRegistersFollowThePlatformCallingConvention` covers both platforms.
- **Call ordering:** the final review also found that a field read could be moved across a base call. Methods with a call can no longer read fields.

### ARM64 and other platforms

Cpp2IL 1.0.9 produces no analysis for ARM64 as AssetRipper registers it. On the ARM64 corpus build (Unity 2022.3), Level 3 rebuilt the 72 compiler-generated members exactly and stubbed the other 400 methods. The report states that native analysis is unavailable.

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

| Game | Result |
|---|---|
| Among Us (Unity 2022.3.44, IL2CPP x86-64) | 57,128 methods in game assemblies: **8,671 Exact and 5,140 High (24 %)**, 43,317 stubs. The export imports with 1 compile error, the same with and without the new settings: an ambiguous `GUIText` name, unrelated to Level 3. |
| Animal Company (Unity 6000.3.12, IL2CPP) | The game's IL2CPP metadata is encrypted (it ships EasyAntiCheat), so Cpp2IL cannot read it, AssetRipper has no scripts, and Level 3 has nothing to recover. Unencrypted 6000.3 IL2CPP builds read fine. |

Real games have no ground truth, so their recovered bodies are verified only by the machine code check.

## Performance

Measured on the Unity 2022.3 corpus:

| Step | Time |
|---|---|
| Level 3 analysis and recovery, x86-64 (120 game types, 523 methods) | 0.9 s |
| Level 3 on ARM64 (compiler patterns only, 119 types) | 0.7 s |
| Just Make It Compile afterwards (3 assemblies, 94 types, 308 methods stubbed) | 63 ms |
| Package resolution (9 packages, 33 scripts) | 161 ms |
| Writing the project, x86-64 Decompiled mode | 3.7 s |

Native recovery is limited to methods up to 256 bytes, and the machine code check reads only those bytes, so the cost grows linearly with the number of small methods.

## Determinism and thread safety

- Two exports of the same build produce identical `.cs` files and recovery reports.
- The accessor and compiler-pattern rebuilds, and the native shape matching, mutate shared AsmResolver modules. They run under a lock on the module.
