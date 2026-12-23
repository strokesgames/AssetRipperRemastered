# Script Content Level 3: Final Report

Design details are in `Level3_Reconstruction_Architecture.md`, and the state before this work is in `Level3_CurrentArchitecture.md` and `ScriptRecovery_Baseline.md`. Limitations are in `ScriptRecovery_KnownLimitations.md`, and every validation run of the first version is in `ScriptRecovery_ValidationMatrix.md`.

## Before and after

| | 2.0.0-remastered.3 | Now |
|---|---|---|
| Method bodies | Simple methods without branches, from a few patterns, on x86-64 only | Methods with branches, loops, `switch`, exception handlers, structures, arrays, generic code, lambdas and iterators, on x86-64 and ARM64. Each body is proven to do the same as the machine code. Every other method is a safe stub, and the report gives the reason. |
| Compiler-generated members | Rebuilt from metadata | The same: auto-property accessors, field-like event accessors, iterator `Reset` and `Current`, the lambda cache's static constructor, anonymous type members |
| `extern` methods | Without their library | With their `[DllImport]` |
| Report | Confidence, recovered patterns, stub reasons, serialization check | Also what is proven about the IL2CPP runtime, refused bodies, iterators that keep the class of the compiler, and bodies that are only compared with some instances of a generic type |

Level 3 does not change Mono games, because they already contain the original IL. Their export is the same as Level 2, plus the report.

## How a body is recovered

1. **Compiler patterns (Exact).** `CompilerGeneratedBodies` and `Level3OutputFormat` rebuild what the C# compiler generates from metadata alone. An auto-property accessor counts as Exact only if the native body really accesses the backing field.
2. **Proven translation (High), x86-64 and ARM64.** The engine in `ScriptRecovery/Level3` translates the machine code of a method to IL, evaluates the IL again and accepts it only if both sides have the same results and the same effects in the same order, on every path. Small methods that the native compiler has copied into their callers become calls again. The architecture document describes the steps.
3. **Native shapes (High), x86-64 only.** `NativeMethodRecovery`, the pattern matcher that was here first, gets the methods that the engine gives up. The engine reviews every body it finds, and one that it cannot prove becomes a stub again. Only for macOS on Intel, whose files the engine does not read, do the checks of the matcher itself have to be enough.
4. **Everything else is a stub** with the reason recorded. Medium and Low confidence are never emitted: methods that could only be guessed stay stubs.

By design, recovered bodies are replaced with stubs again when Just Make It Compile is on. Compiler-generated accessors are kept exactly.

## Real games

Methods with a body in the assemblies of the game, libraries that come with it included:

| Game | Methods | 2.0.0-remastered.3 | Now | Exact | High | Game scripts now |
|---|---|---|---|---|---|---|
| Among Us (Unity 2022.3.44, Windows) | 49,912 | 24.1 % | **91.4 %** | 7,722 | 37,893 | 94.6 % |
| Among Us 3D (Unity 2022.3.62, Windows) | 44,510 | 22.9 % | **73.6 %** | 7,779 | 24,999 | 76.5 % |
| Fall Guys (Unity 2022.3.62, Windows) | 113,025 | 25.6 % | **79.8 %** | 22,126 | 68,052 | 81.6 % |
| Rec Room (Unity 2019.4.26, Windows) | 129,108 | 19.9 % | **79.7 %** | 6,067 | 96,783 | 79.6 % |
| Android game A (Unity 2022.3.14, ARM64) | 87,391 | — | **78.9 %** | 3,860 | 65,063 | 81.8 % |
| Android game B (Unity 6000.3.24, ARM64) | 18,081 | — | **64.5 %** | 2,474 | 9,191 | 72.5 % |

The first four are Windows games. The other two are Android games that only have ARM64 code, for which 2.0.0-remastered.3 rebuilt compiler-generated members only.

Iterators (coroutines) are two methods in the game: one that starts it and one with its code. The code comes back as `yield return` for 458 of 530 iterators in Among Us, 533 of 866 in Fall Guys, 179 of 343 in Among Us 3D and 41 of 92 in Rec Room. A few more are shown as the class that the compiler made of them. For the others only the start is there: such a method counts as recovered and shows an empty iterator. That is at most 0.3 % of the methods of a game, but obfuscated games have more of them than a search by name finds.

The most common stub reasons, counted over all methods of the game:

