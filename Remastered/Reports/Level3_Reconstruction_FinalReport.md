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
2. **Proven translation (High), x86-64 and ARM64.** The engine in `ScriptRecovery/Level3` translates the machine code of a method to IL, evaluates the IL again and accepts it only if both sides have the same results and the same effects in the same order. It handles methods without branches of their own: assignments, arithmetic, direct calls, `new`, strings, static fields, fields of other objects, delegates and constructors. Methods with exception handlers get `try` blocks with `catch` and `finally`, which come out as `using`, `lock` and `foreach` where the source had them. The architecture document describes the steps.
3. **Native shapes (High), x86-64 only.** `NativeMethodRecovery`, the pattern matcher that was here first, gets the methods that the engine gives up. It reads Cpp2IL's ISIL for methods up to 256 bytes and accepts a few straight-line shapes, which it checks against the machine code with the Iced decoder. The engine reviews every body it finds, and one that it cannot prove becomes a stub again.
4. **Everything else is a stub** with the reason recorded. Medium and Low confidence are never emitted: methods that could only be guessed stay stubs.

By design, recovered bodies are replaced with stubs again when Just Make It Compile is on. Compiler-generated accessors are kept exactly.

## Ground-truth validation

The corpus project is built with Mono and with IL2CPP for Android x86-64 for four versions of Unity, and with IL2CPP for Windows for one. The explicit test `Level3Validation` compares every recovered body with the original IL. "Identical" means the same instructions. "Equivalent" means that both bodies are proven to do the same, for example because the native compiler put a small method into its caller. The gate is: no different body, every body that cannot be decided is on a reviewed list, no body that the pattern matcher finds is lost, and a body whose original has an exception handler has one too.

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
| 2021.3.58f1 Android | 54,876 | 14,352 | 12,839 | 1,399 | 113 | 1 |
| 2022.3.62f3 Android | 57,513 | 15,070 | 13,454 | 1,444 | 171 | 1 |
| 2022.3.62f3 Windows | 57,988 | 13,660 | 12,034 | 1,578 | 47 | 1 |
| 6000.0.79f1 Android | 63,315 | 16,515 | 14,748 | 1,543 | 222 | 2 |
| 6000.3.1f1 Android | 66,909 | 17,671 | 15,794 | 1,643 | 231 | 3 |

The bodies called different belong to three methods, and all three are right:
- `ConfigurationCollectionAttribute..ctor(Type)` has no call of a base constructor in the stripped library. C# needs one, and the added one does nothing.
- `FontAsset.IsBitmap` and `FontAsset.IsColor` call `Enum.HasFlag`, for which IL2CPP has its own code that compares bits.

"Undecided" means that the comparison lacks a rule, mostly for divisions and bit operations that the compiler wrote in another way, or for an instruction such as `sizeof`. Where the comparison could run both bodies, 60 concrete states showed no difference. Three recovered methods of the Android builds had an exception handler that the compiler removed, because the code in their `try` block cannot fail.

Every body that the engine generated in these builds could be proven.

### Can the checks fail?

33 rules were broken on purpose, one at a time. The ordinary unit tests notice 32 of them; the last one, not using the engine at all, is noticed by `Level3Validation`. That test also notices accepted exception handlers, trusted divisions, a wrong calling convention, an inverted condition, wrong constants and a guessed callee.

The Windows build was also damaged on purpose. With an exception directory that is blank, has a blank entry, is cut short, is missing or has lost a tenth of its entries, the engine recovers fewer methods, but none that it does not recover from the undamaged file, and no other body. If the file cannot be read at all, no method gets a body from native code.

### Torture script

`Level3Torture.cs` targets the places where a lifter typically goes wrong. The pattern matcher recovered 15 of its 48 methods and rejected 33. The engine recovers 45, all of them right, including what had to be rejected before: truncating and converting reads (`Low`, `Lo`, `AsByte`, `AsShort`, `ToInt`, `AsFloat`), narrowing stores, a store that the compiler merged into one wider write (`SetBoth`), a swap, static fields, floating-point constants, shifts, negation and widening. The three that are left use the backing field of an auto-property outside its accessors.

### Compiling the result

A body can be right and its source still wrong, because C# cannot say everything that IL can. The explicit test `SourceValidation` does with a corpus build what an export does, compiles the scripts against the assemblies of the Mono player and compares the IL that the C# compiler makes of them with the recovered bodies:

| Unity | Build | Errors | Identical | Equivalent | Different | Undecided |
|---|---|---|---|---|---|---|
| 2021.3.58f1 | Android | 0 | 191 | 9 | 0 | 1 |
| 2022.3.62f3 | Android | 0 | 191 | 9 | 0 | 1 |
| 2022.3.62f3 | Windows | 0 | 173 | 6 | 0 | 1 |
| 6000.0.79f1 | Android | 0 | 190 | 9 | 0 | 1 |
| 6000.3.1f1 | Android | 0 | 147 | 4 | 0 | 0 |

About 100 more methods per build belong to iterators, closures and anonymous types, which the newer compiler names in another way. The undecided one is the constructor of an anonymous type, for the same reason.

