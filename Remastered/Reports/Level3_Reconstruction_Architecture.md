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
| IL2CPP method bodies at Level 3 | Same as Level 2: every body is a stub. The free build never set `IL2CppManager.RecoveryOutputFormat`. | Compiler-generated bodies are rebuilt exactly. On x86-64 and ARM64, the machine code of methods is translated to IL, and the IL is proven to do the same. The rest are stubs. |
| By-reference return stubs at Level 3 | `NullRefReturnProcessor` skipped Level 3, so these stubs did not compile | Processed at every level |
| Mono games at Level 3 | Original IL | Original IL (unchanged), now with a report |
| Report | None | Confidence per method, recovery patterns, stub reasons, what is proven about the IL2CPP runtime, refused bodies, serialization check, decompiler errors |

## Pipeline

The stages are listed in pipeline order. Each one is mapped to the code that implements it.

```
IL2CPP binary + global-metadata.dat
  1  Metadata recovery ............ Cpp2IL (LibCpp2IL) builds every type, field, signature, attribute,
                                     property, event, generic parameter and constraint into AsmResolver assemblies
  2  Safe baseline ................ every method gets the Level 2 stub first (AsmResolverDllOutputFormatDefault)
  3  Compiler patterns ............ CompilerGeneratedBodies, CompilerPatterns            -> Exact
     (the remaining steps for native code need all assemblies, so they run after every method has its stub)
  4  Runtime facts ................ GameRuntime: offsets and functions of the IL2CPP runtime, proven from the binary
  5  Exception handlers ........... MethodCodeReader, *HandlerTable: PE and ELF unwind information
  6  Lifting ...................... MethodLifter: machine code -> terms and effects; CalleeResolver names the callees
  7  IL generation ................ BodyPlanner, IlWriter
  8  Proof ........................ BodyChecker evaluates the IL to the same terms and effects  -> High
     (iterators: IteratorFinisher decides whether the export shows yield return or the compiler's class)
  9  Pattern matcher .............. NativeMethodRecovery for what the engine gave up; the engine has to prove it  -> High
 10  Fallback ..................... anything rejected, or any exception, keeps or restores the stub           -> Stub
 11  Unity serialization check .... Level3Processor: every game MonoBehaviour must read its data exactly
 12  C# generation ................ ILSpy (ScriptDecompiler), with the language version chosen for the Unity version
 13  Compile diagnostics .......... ILSpy errors per type, collected into the report
 14  Report ....................... AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md and .json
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

### 4–8. Proven translation (High, x86-64 and ARM64)

`GameEngine` puts the parts together, one engine per game. It works on x86-64 binaries for Windows (PE) and for Linux and Android (ELF), and on ARM64 binaries for Android (ELF). Its idea: machine code and IL are both evaluated to the same kind of terms, and a body is only accepted if both sides give the same results and the same effects in the same order. The part that writes IL is not trusted at all; a mistake there makes the proof fail and the method stays a stub.

What both sides share, and what a proof therefore cannot show, is tested in other ways: the meaning of each x86-64 instruction against the processor and of each ARM64 instruction against a second implementation of the pseudocode in the manual, the meaning of IL against the .NET runtime and against the C++ code that IL2CPP generates, the facts about the runtime against symbol files, and the whole result against original IL (see the final report).

**4. Facts about the runtime** (`Runtime`, `Layout`). Nothing is taken from the version number alone:
- `RuntimeLayoutProbe` looks for code whose meaning is known without an offset and reads the offset from it, for example where a class keeps its static fields. Each offset is proven on its own. Methods that need an unproven one stay stubs, and others are not affected.
- `RuntimeHelpers` finds out what the native functions do that generated code calls: load metadata, run a static constructor, allocate, throw, tell the garbage collector about a reference, and so on. A role needs evidence from the code of the function and from its callers. That a function never returns is proven separately. A native compiler can put a copy of a short function into some of its callers. For the function that prepares a class (Unity 2019.4 on Windows), `ClassPreparationCopies` follows both and accepts the copy only if it tests the same things of the class and makes the same calls on every path.
- `GameMethods` lists every method at an address, because linkers fold functions with the same code. `MetadataSlots` reads types, methods, fields and strings that the code refers to. `TypeLayout` and the two calling conventions say where fields and arguments are.

**5. Exception handlers** (`Native/*Handler*`, `Handlers`). A handler is code that nothing in the method jumps to, so a translation without it would look complete. `MethodCodeReader` asks the unwind information first. If a method has a handler, the tables say from which calls an exception goes where: `ElfHandlerTable` reads `.gcc_except_table`, and `WindowsHandlerTable` reads the tables of `__CxxFrameHandler3` and `__CxxFrameHandler4`. A method whose tables are damaged, say something that generated code never needs or catch another type than the exception wrapper of IL2CPP is refused.

IL2CPP turns every `catch` and `finally` into a C++ `catch` that gets every exception. A `catch` with a type is then a test in ordinary code, and a `finally` block is there once for every way out of the `try` block. The lifter keeps that form: a block says in `LiftedBlock.Handler` where the exceptions of its effects go and what the handler finds in the registers and on the stack at that moment, and `LiftedBlock.Exception` is the object that a handler gets. `HandlerBuilder` makes the source form from it: which blocks belong to a `try` block (`HandlerMembers`), handlers for types, handlers that a compiler has doubled (`HandlerUnion`), and `finally` blocks if all copies are really there (`FinallyCopies`). If the copies cannot be found, the body gets a `catch` that passes the exception on, which does the same.

Older versions of IL2CPP (seen with Unity 2018.4, 2019.4 and 2020.3 on Windows) differ in three ways. The compiler gives the code of each `catch` an unwind entry of its own. It is accepted if it names the same tables as the method, and then the map of addresses says what is around each call in the handler. A `finally` block exists only once: the handler puts the exception into a variable, and behind the block the exception is thrown again by a call that names no method. `BlockExit.HasNoSource` keeps that fact, `PassedExceptions` makes a `finally` block from it, and the checker takes an exception that goes on for this call only if it is the one that was caught. If the block has several ways out, a list of numbers on the stack says where to go on, and it is empty if there is an exception. `HandlerExits` lets the exception go through a copy of the code then, which keeps both ways apart and changes nothing about what the method does. The same copy is a second chance if a method can be read without it, but no `finally` block comes out of it. That happens for example when the block behind which the exception is thrown again is also on the way without an exception: IL can only pass an exception on from inside of a handler, so the generator gives that plan up ("exception that goes on outside of a handler"). If no other attempt gives a body either, the report shows the reason of the attempt without the plan, because the plan says nothing about the method. This needs handlers that are functions of their own, so it only works on Windows. A `foreach` loop over a structure in shared generic code ends with one more thing: the enumerator is copied into an object on the stack, and `Dispose` is looked up in the class of that object (`StackBox`). That is a call with the address of the copy, and it is only believed if the structure has exactly one method that can be meant. Unity 2020.3 has another form of that call, which is not read yet. Unity 2018.4 and 2020.3 make the same call of `throw;` and `throw e;`, so both come back as a `throw` with the exception.

The checker does not believe any of that. For every effect that both sides have, an exception has to go to the same handler on both sides, or out of the method on both sides, and every local that the handler reads has to hold there what the machine code has. In IL, that includes the order in which the blocks catch, the types, and what each `leave` and `endfinally` runs. Exception filters (`when`) become a `catch` with a test and a `throw;`.

On Windows, a function without an entry in the exception directory is a leaf function, which cannot have a handler. That is only believed if its code never calls another function and never changes the stack pointer (`LeafFunctions`), and a directory with blank entries is not used at all. Compilers also remove handlers around divisions, because they assume that a division never fails. So a division counts as proven only if its divisor cannot be zero (Android and Linux), or if the method does nothing else that could be observed (Windows).

With link-time optimization, C++ code of the runtime can be in generated code, together with a handler of its own. For now, that is known for one function: every iterator asks for the number of its thread, and `Thread.ConstructInternalThread` is in all of them. The binary has the function as a whole, too. `X86InternalCall` reads it there and compares it with the code of the method. If a place has exactly its instructions, except for the register that holds `this` and the place of one variable on the stack, if the handler has the same instructions as that of the function, and if nothing jumps into the middle, then it counts as a call of the function. Everything else stays a stub.

A destructor is a `try` block around the whole method with the call of the base class in its `finally` block. C# has no other way to write that call, so `FinalizerRules` accepts a finalizer only in exactly this form.

**6. Lifting** (`Native`, `Terms`). `NativeEvaluator` executes the method symbolically. Values are terms in a normal form, so equal values are the same object. Memory is divided into epochs: a call can change everything, a store through a reference can hit every field of the same type. What IL2CPP adds is recognized and left out, but only if it does nothing else: metadata guards, class initialization, null checks, write barriers, saved registers. The result is a list of effects (stores, calls, allocations, class initializations, null checks) and a return value. A register that nothing has set, a stack address, a pointer of the runtime or a reference used as a number must not occur in it.

`CalleeResolver` names the method behind a call. If several methods share the address, the evidence is, in this order: the `MethodInfo` that the caller passes, that the first call on a new object (or on `this` in a constructor) is one of its constructors, the types of the arguments, and that the caller cannot name the others. The methods have the same code, so none of the names would do anything else, but only one is in the source. If nothing tells which, the method stays a stub.

Calls through a pointer are resolved in `IndirectCalls`. An entry of the virtual table names the method that introduced it, and the call must pass the object and the `MethodInfo` of the same entry. For an interface, generated code searches the table in a loop and asks the runtime if it finds nothing; `InterfaceLookup` turns both ways into one entry and checks that they look for the same method of the same interface. MSVC often keeps the search and the call in a function of its own, which the lifter executes as a part of the caller (`Invokers`). The `Invoke` method of a delegate is recognized by the three fields that it uses.

A direct call of a method that can be overridden is only accepted as `base.Method()`, and only if no type in between has a member of the same name (`VirtualMethods`). If the native compiler puts an override into its caller, what is left is a call of the method that it overrides. C# has no name for that call: a cast would print `((Base)this).Method()`, which calls the caller again.

**7. IL generation** (`Emit`, `Calls`). `BodyPlanner` groups the effects into instructions that cause exactly these effects. A null check needs the member access that does it, and a class initialization needs its trigger. A constructor calls exactly one constructor of its base or its own class before its own code; if the native compiler has removed the call of an empty one, it is added again, but only if the machine code proves that it is empty (`CalleeSummaries`). Fields only get their values before that call if the type has no other constructor, because the decompiler could not move them back to the fields otherwise. Members that C# code at that place cannot name lead to a stub. So does a number that is not a number, unless it has the bits that IL2CPP gives to `float.NaN` and `double.NaN` (`NumberConstants`): C# has no other constant of that kind.

Branches become the `if`, `else`, loops and `switch` of the source because the blocks are written in the order in which a person would write them (`BlockOrder`, `LoopConditions`, `SharedTails`). ILSpy does the rest. Values that go from one block to the next get a local (`ParameterLocals`), and the type of that local comes from what the source does with it (`ParameterTypes`, `CastTypes`).

Native compilers copy small methods into their callers. `transform.position` is then the call of a private function, and `list[i]` is a check of a private field with an array access behind it. C# cannot name either from outside, so the call has to come back. `InlinedCallFinder` looks at the methods of the type whose private member is used, and tries each: its own machine code, with the arguments put in, has to do exactly what the caller does at that place. This also finds calls whose code spreads over several blocks (`RegionMatcher`), operators and constructors of structures, comparisons of strings, and the mathematical functions of the C runtime (`MathLibrary`). If several methods would fit, `InliningOrder` takes the same one every time.

Lambda expressions come back too. The generator writes the objects for their variables and the cached delegates in the form that a C# compiler uses, and `ClosureRules` and `CachedLambdaRules` check that form, because the decompiler puts a lambda expression there by the look of the code.

Two more things are repaired outside of method bodies. `LibraryImports` gives `extern` methods their `[DllImport]` back, which the metadata of IL2CPP does not have. `BackingFieldNames` names the fields of auto-properties after their properties again if an obfuscator gave both new names. Fields that Unity serializes keep theirs, because the assets use them.

The members that the instructions name stay the definitions of the module. An export still renames some fields behind properties and events, and a reference with a copy of the name would not follow.

**8. Proof** (`Proof`). `BodyChecker` evaluates the generated IL with its own evaluator and compares both sides. It also checks on its own that the IL is valid, that the constructor chain is right, that every added call is empty and that every member is accessible. If a body uses the accessor of an auto-property and the machine code uses the backing field, the code of the accessor takes the place of the call. Only then does the method get the body.

Branches and loops are proven from cut point to cut point. A cut point says: when the IL is at this instruction, the machine code is at the start of that block, and these locals hold these values. The generator claims them (`Witness`), and the checker shows for each one, and for every path through the IL behind it:
- the IL ends its path at another cut point or leaves the method. Every cycle of the IL has a cut point, or the body is refused;
- the machine code, followed along the same path through one or more blocks (`MachineWalk`), has the same effects in the same order, and arrives at the block of that cut point or leaves the method with the same result;
- the locals hold what the next cut point claims, once the arguments of the edge take the place of the parameters of the block, and the arguments of the method are unchanged;
- the facts that the next block states on entry (references that are not null, initialized classes, conditions that hold) are true on this way into it.

By induction, both sides then do the same forever, and one of them ends exactly if the other one does. A claim that is wrong can only make the proof fail. A block may have several cut points, if the IL has its code twice, or none, if it is reached only through the blocks before it.

If the generator puts a call in the place of copied code, the checker does what the machine code of the called method does (`WitnessedExpansion`, `CalleeReplay`). A call means the code of the callee with the arguments in place of its parameters, so this is right for every call, whoever claims it. A wrong claim makes both sides different.

A body of a generic method stands for all type arguments, but the binary has code for each group of them: one for all reference types, one for each value type that the game uses, and sometimes one for everything else. The body is generated from one instance and proven for each of the others (`InstanceWitness`). For that, the cut points of the first instance are carried over to the code of the other one. Where that fails, because the other code has another number of blocks or a value without a counterpart, a body with a loop is refused for that instance ("loop without a cut point"), also if it is right, and the method stays a stub. Unity 2020 and older list every instance that the game uses, also those that share their code. An instance that runs the shared code needs no proof of its own, and a method with more than 64 different codes stays a stub. If the code for everything else is not understood, the body counts only for the instances that the game names, and the report says so.

**Iterators.** The compiler turns an iterator into a class with one method that continues at the state it was in. Every method of that class is proven like any other. The decompiler then puts `yield return` back by the look of the code, so a proof of the IL alone is not enough. `IteratorFlow` follows all ways through `MoveNext` and allows `yield return` only if nothing changes with it, and `IteratorStartRules` checks the method that creates the object. If one of them finds a problem, the export shows the class as the compiler made it, which does the same and compiles. `async` methods work in a similar way but need rules of their own, which do not exist yet. They stay stubs.

`EngineLimits` bounds the work per method by counting it, never by time, so the result is the same on every machine and with any number of threads.

#### What a proof rests on

The checker proves that the IL does what the lifter says. This list has everything that it takes for granted. Whatever is on it needs a test against something else, and whatever is not on it is not trusted, above all the generator with its witness.

| What is believed | Where | Checked against |
|---|---|---|
| The code of the method is complete, and it has no exception handler that the tables do not name | `FunctionReader`, `ControlFlowGraph`, the unwind tables | Unwind information, symbol files |
| Which calls an exception handler protects, and what it finds in the registers: those that a call preserves, and the stack | `ElfHandlerTable`, `WindowsHandlerTable`, `HandlerFrames`, `BlockExceptions` | Handmade tables, runs of recovered and original bodies in which calls throw |
| A method whose machine code has nothing that can throw never throws, so it does not matter which handler is around its call. Compilers leave such calls out of the tables | `CalleeSummaries.NeverThrows` | Runs of recovered and original bodies |
| Only a call, a check of the runtime and an allocation can throw. Every exception is an object of a class derived from `Exception`, and one that nobody catches ends the method without anything else | `Effect.CanThrow`, `CaughtException` | Runs of recovered and original bodies |
| An exception runs the handlers from the inside to the outside, as in IL2CPP. The .NET runtime looks for a `catch` first and runs the `finally` blocks then, which only a filter could notice | `IlHandlerControl` | Generated C++ |
| The meaning of each machine instruction | `X86*Semantics`, `X86Conditions`, `NativeFlags` | The processor |
| What the lifter leaves out is work of the runtime: metadata guards, class initialization, null checks, write barriers, saved registers, stack protection | `IdiomPass`, `ThrowBlocks`, `WriteBarrier*`, `StackFrame` | Handmade code of every shape, original IL |
| The facts about the runtime: offsets, what a helper does, which functions never return | `Runtime` | Symbol files |
| The names: which method an address belongs to, which field an offset, which argument a register | `CalleeResolver`, `MetadataSlots`, `TypeLayout`, the calling conventions | Symbol files, generated C++, original IL |
| Every rule for terms is an identity for all inputs | `Terms` | Random inputs, computed with and without the rules |
| Fields of different types or names do not overlap, and a by-reference argument does not point into the frame of the method | `MemoryRules` | Nothing: unsafe code could break it |
| What changes memory: calls, static constructors and barriers can change everything, allocations and checks nothing. Other threads are ignored between two of these | `EffectRecorder` | Original IL |
| What holds when a method starts: `this` is not null, and the static constructor has run if calling the method runs it | `EntryFacts` | Generated C++ |
| The meaning of each IL instruction, and where IL2CPP runs static constructors | `IlEvaluator` and its parts, `EmissionRules` | The .NET runtime, generated C++ |
| Null checks in a row may come in any order, because all throw the same exception from the same state. A check that cannot fail on a path does not count, and a path ends at a check that always fails on it | `EffectComparer` | Unit tests, small changes to correct bodies |
| Without a handler in the method, a store to one of its variables may be on either side of a null check, and a store that nothing reads can be left out | `VariableStores`, `DeadFrameStores` | Unit tests, small changes to correct bodies |
| The functions of the C runtime that compute `sin`, `floor` and so on are the ones that the compiler ships | `MathFingerprints` | Code of the function, byte by byte except for addresses |
| The induction itself | `BodyProof`, `MachineWalk`, `IlPaths`, `PathConditions`, `IlCycles`, `EffectRepetition` | More than 2,600 small changes to correct bodies, of which only harmless ones may pass |
| Running out of memory or stack space and the time a method takes do not count | | Nothing |

That the C# text means the same as the IL is not part of the proof. The decompiler and the rules for what C# can say (`AccessRules`, `ConstructorRules`, `MemberRules`) are tested by compiling the exported source again and comparing it with the bodies (`SourceValidation`).

### Two processors

The lifter, the terms, the generator and the checker are the same for both processors. What differs is behind four types:

- `NativeInstruction` is an instruction with its meaning. `X86Instruction` uses the Iced decoder. `Arm64Instruction` uses a decoder of its own, `Arm64Code`, which follows the encoding tables of the manual and calls everything outside of them unknown.
- `RegisterFile` names the registers. ARM64 has no return address on the stack. It is in `x30`, and a method may only return or leave with a jump if `x30` has its first value again.
- `Arm64CallingConvention` places arguments: up to four equal floating-point fields go to vector registers of their own, other structures up to 16 bytes to general registers, larger ones are copied and passed by address, and `x8` holds the address for a large result. A callee keeps only the lower halves of `v8` to `v15`.
- `Arm64GeneratedCodeScanner` and `Arm64TraceSemantics` read the runtime and generated code for the facts of step 4.

Three things exist only on ARM64. Generated code finds metadata slots through a table that the loader fills and then write-protects, so the relocations of the file say what is in it. The status flags of a subtraction have the opposite carry. And a division by zero gives zero instead of an exception, so a division is only translated if the divisor cannot be zero.

### 9. Pattern matcher

`NativeMethodRecovery` was the only native recovery before the engine. It still runs for methods whose machine code the engine understands but for which it finds no body, and for all methods of macOS binaries, whose files the engine does not support. If the engine does not know what the machine code of a method means, nothing could be proven for it, so the matcher is not asked and its slow analysis is saved. It only knows x86-64, so on ARM64 a method that the engine gives up is a stub at once.

The engine reviews every body the matcher finds (`NativeBodyEngine.Review`):

| The review says | Result |
|---|---|
| The body is proven to do the same as the machine code | The body stays |
| Anything else: it does something else, or the checker cannot tell | The method is a stub again, and the report lists the body as refused, with the reason |

So on Windows, Linux and Android every body from native code is proven. Only on macOS do the matcher's own checks have to be enough.

**Eligibility.** Before analysis, a method is skipped if it:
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
| Base constructor | `CallVoid Base..ctor, this` | Parameterless constructor of the direct base type. Field initializers before it, only if the type has no other constructor; constructor statements after it, in native order |
| Base call | `CallVoid Base.M, this` | Override calling the overridden parameterless void method of a base type (`base.Awake()`), if no type in between has a member of the same name |

**Parameters.** Cpp2IL lists parameters out of order, so a parameter value is matched by the name Cpp2IL gives it. Cpp2IL also assigns parameters to registers with a simplified calling convention. That convention is wrong for struct parameters on non-Windows platforms (a `Vector3` uses XMM registers, not one integer register) and for parameters on the stack. So the register a value actually came from must equal the register the platform's calling convention gives that parameter:
- **Windows:** `rcx`, `rdx`, `r8`, `r9` or `xmm0`–`xmm3`, by position, with `this` first.
- **System V:** integer and floating-point registers counted separately.

A value is rejected if it is a struct, if a struct parameter comes before it on System V, if it would be passed on the stack, or if the method returns a struct, which can add a hidden argument.

**Calls and field reads.** The analysis can move a field read across a call, and the machine code check does not verify their order. So a method with a call may store fields, but it may not read any.

**Auto-properties inlined by IL2CPP.** IL2CPP inlines auto-property accessors, so native code reads and writes `<P>k__BackingField` where the source used `P`. Those accesses are mapped back to the property's getter or setter call. The backing field name is not valid C#, and this is the IL the compiler generated. A backing field without the needed accessor is rejected, except for stores in a constructor (get-only auto-properties).

**Machine code verification.** The method's bytes are decoded with Iced, and every memory write that is not to the stack is collected with its displacement and width. Every write must match an analyzed field store of exactly that field's size at that offset, and every analyzed store must have such a write. This catches a real failure of the analysis: one 8-byte store that initializes two adjacent fields, which the ISIL shows as a single field assignment with a reinterpreted value. Without this check, 4 of 157 recovered constructors in the test corpus were wrong; with it, none are.

**Emission.** IL is emitted with AsmResolver. Macros are optimized, and `ComputeMaxStack` must succeed; if it throws, the stub is restored. Calls to non-virtual methods use `call`, virtual setters and getters use `callvirt`, and base calls use `call`. This matches what the C# compiler emits.

Everything outside the accept-list is rejected. This is deliberate: Cpp2IL's general IL generator (`AsmResolverDllOutputFormatIlRecovery`) is not safe. It emits placeholder calls, drops operations and mis-assigns arguments. The corpus shows exactly these errors, for example `Spinner.Update`, where the analysis lost a multiplication and passed constants as `Transform.Rotate` arguments.

### 10. Fallback

```
Full reconstruction (Exact or High)  ->  safe method stub  ->  type shell (Just Make It Compile)  ->  diagnostic in the report
```

Each method is wrapped in its own `try`/`catch`. A failure restores the stub and is counted under "recovery failed", or under "internal error" if it happens in the engine. If the engine cannot read a damaged binary at all, no method gets a body from native code, because nothing could be proven, and the report says so. Assemblies are built independently by Cpp2IL. An assembly that fails to decompile keeps AssetRipper's existing behavior, so the other assemblies are unaffected.

### 11. Unity serialization check

`Level3Processor` runs after loading, for Mono and IL2CPP games. For every MonoBehaviour whose script belongs to a game assembly, it loads the serialized data with the recovered type. AssetRipper only accepts the load when the type's layout consumes **exactly** all of the serialized bytes, so a successful load proves the recovered fields match what the game serialized. The report lists:
- MonoBehaviours read exactly, of all checked;
- script types and their expected serialized fields;
- fields preserved, and fields in incompatible layouts;
- unresolved script types.

Serialized fields are never renamed, removed or added by Level 3.

### 12–13. Source generation and compile diagnostics

C# is generated by the existing ILSpy pipeline, with the language version AssetRipper chooses for the Unity version (`ScriptLanguageVersion`). That keeps old Unity projects free of syntax they cannot compile. At Level 3, `StrippedNameTransform` adds an alias such as `using Debug = UnityEngine.Debug;` where a name is only unique because IL2CPP removed the other type from the game, and calls are written with all their arguments. The decompiler would leave out those that equal the default value, and what is left can fit two overloads. Decompiler errors are collected from ILSpy into the report. In-tool compile validation with a C# compiler is not part of this change. Compile validation is done by importing the exported project in the matching Unity editor (see the validation matrix); that is the final validator.

### 14. Report

The report section "Level 3 method recovery" contains:
- the backend, instruction set, and whether native analysis was available, with the reason if not;
- methods per confidence class, per recovery pattern, and per stub reason;
- whether the engine supports the binary, each offset of the runtime with its status, and the proven functions of the runtime;
- how called methods were identified, and how many methods were given up at a limit;
- bodies that were refused, with the reasons;
- the serialization check;
- the decompiler errors.

Lists are sorted, so the report is deterministic even though bodies are filled in parallel.

## Confidence classes

| Class | Meaning | Produced by |
|---|---|---|
| Exact | Identical to what the compiler generated | Mono IL; compiler patterns |
| High | The IL is proven to do the same as the machine code. On macOS, whose files the engine does not support, a native method matched a verified shape. | `GameEngine`; `NativeMethodRecovery` |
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
| `ScriptRecovery/Level3/Level3OutputFormat.cs` | Cpp2IL output format: stub first, then compiler patterns, then native recovery in a second pass; per-method fault isolation; report |
| `ScriptRecovery/Level3/NativeBodyRecovery.cs` | Engine first, then the pattern matcher; a body that the engine cannot prove becomes a stub again |
| `ScriptRecovery/Level3/Engine` | `GameEngine` and `NativeBodyEngine`, the model of types and members, effects, stub reasons, limits |
| `ScriptRecovery/Level3/Terms` | Terms and their normal form |
| `ScriptRecovery/Level3/Runtime`, `Layout` | Binary readers, facts about the runtime, addresses of methods, metadata slots, layouts, calling conventions |
| `ScriptRecovery/Level3/Handlers` | `try` blocks, copies of `finally` blocks |
| `ScriptRecovery/Level3/Native` | Exception handler tables, meaning of x86-64 instructions, recognition of runtime code, lifter |
| `ScriptRecovery/Level3/Native/Arm64` | Decoder for ARM64 and the meaning of its instructions |
| `ScriptRecovery/Level3/Calls`, `Emit` | Callee resolution, accessibility, empty methods, planning and writing IL, calls in place of copied code |
| `ScriptRecovery/Level3/Proof` | IL evaluator and checker |
| `ScriptRecovery/Level3/StateMachines` | Decides whether an iterator is shown with `yield return` |
| `ScriptRecovery/Level3/NativeMethodRecovery.cs` | Eligibility, ISIL accept-list, type checks, machine code store verification, IL emission |
| `ScriptRecovery/Level3/CompilerGeneratedBodies.cs` | Exact compiler patterns |
| `ScriptRecovery/Level3/Level3Processor.cs` | Report completion, Mono handling, serialization check |
| `ScriptRecovery/Level3/Level3RecoveryReport.cs` | Confidence classes and thread-safe statistics |
| `ScriptRecovery/CompilerPatterns.cs` | Shared compiler pattern helpers (auto-properties, field-like events, state machines) |
| `Import/Structure/Assembly/Managers/Cpp2IlStaticCaches.cs` | Releases a loaded game from Cpp2IL's private static cache |
| `Scripts/StrippedNameTransform.cs`, `Scripts/StrippedNames.cs` | Aliases for names that are only unique in a stripped game |
| `Processing/Assemblies/NullRefReturnProcessor.cs` | Now also patches by-reference return stubs at Level 3 |
