# Script Content Level 3: Reconstruction Architecture

This describes how Level 3 works after this change. The state before the change is in `Level3_CurrentArchitecture.md`; the results are in `Level3_Reconstruction_FinalReport.md`.

## Goal and rules

Level 3 recovers as much real method logic from IL2CPP games as can be **verified**, and nothing else. The rules, in priority order:

1. A recovered body must mean exactly what the original meant. If the evidence is incomplete, the method keeps the Level 2 stub.
2. Types and serialized fields come only from authoritative metadata. Nothing is renamed.
3. Every method gets a confidence class from the evidence: Exact, High or Stub.
4. Output is deterministic, and one failing method or assembly never stops the export.

No new script level was added. Level 3 is still the highest level.

## Before and after

| | Before | After |
|---|---|---|
| IL2CPP method bodies at Level 3 | Same as Level 2: every body is a stub. The free build never set `IL2CppManager.RecoveryOutputFormat`. | Compiler-generated bodies are rebuilt exactly. Simple native methods are recovered and verified on x86-64. The rest are stubs. |
| By-reference return stubs at Level 3 | `NullRefReturnProcessor` skipped Level 3, so these stubs did not compile | Processed at every level |
| Mono games at Level 3 | Original IL | Original IL (unchanged), now with a report |
| Report | None | Confidence per method, recovery patterns, stub reasons, serialization check, decompiler errors |

## Pipeline

The stages are listed in pipeline order. Each one is mapped to the code that implements it.

```
IL2CPP binary + global-metadata.dat
  1  Metadata recovery ............ Cpp2IL (LibCpp2IL) builds every type, field, signature, attribute,
                                     property, event, generic parameter and constraint into AsmResolver assemblies
  2  Safe baseline ................ every method gets the Level 2 stub first (AsmResolverDllOutputFormatDefault)
  3  Compiler patterns ............ CompilerGeneratedBodies, CompilerPatterns            -> Exact
  4  Native method analysis ....... Cpp2IL Analyze(): ISIL, control-flow graph, SSA, metadata resolution
  5  Shape matching + typing ...... NativeMethodRecovery: accept-list of shapes, every operand type-checked
  6  Machine code verification .... Iced decodes the method; memory stores must match the analyzed fields exactly
  7  IL emission + validation ..... AsmResolver CilMethodBody; ComputeMaxStack rejects unbalanced IL     -> High
  8  Fallback ..................... anything rejected, or any exception, restores the stub              -> Stub
  9  Unity serialization check .... Level3Processor: every game MonoBehaviour must read its data exactly
 10  C# generation ................ ILSpy (ScriptDecompiler), with the language version chosen for the Unity version
 11  Compile diagnostics .......... ILSpy errors per type, collected into the report
 12  Report ....................... AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md and .json
```

### 1. Metadata recovery (authoritative)

Cpp2IL reads the metadata and builds AsmResolver assemblies. The following come from metadata and are never inferred:
- names: assemblies, namespaces, types, nested types, fields, methods, parameters;
- inheritance, interfaces and explicit interface implementations;
- field types, accessibility, static/instance, readonly and constants;
- enums and their underlying types; structs;
- generic parameters and constraints;
- properties, events, delegates;
- constructor and method signatures, overloads, virtual, abstract and override;
- `ref`, `out` and `in` parameters, and attributes.

`MethodOverrideNameFixer` and the attribute analysis layer are unchanged. Level 3 adds no processing layer, so the metadata stage is identical to Level 2.

### 2. Safe baseline

`Level3OutputFormat.FillMethodBody` first calls the default format, which writes the Level 2 stub (`MethodStubber`). It handles:
- auto-property accessors;
- `out` parameter initialization;
- the base constructor call;
- default return values.

Every later stage either replaces this body with a verified one or leaves it alone. On any exception, the stub is written again.

### 3. Compiler patterns (Exact)

These bodies are rebuilt from metadata alone, because the C# compiler always generates them the same way. Each pattern checks the compiler's names and member layout exactly.

| Pattern | Evidence required | Body |
|---|---|---|
| Auto-property accessor | `<Name>k__BackingField` of the same type and staticness (default stubber) | `ldfld`/`stfld` of the backing field |
| Field-like event `add`/`remove` | Event with a same-named delegate field (`CompilerPatterns.GetFieldLikeEventBackingField`) | Roslyn's `Interlocked.CompareExchange` loop |
| Iterator `IEnumerator.Reset` | Nested `<Method>d__N` class implementing `IEnumerator` with `<>1__state` | `throw new NotSupportedException()` |
| Iterator `Current` getters | Same class, `<>2__current` field | Return the field, boxed for `object` |
| Lambda cache `<>c..cctor` | Class `<>c` with a static `<>9` of its own type and a parameterless constructor | `<>9 = new <>c()` |
| Anonymous type getters and constructor | `<>f__AnonymousType`, `<Name>i__Field` fields matching parameter names and types | Field loads and stores on the generic instance |