| Game | Stubs |
|---|---|
| Among Us | inaccessible member (918), not expressible in IL (409), unsupported control flow (378), unknown type layout (288), undefined value (282), compiler-generated member (226) |
| Among Us 3D | inaccessible member (2,306), unsafe code (1,283), unknown type layout (1,101), unsupported control flow (820), not expressible in IL (749), call to an unknown native function (622) |
| Fall Guys | inaccessible member (6,612), not expressible in IL (2,256), class initialization without a source (2,109), undefined value (2,086), unsupported control flow (984), generic code (786) |
| Rec Room | compiler-generated member (7,275), exception handler (3,649), unsupported control flow (2,304), inaccessible member (2,263), not expressible in IL (2,163), proof failed (1,101) |
| Android game A | inaccessible member (2,754), unknown type layout (2,418), compiler-generated member (2,078), no matching callee (1,985), not expressible in IL (1,643), undefined value (1,361) |
| Android game B | unknown type layout (1,610), not expressible in IL (698), unsafe code (521), inaccessible member (515), undefined value (503), unproven runtime layout (333) |

"Inaccessible member" means that the code of another method is in this one, uses something private, and no method was found that does exactly that. "Not expressible" means that no C# was found for a value or a step.

Real games have no original IL to compare with. Their bodies rest on the proof, and the proof was tested on the projects below.

## Comparison with the original code

Two projects are built with Mono and with IL2CPP from the same scripts, so every recovered body can be compared with the original IL. The explicit test `Level3Validation` does that. "Identical" means the same instructions. "Equivalent" means that both bodies are proven to do the same, for example because the native compiler put a small method into its caller. "On all paths tried" means that both sides did the same on up to 16 rounds of each loop and for 60 sets of values. The gate is: no different body that is not on a reviewed list with its reason, every body that cannot be decided is on such a list or runs next to the original in the test below, and a body whose original has an exception handler has one too, unless the comparison proves both the same or the method is on a list with its reason.

**The corpus project**, a small game with packages:

| Unity | Build | Methods | Recovered | Exact | High | Identical | Equivalent | On all paths tried | Undecided | Different |
|---|---|---|---|---|---|---|---|---|---|---|
| 2021.3.58f1 | Android x86-64 | 519 | 451 (86.9 %) | 80 | 371 | 319 | 114 | 6 | 12 | 0 |
| 2022.3.62f3 | Android x86-64 | 523 | 463 (88.5 %) | 80 | 383 | 323 | 119 | 8 | 13 | 0 |
| 2022.3.62f3 | Windows | 523 | 467 (89.3 %) | 80 | 387 | 321 | 122 | 9 | 15 | 0 |
| 6000.0.79f1 | Android x86-64 | 523 | 451 (86.2 %) | 80 | 371 | 323 | 107 | 8 | 13 | 0 |
| 6000.3.1f1 | Android x86-64 | 472 | 398 (84.3 %) | 77 | 321 | 280 | 98 | 7 | 13 | 0 |
| 2021.3.58f1 | Android ARM64 | 519 | 450 (86.7 %) | 80 | 370 | 316 | 115 | 7 | 12 | 0 |
| 2022.3.62f3 | Android ARM64 | 523 | 462 (88.3 %) | 80 | 382 | 319 | 121 | 9 | 13 | 0 |
| 6000.0.79f1 | Android ARM64 | 523 | 451 (86.2 %) | 80 | 371 | 309 | 118 | 9 | 15 | 0 |
| 6000.3.1f1 | Android ARM64 | 472 | 398 (84.3 %) | 77 | 321 | 267 | 108 | 8 | 15 | 0 |

The 6000.3 build was made before the `Level3Torture` script was added; the others include it. That script targets the places where a translation of machine code typically goes wrong. The pattern matcher recovered 15 of its 48 methods. The engine recovers all 48.

**The sample scripts**, about 3,200 methods that were written to be difficult: nested handlers, `finally` blocks with every way out, iterators that end early, integer and floating-point corner cases, structures in registers, folded functions:

| Unity | Build | Methods | Recovered | Exact | High | Identical | Equivalent | On all paths tried | Undecided | Different |
|---|---|---|---|---|---|---|---|---|---|---|
| 2022.3.62f3 | Windows | 3,154 | 2,811 (89.1 %) | 257 | 2,554 | 1,548 | 973 | 149 | 124 | 17 |
| 2022.3.62f3 | Android x86-64 | 3,154 | 2,743 (87.0 %) | 257 | 2,486 | 1,579 | 866 | 102 | 188 | 8 |
| 6000.0.79f1 | Android x86-64 | 3,154 | 2,684 (85.1 %) | 257 | 2,427 | 1,554 | 842 | 89 | 190 | 9 |
| 2022.3.62f3 | Android ARM64 | 3,154 | 2,759 (87.5 %) | 257 | 2,502 | 1,579 | 879 | 98 | 195 | 8 |
| 6000.0.79f1 | Android ARM64 | 3,154 | 2,674 (84.8 %) | 257 | 2,417 | 1,544 | 831 | 84 | 207 | 8 |