The builds for 2022.3.62f3 and 6000.0.79f1 were also exported with the application at Level 3 in Decompiled mode, before the engine existed and now. The game's own assemblies compile with 0 errors in both, and `Newtonsoft.Json` has the same 4 as before. At Level 2, the export is identical to the one before.

The scripts of three games come from real exports too, of folders with the game's binary, its metadata and the global managers. All game assemblies were compiled against the engine and class library of a Unity 2022.3 editor and the stripped assemblies of the game for everything else:

| Game | Assemblies | Errors before | Errors now | Bodies compared | of these, different |
|---|---|---|---|---|---|
| Among Us | 10 | 603 | 597 | 8,793 | 4 |
| Among Us 3D | 48 | 326 | 328 | 11,821 | 2 |
| Fall Guys (Unity 2022.3.62, Windows) | 79 | 1,640 | 1,618 | 34,598 | 9 |

- **Errors.** Nearly all were there before and have nothing to do with recovered bodies: obfuscated names, attributes whose setters IL2CPP has removed, and types that two of the references have. Of the 11 that are new, one is real: `GUIText` in a recovered method of Among Us, which is ambiguous in the declaration of its field already (see the limitations). The other ten come from the references of this test: every assembly sees all others, so a type called `Controller` of the game hides the one of Rewired; the stripped assembly loses the `in` of a delegate's parameter; the class libraries of the game and the editor have collections in different assemblies; and the Input System of the test is built without XR.
- **Differences.** The 15 bodies called different were read. In eleven, the C# compiler joins constant strings, or a number becomes an `IntPtr` through an operator that does the same. In two, the comparison follows calls into two different class libraries. The other two methods have an error of the kind above or are a class that the compiler makes itself.

This comparison found mistakes that the proof cannot see, and all are fixed: a `base` call that skipped an override and called its own method instead, a mask with all bits set that became `float.NaN`, fields that an export renames after the bodies are recovered, field initializers next to a second constructor, and calls that are ambiguous without their optional arguments.

### ARM64 and other platforms

The engine reads ARM64 code of Android games too. The corpus project is also built for ARM64 with all four versions of Unity, from the same scripts as the x86-64 builds, and `Level3Validation` compares the recovered bodies with the same original IL:

| Unity | Methods | Recovered | Different |
|---|---|---|---|
| 2021.3.58f1 | 519 | 450 (86.7 %) | 0 |
| 2022.3.62f3 | 523 | 462 (88.3 %) | 0 |
| 6000.0.79f1 | 523 | 451 (86.2 %) | 0 |
| 6000.3.1f1 | 472 | 398 (84.3 %) | 0 |

That is as much as in the x86-64 builds of the same versions, within one point. The same comparison for all libraries of the Unity 2022.3 build, 57,513 methods, recovers 41,667 (72.4 %), and the x86-64 build has 41,627. 114 of the ARM64 bodies are called different. All were read, and none does anything else than the original: most have the same body on x86-64, and in the others the comparison numbers an exception differently or does not know that two methods of the library mean the same.

A game for ARM64 with 87,391 methods, made with Unity 2022.3, gets 67,842 of them back (77.6 %). Nobody can compare these with a source, so they rest on the proof alone.

What the ARM64 part rests on was checked on its own:
- **Decoder.** All 28,285,753 instructions of the four builds were compared with `llvm-objdump`. No field was different. The decoder does not know 612 of them (`clrex`, `tbl`, and loads and stores of single lanes and whole structures), and a method with one of these stays a stub. The text of another 9,784 was not compared.
- **Meaning.** A second implementation of the pseudocode in the manual runs next to the engine's terms, with random and special values, for one instruction of every form in the four builds that the engine translates. It refuses the others.
- **Calling convention.** The expected places in the tests are what Clang gives the same C++ signatures.
- **Runtime.** Every function with a role was compared with the symbols of the Unity 6000.0 build.

Two things follow the native code and not the source. Clang replaces `Mathf.Max(0, x)` by an instruction that turns -0 into 0, and the recovered body does the same. One method of the corpus has this, `InventoryEntry.set_Weight`, and `ExecutionValidation` lists it as a known difference. And a division whose divisor may be zero stays a stub, because the processor gives zero there and C# an exception.

Unity 2020 and older write three things in another way. The table of addresses is not marked as read-only, so it only counts if the sections of the file say where it is. Generic code calls a function that returns `true` for a class that is ready. Both are covered, and a Unity 2020 game with 16,023 methods gets 13,374 of them back (83.5 %). The third is not: a `finally` block is one piece of code for all ways through it, with a list of jump targets on the stack, and such a method stays a stub.

Games for iOS and Apple silicon have the same code in Mach-O files, which the engine does not read, and 32-bit ARM is not covered. They get the compiler-generated members only.

## Serialization check

`Level3Processor` reads every game MonoBehaviour with the recovered type, which must consume its serialized data exactly. On the 2022.3 x86-64 corpus build:
- 19 of 19 game MonoBehaviours match their recovered layout;
- 11 script types with serialized data;
- 75 of 75 serialized fields preserved;
- 0 fields in incompatible layouts, 0 renamed, 0 unresolved types.