### 4–7. Native method recovery (High, x86-64 only)

`NativeMethodRecovery` only runs when the game's binary is 64-bit x86 (Windows, Linux, macOS Intel or Android x86_64). Cpp2IL's lifter only models that calling convention. Its ARM64 and ARMv7 instruction sets produce no usable analysis, so ARM games keep stubs and the report says why.

**Eligibility.** Before analysis, a method is skipped (and stubbed with a reason) if it:
- is generic, or belongs to a generic type;
- is a struct instance method (field offsets of unboxed `this` differ);
- has by-reference or pointer parameters or a by-reference or pointer return;
- is a static constructor;
- has no native code;
- is larger than 256 bytes (no accepted shape is that large, so this saves analysis time).

**Analysis.** `MethodAnalysisContext.Analyze()` lifts the machine code to ISIL. It builds the control-flow graph, SSA form and local variables, then resolves calls, fields and string literals from metadata. Analysis data is released after every method.

**Accept-list.** The body is accepted only if, after removing `Nop`s:
- it ends in exactly one `Return`;
- there are no branches, and no unresolved, indirect, interrupt or `NotImplemented` instructions;
- there are no analysis warnings;
- every instruction is one of these shapes:

| Shape | ISIL | Checks |
|---|---|---|
| Empty | `Return` | Method returns void |
| Return value | `Return x`, or `Move returnVal, x; Return returnVal` | `x` is an integer constant that fits the return type (enums use their underlying type), a float or string literal, a parameter of exactly the return type, or a field of `this` of exactly the return type |
| Field store | `Move this.f, x` | `f` is an instance field declared by this type; not read-only outside constructors; not a struct; `x` as above, with the field's type |
| Field arithmetic | `Add`/`Subtract this.f, this.f, constant` | `f` is a writable `int` or `long` of this type and not a backing field; the constant fits |
| Base constructor | `CallVoid Base..ctor, this` | Parameterless constructor of the direct base type. Field initializers before it, constructor statements after it, in native order |
| Base call | `CallVoid Base.M, this` | Override calling the overridden parameterless void method of a base type (`base.Awake()`) |

**Parameters.** Cpp2IL lists parameters out of order, so a parameter value is matched by the name Cpp2IL gives it. Cpp2IL also assigns parameters to registers with a simplified calling convention. That convention is wrong for struct parameters on non-Windows platforms (a `Vector3` uses XMM registers, not one integer register) and for parameters on the stack. So the register a value actually came from must equal the register the platform's calling convention gives that parameter:
- **Windows:** `rcx`, `rdx`, `r8`, `r9` or `xmm0`–`xmm3`, by position, with `this` first.
- **System V:** integer and floating-point registers counted separately.

A value is rejected if it is a struct, if a struct parameter comes before it on System V, if it would be passed on the stack, or if the method returns a struct, which can add a hidden argument.

**Calls and field reads.** The analysis can move a field read across a call, and the machine code check does not verify their order. So a method with a call may store fields, but it may not read any.

**Auto-properties inlined by IL2CPP.** IL2CPP inlines auto-property accessors, so native code reads and writes `<P>k__BackingField` where the source used `P`. Those accesses are mapped back to the property's getter or setter call. The backing field name is not valid C#, and this is the IL the compiler generated. A backing field without the needed accessor is rejected, except for stores in a constructor (get-only auto-properties).

**Machine code verification.** The method's bytes are decoded with Iced, and every memory write that is not to the stack is collected with its displacement and width. Every write must match an analyzed field store of exactly that field's size at that offset, and every analyzed store must have such a write. This catches a real failure of the analysis: one 8-byte store that initializes two adjacent fields, which the ISIL shows as a single field assignment with a reinterpreted value. Without this check, 4 of 157 recovered constructors in the test corpus were wrong; with it, none are.

**Emission.** IL is emitted with AsmResolver. Macros are optimized, and `ComputeMaxStack` must succeed; if it throws, the stub is restored. Calls to non-virtual methods use `call`, virtual setters and getters use `callvirt`, and base calls use `call`. This matches what the C# compiler emits.

Everything outside the accept-list is stubbed with a reason, including `GetComponent` calls, other calls, branches, loops, switches, exception handling, struct copies and static fields. This is deliberate: Cpp2IL's general IL generator (`AsmResolverDllOutputFormatIlRecovery`) is not safe. It emits placeholder calls, drops operations and mis-assigns arguments. The corpus shows exactly these errors, for example `Spinner.Update`, where the analysis lost a multiplication and passed constants as `Transform.Rotate` arguments.

