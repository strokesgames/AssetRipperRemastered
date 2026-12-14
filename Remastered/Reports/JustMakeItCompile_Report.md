# Just Make It Compile

"Just Make It Compile" is an export setting (a checkbox, off by default) that produces game scripts which keep their structure and Inspector data but contain no gameplay logic. The goal is a project that compiles on the first Unity import. It is independent of the Script Content Level and of "Restore Package Script References".

Settings page text:

> **Just Make It Compile.** Generate compile-safe script shells while preserving serialized fields, Unity component structure, and Inspector-facing data. Recovered gameplay logic is omitted: recovered method implementations are not exported while this option is enabled.

## What a shell keeps and what it removes

| Kept exactly (from the game's assemblies) | Replaced or removed |
|---|---|
| Every type, with its namespace, nesting, base type, interfaces and attributes | Method bodies: a safe default (no-op, default value, `out` parameters assigned) |
| Every field, including all serialized fields, with names, types, attributes (`SerializeField`, `SerializeReference`, `FormerlySerializedAs`, …) and accessibility | Static constructors are removed, so no game code runs when the editor loads the assembly |
| Method, property, event and indexer signatures, overloads, virtual, abstract, override, explicit interface implementations | Iterator methods become `yield break;` (an empty coroutine); `Task` methods return `global::System.Threading.Tasks.Task.CompletedTask` or `Task.FromResult(default)`, fully qualified so they compile without a `using` |
| Unity callbacks (`Awake`, `Start`, `Update`, `OnTriggerEnter`, …) as methods, so they still show up and bind | Closure, iterator and async state-machine classes that only the removed bodies used |
| Auto-property accessors and field-like event accessors, rebuilt exactly as the compiler generates them | Method bodies Level 3 recovered, in every assembly (see below) |
| UnityEvent persistent-call targets and AnimationEvent receiver methods | By-reference returns become `throw null` (there is no default reference before C# 11) |
| Enums, structs, constants, generic parameters and constraints | |

Structural repairs are applied only where C# cannot express the metadata, and every repair is listed in the report:
- `abstract` is removed from structs;
- explicit parameterless struct constructors are removed, because C# 9 cannot declare them and the implicit one remains.

Members that an IL post-processor added to the compiled game are removed from network behaviours. This is Netcode for GameObjects' post-processor:
- `__initializeVariables`, `__initializeRpcs` and `__getTypeName`;
- `__rpc_handler_*` and `InitializeRPCS_*`;
- the `__GEN` serialization helper type.

Unity runs the post-processor again when it compiles the project. In source, these members would exist twice, or override and use package internals that source code cannot reach. Lethal Company's export had 988 errors from them, and has 0 now. The report counts them as "IL post-processor members removed".

## Which assemblies become shells

Ownership is decided once, before anything is shelled (`ScriptAssemblyClassifier`, `ScriptRecoveryContext`). Package scripts are therefore never turned into fake game classes.

| Ownership | Shelled | Why |
|---|---|---|
| Game source (`Assembly-CSharp*`, game asmdefs, package samples imported into Assets) | Yes | This is the code being recovered |
| Unity package (catalog, prefixes, or any assembly the package index says a package defines) | No | Restored from the Package Manager if "Restore Package Script References" can restore it. Otherwise Hybrid and DLL modes export it as before. Decompiled mode exports the game's compiled DLL instead of decompiled source: decompiled package code often does not compile (the Input System's fails with CS8174 on Unity 2022.3, Cinemachine's with CS0103), and a shell would be a fake copy of the package. |
| Engine and framework (reference table, `UnityEngine.*Module`, IL2CPP's `__Generated`, `System.*`) | No | Unity provides them |
| Known third-party or unknown precompiled library | Hybrid and DLL modes: no, the DLL is exported as is. Decompiled mode: yes, as a compatibility shell. | A precompiled DLL already compiles. Decompiled library source often does not. |

Level 3's recovered bodies in assemblies that are not shelled, such as precompiled libraries exported as DLLs, are also replaced with stubs. The specification says recovered implementations are not exported while this option is on. Compiler-generated accessors are kept, as they are in shells.

## Callbacks and events

`SerializedCallbackCollector` reads, before anything changes:
- every UnityEvent persistent call (`m_PersistentCalls`) in every MonoBehaviour's serialized data;
- every AnimationEvent function name in every AnimationClip.

After shelling, it checks that every target method exists on the target type or a base type. A UnityEvent target that the build stripped gets an empty public method with the argument type of the serialized call mode (void, int, float, string, bool or `UnityEngine.Object`), so the event binds again. Dynamic-argument targets that are missing are reported, not invented.

## Iterators, async methods and constructors

- **Iterators.** `ShellBodyTransform` runs inside ILSpy and turns `return null;` into `yield break;` for `IEnumerator`/`IEnumerable` methods of shelled assemblies, so `StartCoroutine(Run())` works and runs nothing. A method that cannot be an iterator keeps `return null;`: one with `ref`, `in` or `out` parameters, pointers or ref structs.
- **Async methods.** They return a completed task, so `await` works.
- **Constructors.** They keep their chaining to a base constructor, so `new` still works and Unity can create components. Field initializers are not kept: they are behavior, and serialized values come from the scene data anyway.

## Fault isolation

- Each module is shelled independently. A failure is reported, and the other modules are unaffected.
- Callback collection catches its own failures.
- The report lists every shelled assembly with the reason.

## Pipeline position

```
Load → Level 3 report (if Level 3) → Just Make It Compile → NullRefReturnProcessor → … → export (ILSpy with ShellBodyTransform) → report
```

Package classification happens when the script recovery context is created, which is before shelling, as the specification requires.

## Report

`AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` and `.json` contain:
- each assembly, its ownership, whether it was shelled, and why;
- the number of types, serializable types, serialized fields, Unity callbacks, accessors, iterators, async methods and `out` parameters kept or stubbed;
- the static constructors and compiler-generated types removed;
- the UnityEvent and AnimationEvent targets found and added;
- the structural repairs and warnings.

The missing-script scan of the exported files is part of the same report.

## Results

Details are in `ScriptRecovery_ValidationMatrix.md`. In short:
- **Corpus:** all 44 Just Make It Compile configurations of the final matrix compile on first import, with 0 errors and 0 missing scripts. That covers Unity 2021.3, 2022.3, 6000.0 and 6000.3; Mono, ARM64 and x86-64; Levels 2 and 3; Hybrid and Decompiled modes; and with and without package restoration. Game fields were preserved at 1.0, UnityEvents at 9/9 and AnimationEvents at 4/4. Without the setting, Decompiled mode fails on every Unity version, with 2 to 9 errors in engine and package code.
- **Real games, with package restoration also on:**
  - Dictators, Content Warning and Lethal Company compile. Lethal Company has 49 errors without the settings.
  - Shift At Midnight's 16 game-code errors are gone. 3 remain in a restored package's editor code (see the limitations).
  - Among Us keeps the 1 error it has without the settings: an engine type the game's assemblies lack makes a name ambiguous.
- **Scale, on the Unity 2022.3 x86-64 corpus:** 3 assemblies, 94 types and 178 serialized fields kept, 308 methods stubbed, in 63 ms.