In the corpus, 3,991 bodies in nine builds were recovered and none is different. In the sample scripts, 13,671 bodies in five builds were recovered, and 50 are called different. They belong to 18 methods on the reviewed list, and each has its reason there:
- The game itself does something else than the source, and the body does what the game does. The native compiler removes a division whose result nobody uses, and its exception with it. IL2CPP checks the type of a cast only where the result is used.
- The body does the same in another way: `Enum.HasFlag` is a comparison of bits, a method that shares its code with another one has the other name, and Clang puts the code of `Dispose` into the handler that calls it.

121 bodies of the corpus and 904 of the samples are undecided, because the comparison lacks a rule for them. Those of the corpus are on a list as well, and all of them ran in the test below.

### Running both versions

A comparison of code uses rules, and a wrong rule could be wrong on both sides. So the explicit test `ExecutionValidation` puts each recovered body into the original assembly, runs both versions with the same random values and compares results, exceptions, objects, static fields and every call that leaves the scripts. Every call can also throw, so that handlers run.

All 17,662 recovered bodies of the 14 builds were run, up to 100 times each. 16,351 did the same and every part of them was reached, 447 did the same with parts that no run reached, and 815 always end with an exception with these values, the same one on both sides. 40 results are different. They come from ten methods, all of them reviewed:
- numbers outside of the range of the target type in conversions from `float` and in `checked` conversions, for which IL2CPP gives other results than .NET;
- the removed division and the late cast from above, and a `catch ... when` around a `finally` block, which IL2CPP runs in another order;
- `Mathf.Max(0, x)` on ARM64, which gives 0 where .NET gives -0;
- a hash code that depends on the object, and a coroutine whose source has no statement for clearing a field of the compiler's class.

9 more never started or never finished. Methods with pointers do not run, because a wrong address would end the whole test. Bodies that neither the comparison nor a run could decide (at most 13 per build) were read.

### Mistakes made on purpose

`MutationValidation` takes every recovered body, makes one small mistake at a time and asks the checker. What the checker still accepts runs next to the original, because it can be a change without an effect, such as `a + b` for `b + a`.

In four builds, 272,406 mistakes were made. The checker refused 259,712 of them. Of the 12,694 that it accepted, 10,734 ran, and 33 gave another result than the original. Most of these are conversions of a `float` that is too large for the target type, for which C# promises nothing, or bodies that already differ without the mistake, for the reasons above. One exchanged two instructions in a way that is no valid IL any more but still did the right thing. The checker does not see that behind a branch that is never taken; no recovered body has it.

For iterators, the mistakes are made in the class of the compiler, and what is accepted is printed as C#, compiled and run: 272 of 3,920 accepted changes, without a difference.

Such runs and attacks by hand found ten gaps in the checker while this was developed. Eight are closed, and each has a test: three needed a handler that reads a variable after the call before it had failed halfway, and one was a call on the copy of a structure in a generic class. Two are open, because no compiler and no part of the engine writes such code: values that are left on the stack behind a branch that is never taken, and an iterator whose code reads the field with the number of its thread. No wrong recovered method is known from any of the ten.

The first version of the engine was also tested with a Windows build that was damaged on purpose. With an exception directory that is blank, has a blank entry, is cut short, is missing or has lost a tenth of its entries, it recovered fewer methods, but none that it did not recover from the undamaged file, and no other body. If the file cannot be read at all, no method gets a body from native code. This was not repeated for the engine as it is now, which reads more of these tables.

### Libraries

The explicit test `EngineValidation` runs the engine on the class library, the engine modules and the packages of the corpus builds too, which exports never do, and compares with the stripped assemblies that IL2CPP compiled:

| Unity | Build | Methods | Recovered | Identical | Equivalent | The same under another name | On all paths tried | Undecided | Different | Refused or failed |
|---|---|---|---|---|---|---|---|---|---|---|
| 2021.3.58f1 | Android x86-64 | 54,876 | 39,154 (71.3 %) | 22,444 | 13,132 | 41 | 1,109 | 2,365 | 63 | 108 |
| 2022.3.62f3 | Android x86-64 | 57,513 | 41,991 (73.0 %) | 23,940 | 14,018 | 38 | 1,234 | 2,693 | 68 | 137 |
| 2022.3.62f3 | Windows | 57,988 | 42,162 (72.7 %) | 22,551 | 15,769 | 60 | 1,423 | 2,290 | 69 | 169 |
| 6000.0.79f1 | Android x86-64 | 63,315 | 44,435 (70.2 %) | 26,164 | 14,217 | 43 | 1,164 | 2,779 | 68 | 126 |
| 6000.3.1f1 | Android x86-64 | 66,909 | 46,901 (70.1 %) | 27,921 | 14,732 | 46 | 1,193 | 2,939 | 70 | 126 |
| 2022.3.62f3 | Android ARM64 | 57,513 | 42,327 (73.6 %) | 23,862 | 14,205 | 36 | 1,368 | 2,786 | 70 | 152 |