### 8. Fallback

```
Full reconstruction (Exact or High)  ->  safe method stub  ->  type shell (Just Make It Compile)  ->  diagnostic in the report
```

Each method is wrapped in its own `try`/`catch`. A failure restores the stub and is counted under "recovery failed". Assemblies are built independently by Cpp2IL. An assembly that fails to decompile keeps AssetRipper's existing behavior, so the other assemblies are unaffected.

### 9. Unity serialization check

`Level3Processor` runs after loading, for Mono and IL2CPP games. For every MonoBehaviour whose script belongs to a game assembly, it loads the serialized data with the recovered type. AssetRipper only accepts the load when the type's layout consumes **exactly** all of the serialized bytes, so a successful load proves the recovered fields match what the game serialized. The report lists:
- MonoBehaviours read exactly, of all checked;
- script types and their expected serialized fields;
- fields preserved, and fields in incompatible layouts;
- unresolved script types.

Serialized fields are never renamed, removed or added by Level 3.

### 10–11. Source generation and compile diagnostics

C# is generated by the existing ILSpy pipeline, with the language version AssetRipper chooses for the Unity version (`ScriptLanguageVersion`). That keeps old Unity projects free of syntax they cannot compile. Decompiler errors are collected from ILSpy into the report. In-tool compile validation with a C# compiler is not part of this change. Compile validation is done by importing the exported project in the matching Unity editor (see the validation matrix); that is the final validator.

### 12. Report

The report section "Level 3 method recovery" contains:
- the backend, instruction set, and whether native analysis was available, with the reason if not;
- methods per confidence class, per recovery pattern, and per stub reason;
- the serialization check;
- the decompiler errors.

Lists are sorted, so the report is deterministic even though bodies are filled in parallel.

## Confidence classes

| Class | Meaning | Produced by |
|---|---|---|
| Exact | Identical to what the compiler generated | Mono IL; compiler patterns |
| High | A native method matched a verified shape, every operand type-checked, and the machine code stores matched | `NativeMethodRecovery` |
| Medium, Low | Not produced. Such bodies are stubbed rather than guessed. | — |
| Stub | Safe default body; the reason is recorded | Everything else |

## Interaction with the other settings

- **Just Make It Compile** runs after Level 3 and replaces all game method bodies with shells, including Level 3's recovered bodies. This is by design: Level 3 analysis is used to recover structure, signatures and types, but safe shell method bodies are emitted. Level 3 still contributes the recovered types and the report.
- **Restore Package Script References** is independent. Package assemblies are never analyzed for native recovery (`Level3OutputFormat.IsGameAssembly`).

## Extension points used

- `IL2CppManager.RecoveryOutputFormat` is a factory that creates one output format per load. `ExportHandler`'s static constructor sets it with `??=`, so a host that installs its own factory keeps it. The factory must return a new format every time: Cpp2IL's output formats remember every module they built, so a shared format would keep every loaded game in memory.
- After the assemblies are built, `Cpp2IlStaticCaches` removes the game from the private static cache of Cpp2IL's `WriteBarrierRecovery`, which native analysis fills and never clears. The cache is reached by reflection. If a later version of Cpp2IL renames it, loading still works, but games stay in memory again, and a test fails.
- `Level3Processor` is added to `ExportHandler.GetProcessors()` at Level 3, before Just Make It Compile.
- `Level3OutputFormat.TryGetRecoveredBody` and `GetReport` expose the results by assembly and method.

## Files

| File | Purpose |
|---|---|
| `ScriptRecovery/Level3/Level3OutputFormat.cs` | Cpp2IL output format: stub first, then compiler patterns, then native recovery; per-method fault isolation; report |
| `ScriptRecovery/Level3/NativeMethodRecovery.cs` | Eligibility, ISIL accept-list, type checks, machine code store verification, IL emission |
| `ScriptRecovery/Level3/CompilerGeneratedBodies.cs` | Exact compiler patterns |
| `ScriptRecovery/Level3/Level3Processor.cs` | Report completion, Mono handling, serialization check |
| `ScriptRecovery/Level3/Level3RecoveryReport.cs` | Confidence classes and thread-safe statistics |
| `ScriptRecovery/CompilerPatterns.cs` | Shared compiler pattern helpers (auto-properties, field-like events, state machines) |
| `Import/Structure/Assembly/Managers/Cpp2IlStaticCaches.cs` | Releases a loaded game from Cpp2IL's private static cache |
| `Processing/Assemblies/NullRefReturnProcessor.cs` | Now also patches by-reference return stubs at Level 3 |