## Unity import results

Two exports made with the engine, both in Hybrid mode without the other new settings, were imported into the version of Unity the corpus was built with and compared with the original project:

| Export | Compile errors | Missing scripts | Game fields | Package fields | UnityEvents | AnimationEvents |
|---|---|---|---|---|---|---|
| Unity 2022.3.62f3, Windows | 0 | 0 | 1.0 | 0.9998 | 9/9 | 4/4 |
| Unity 6000.0.79f1, Android x86-64 | 0 | 0 | 1.0 | 1.0 | 9/9 | 4/4 |

**All other imports were made before the engine existed.** See `ScriptRecovery_ValidationMatrix.md`. In that matrix, every Level 3 export with a new setting imported with 0 compile errors and 0 missing scripts. That covers:
- ARM64 and x86-64 builds;
- Unity 2021.3, 2022.3, 6000.0 and 6000.3;
- Hybrid and Decompiled modes, with and without Just Make It Compile and package restoration.

Game fields were preserved at 1.0, package fields at 0.9998 to 1.0. UnityEvents were 9/9 and AnimationEvents 4/4. Level 3 Hybrid without the new settings also compiles. Level 3 Decompiled without them does not, with 4 to 6 errors, because AssetRipper decompiles IL2CPP's `__Generated` assembly and engine modules. With a new setting on, those are treated as engine assemblies.

### Real games

Methods with a body in the games' own assemblies, at Level 3:

| Game | Methods | Before | Now | Exact | High |
|---|---|---|---|---|---|
| Among Us (Unity 2022.3.44, Windows) | 49,912 | 24.1 % | **35.5 %** | 7,240 | 10,489 (was 4,799) |
| of these, `Assembly-CSharp` | 18,270 | 30.2 % | **48.8 %** | 2,633 | 6,287 (was 2,889) |
| Among Us 3D (Unity 2022.3.62, Windows) | 44,510 | 22.9 % | **31.9 %** | 7,476 | 6,740 (was 2,719) |
| of these, `SG.Airlock` | 10,916 | 21.1 % | **30.8 %** | 1,114 | 2,250 (was 1,191) |
| Fall Guys (Unity 2022.3.62, Windows) | 113,025 | 25.6 % | **36.5 %** | 20,807 | 20,466 (was 8,146) |

21 bodies that the pattern matcher alone gave these games are stubs now: 5 in Among Us, 10 in Among Us 3D and 6 in Fall Guys. One of them called itself forever, six did not compile, and the other 14 cannot be proven: 11 are empty methods with a structure of unknown layout as parameter, and 3 call a method that shares its code with others. All other bodies are still there, with the same instructions as before.

How far the engine gets, counted over all of these methods including the ones that compiler patterns already cover:

| | Among Us | Among Us 3D |
|---|---|---|
| Methods that are not generic and have native code | 48,099 | 42,124 |
| without an exception handler | 46,536 | 40,304 |
| lifted | 13,408 | 10,271 |
| IL generated | 12,146 | 8,773 |
| proven | 12,142 | 8,769 |

So 91 % and 85 % of the lifted methods end as proven bodies. Most of the others contain code of another method that the native compiler put into them. They would need a member that C# cannot name at that place (966 and 606 methods), or a class initialization that nothing in the body causes (9 and 571). The proof refused four bodies of Among Us: three call `BitConverter.GetBytes`, for which IL2CPP leaves out a static constructor that the metadata says is there, and one computes with single bits in a way for which the checker has no rule.

The most common stub reasons in Among Us are control flow (10,173), by-reference values, which includes all methods of structures (8,784), structures passed by value (2,943), ambiguous callees (2,305), generic code (1,792) and exception handlers (1,562).

Real games have no original IL, except where they share a library with a Mono game. Among Us 3D shares some with Gorilla Tag, in other versions. Of 2,218 bodies that the engine generated and that exist in both, 1,690 are identical, 459 equivalent, 56 undecided and 13 different. The machine code of these 13 was read: each does exactly what the recovered body says, and the libraries differ, for example in the value of a constant, or in code that a compile-time option removes.

| Other game | Result |
|---|---|
| Animal Company (Unity 6000.3.12, IL2CPP) | The game's IL2CPP metadata is encrypted (it ships EasyAntiCheat), so Cpp2IL cannot read it, AssetRipper has no scripts, and Level 3 has nothing to recover. Unencrypted 6000.3 IL2CPP builds read fine. |

## Performance

Building the assemblies at Level 3, median of three runs on a 16-thread machine, without loading assets:

| | Before | With the engine |
|---|---|---|
| Among Us, time | 7.4 s | 18.2 s |
| Among Us, processor time of the whole run | 31 s | 114 s |
| Among Us, largest working set | 1,159 MB | 1,507 MB |
| Among Us 3D, time | 5.8 s | 15.8 s |
| Among Us 3D, processor time of the whole run | 24 s | 89 s |
| Among Us 3D, largest working set | 1,454 MB | 1,881 MB |

With two threads, one run took 20.8 s and 22.4 s. So more threads help little, and most of the processor time with 16 threads is overhead.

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