All bodies called different were read, and none does anything else than the original. They have 95 names, and the list in the test has the reason and the builds for each of them, so a new one makes the test fail. For 48 of them it is that IL2CPP checks a cast where its result is used, which can be after another check or a call. The three other ARM64 builds were not compared in this way. "Undecided" means that the comparison lacks a rule; these were not read. The test also counts bodies that the generator wrote and the checker refused. They are stubs. In the first version of the engine there were none. Now the generator tries far more methods, so the test has a fixed maximum per build in place of zero, which is a weaker rule than before.

## Compiling the result

A body can be right and its source still wrong, because C# cannot say everything that IL can. The explicit test `SourceValidation` does with a build what an export does, compiles the scripts against the assemblies of the Mono player and compares the IL that the C# compiler makes of them with the recovered bodies:

| Project | Unity | Build | Errors | Identical | Equivalent | On all paths tried | Undecided | Different |
|---|---|---|---|---|---|---|---|---|
| Corpus | 2021.3.58f1 | Android x86-64 | 0 | 238 | 80 | 10 | 1 | 0 |
| Corpus | 2022.3.62f3 | Android x86-64 | 0 | 241 | 82 | 13 | 1 | 1 |
| Corpus | 2022.3.62f3 | Windows | 0 | 242 | 87 | 7 | 7 | 0 |
| Corpus | 6000.0.79f1 | Android x86-64 | 0 | 239 | 74 | 13 | 1 | 1 |
| Corpus | 6000.3.1f1 | Android x86-64 | 0 | 194 | 67 | 13 | 1 | 1 |
| Corpus | 2021.3.58f1 | Android ARM64 | 0 | 235 | 83 | 10 | 1 | 0 |
| Corpus | 2022.3.62f3 | Android ARM64 | 0 | 237 | 86 | 13 | 1 | 1 |
| Corpus | 6000.0.79f1 | Android ARM64 | 0 | 227 | 86 | 12 | 1 | 1 |
| Corpus | 6000.3.1f1 | Android ARM64 | 0 | 183 | 78 | 12 | 1 | 1 |
| Samples | 2022.3.62f3 | Windows | 0 | 1472 | 570 | 177 | 3 | 1 |
| Samples | 2022.3.62f3 | Android x86-64 | 0 | 1461 | 519 | 171 | 13 | 1 |
| Samples | 6000.0.79f1 | Android x86-64 | 0 | 1434 | 511 | 154 | 15 | 1 |
| Samples | 2022.3.62f3 | Android ARM64 | 0 | 1465 | 532 | 165 | 20 | 1 |
| Samples | 6000.0.79f1 | Android ARM64 | 0 | 1435 | 501 | 150 | 30 | 1 |

Methods of iterators, closures and anonymous types are compiled but not compared here, because the newer compiler names them in another way. The one body per build that is called different is `FastWorker.get_Label`, where the compiler joins two constant strings, or `Effects.DescribeAll`, whose end Clang has copied, so that a lambda expression is there twice.

The scripts of four games were compiled as well, against the engine and class library of a Unity 2022.3 editor and the stripped assemblies of the game for everything else. "Before" is the first version of the engine, which only knew methods without branches. "New" are the errors that this version did not have in the same file with the same message:

| Game | Assemblies | Errors before | Errors now | New | No longer there |
|---|---|---|---|---|---|
| Among Us | 10 | 349 | 355 | 219 | 213 |
| Among Us 3D | 47 | 328 | 365 | 40 | 3 |
| Fall Guys | 78 | 1,441 | 1,427 | 218 | 232 |
| Rec Room | 68 | 2,052 | 2,342 | 477 | 187 |

Three quarters of the errors were there before: obfuscated names, attributes whose setters IL2CPP has removed, and types that two of the references have. Most of the new ones are in code that is recovered now. In Among Us, 210 of them are in the obfuscated plugin Rewired, where names such as `Controller` and `GUIText` mean another type of this check's references; whether they also fail in a real project was not tried. In Rec Room, 121 come from two conversion operators to which the obfuscator gave the same name. C# has no way to call either.

This check found mistakes that the proof cannot see, and they are fixed: setters whose parameter had lost its name, two conversion operators in a row of which the decompiler wrote only one, `out` parameters without a value, constructors with statements in front of the base call, indexers written as calls in games made before Unity 2021.2, and iterators of obfuscated games that the decompiler converted although nobody had checked them.

## ARM64 and other platforms

The lifter, the generator and the checker are the same for both processors. What the ARM64 part rests on was checked on its own:
- **Decoder.** All 28,285,753 instructions of the four builds were compared with `llvm-objdump`. No field was different. The decoder does not know 612 of them (`clrex`, `tbl`, and loads and stores of single lanes and whole structures), and a method with one of these stays a stub. The text of another 9,784 was not compared.
- **Meaning.** A second implementation of the pseudocode in the manual runs next to the engine's terms, with random and special values, for one instruction of every form in the four builds that the engine translates. It refuses the others.
- **Calling convention.** The expected places in the tests are what Clang gives the same C++ signatures.
- **Runtime.** Every function with a role was compared with the symbols of the Unity 6000.0 build.

Two things follow the native code and not the source. Clang replaces `Mathf.Max(0, x)` by an instruction that turns -0 into 0, and the recovered body does the same. And a division whose divisor may be zero stays a stub, because the processor gives zero there and C# an exception.

Unity 2020 and older write a `finally` block as one piece of code for all ways through it, with a list of jump targets on the stack. Such a method stays a stub. There is no test build for these versions, so games made with them rest on the proof alone.

Games for iOS and Apple silicon have the same code in Mach-O files, which the engine does not read, and 32-bit ARM is not covered. They get the compiler-generated members only.

## Serialization check

`Level3Processor` reads every game MonoBehaviour with the recovered type, which must consume its serialized data exactly. On the 2022.3 x86-64 corpus build:
- 19 of 19 game MonoBehaviours match their recovered layout;
- 11 script types with serialized data;
- 75 of 75 serialized fields preserved;
- 0 fields in incompatible layouts, 0 renamed, 0 unresolved types.

## Unity import results

Three exports in Hybrid mode without the other new settings, imported into the version of Unity the corpus was built with and compared with the original project:

| Export | Compile errors | Missing scripts | Game fields | Package fields | UnityEvents | AnimationEvents |
|---|---|---|---|---|---|---|
| Unity 2022.3.62f3, Windows | 0 | 0 | 1.0 | 0.9998 | 9/9 | 4/4 |
| Unity 6000.0.79f1, Android x86-64 | 0 | 0 | 1.0 | 1.0 | 9/9 | 4/4 |
| Unity 6000.0.79f1, Android ARM64 | 0 | 0 | 1.0 | 1.0 | 9/9 | 4/4 |

The imports of the first version, with every combination of the other settings, are in `ScriptRecovery_ValidationMatrix.md`.

## Time and memory

Building the assemblies at Level 3, without loading assets, with a small program that is compiled like the published one (Native AOT), on a machine with 16 threads that did other work at the same time. Processor time and memory are those of the whole process:

| Game | Time before | Time now | Processor time before | Processor time now | Memory before | Memory now |
|---|---|---|---|---|---|---|
| Among Us | 11 s | 12 s | 20 s | 96 s | 1.5 GB | 2.6 GB |
| Among Us 3D | 5 s | 12 s | 21 s | 106 s | 1.8 GB | 3.0 GB |
| Fall Guys | 12 s | 23 s | 31 s | 250 s | 2.1 GB | 4.3 GB |
| Rec Room | 23 s | 19 s | 64 s | 183 s | 2.9 GB | 4.4 GB |

(Mean of two rounds that hardly differ, except for the first one of Among Us.)

So Level 3 needs 2.8 to 8.1 times the processor time of 2.0.0-remastered.3 and up to 2.1 GB more memory, for three to four times as many bodies. The slowest method that was measured took 1.5 seconds. The work per method is limited by counters and never by time, so the result does not depend on the machine.

## Determinism and thread safety

- Two exports of the same build produce identical `.cs` files, and recovery reports that only differ in the time they took.
- 11,709 methods of a test build gave the same bodies, stub reasons and lists with 1 and with 16 threads. This was measured shortly before the last changes.
- The accessor and compiler-pattern rebuilds, and the native shape matching, mutate shared AsmResolver modules. They run under a lock on the module.

## Not covered

- Games whose IL2CPP metadata is encrypted or protected, such as Animal Company, which ships EasyAntiCheat. Cpp2IL cannot read them, AssetRipper has no scripts, and Level 3 has nothing to recover.
- `async` methods, which are stubs.
