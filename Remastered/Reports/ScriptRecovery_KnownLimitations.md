# Script Recovery: Known Limitations

This covers the limitations of the three script recovery features as delivered: Script Content Level 3, Just Make It Compile and Restore Package Script References. It also lists problems found during validation that are outside these features. Those are documented here, not fixed, except the two in decompiled multiplayer code, which the decompiler now rewrites.

## Script Content Level 3

| Limitation | Why | Effect |
|---|---|---|
| Native method recovery only on x86-64 builds for Windows, Linux and Android and on ARM64 builds for Android (on macOS Intel only the simple patterns) | The engine that translates machine code knows the instructions and calling conventions of x86-64 and ARM64, and the PE and ELF file formats. It does not read Mach-O files yet, so games for iOS and Apple silicon are not covered. | On 32-bit ARM, WebGL, iOS and other 32-bit games, Level 3 rebuilds compiler-generated members exactly and stubs every other method. The report states the reason. |
| Some kinds of code have no translation yet | `async` methods, volatile fields, `unsafe` code, a `try` block or a loop inside of a `finally` block, and a few others are recognized, but there are no rules for them | The method is a stub, and the report has the reason. In six games, 64 % to 91 % of all methods have their body. |
| Exception filters (`catch ... when`) come out as a `catch` with a test that throws the exception again, and some `finally` blocks as a `catch` that passes the exception on | IL2CPP has no filters, and native compilers bring the copies of a `finally` block together with other code. The body does the same, but it is not written the same way | The body is proven, only the form differs |
| Methods with exception handlers in a form that generated code normally does not have are stubs | The tables of the compiler say where an exception goes. If they are damaged, catch anything but exceptions of IL2CPP or protect code that is no call, nothing can be proven | Stubs, also if the pattern matcher finds a body |
| Divisions are only translated if they cannot fail, or on Windows if the method does nothing else | Native compilers assume that a division never fails and remove handlers around it, so nothing would show that one was there | On Android and Linux, a method that divides by a parameter is a stub |
| The name of a called method can be another one than in the source | Windows linkers fold functions with the same code, and small methods are copied into their callers. The passed `MethodInfo`, the argument types, the way the result is used or the position in a constructor often name the right one. If not, one of the methods that do exactly the same is taken, always the same one. If two methods of a script could be meant and one of them is no property, the caller is a stub. | The body does the same, but it can say `ReInput.isReady` where the source has `ReInput.initialized` |
| Code that the native compiler took from another method only becomes a call again if exactly that code is found | Private members and backing fields cannot be named from outside, so something has to take the place of such code. A method whose copy was changed by the compiler, for example because an argument is a constant, is not always recognized | Stub with the reason "inaccessible member", the most common one in Fall Guys and Among Us 3D |
| A constructor that calls another folded method with the same code as its empty base constructor can show the base constructor instead | The native compiler removes the call of the empty base constructor, and the call that is left then looks like it. Both have the same machine code. | The body does the same, but a call of an empty method can be missing in the source. Not seen in any comparison with original IL. |
| No Medium or Low confidence output | The rule "never invent semantics" | Methods that could only be guessed are stubs, with the reason in the report |
| A generic body is only compared with the code of the instances that the game names | One body in C# stands for all type arguments. The code for reference types, that of every instance with its own code and the shared code for all types have to do the same. The shared code is often not understood, and it is left out if nothing in the metadata uses it. | The body does the same for every instance that the game names. Nothing is proven for one that only reflection makes. The report calls such a body a translation "for all instances that the game names". |
| A call that skips an override gives a stub | The native compiler can put the override of a base type into its caller. What is left is a call that C# cannot name: `base` means the override, and a cast calls the caller again. | Stub: 2 methods of Among Us 3D that only the pattern matcher translated, one of them as endless recursion |
| Numbers that are not a number give a stub, unless they are `NaN` | C# has one such constant, and IL2CPP one set of bits for it. A mask with all bits set, read as a `float`, would become another number. | Stub: 2 methods in Fall Guys |
| The decompiler only knows the overloads that are in the game | IL2CPP removes unused methods, and the project has them again. A call for which the decompiler leaves out a conversion could then mean another overload. | Rare. In four games that were compiled against the full libraries, a few calls with `null` were ambiguous, such as `new SortedDictionary<string, T>(null)` |
| String literals that contain U+FFFD give a stub | The metadata has this character in place of one that it cannot store | Stubs |
| Local variable names are lost, and constants are folded | The machine code has neither | `num`, `flag` and calculated values |
| The form of the source is not always the original one | The machine code does not say how the source was written | `foreach` over a list comes back as `GetEnumerator`, `MoveNext` and `finally`, and over an array as a loop with an index. Some loops are `do … while` with an `if` around them, and `HasValue` can be `!x.Equals(null)`. The body does the same. |
| An iterator can lose its code although the method that starts it has a body | Both are different methods in the game, and only one of them could be translated | The source shows an empty iterator (`yield break;`). The report counts the class of the iterator as a stub. The start of such an iterator counts as recovered. In the six games of the final report that is at most 0.3 % of all methods. |
| `yield return` is only written if it certainly means the same | The decompiler puts it back by the look of the code and does not check it | Iterators whose class has a name from an obfuscator, and a few others, are printed as the class that the compiler made of them. They do the same. |
| Structures with an explicit layout have no known layout | Nothing in the binary says how a union is laid out | Methods that use `Color32`, `decimal` and similar types can be stubs |
| An export alone does not say if its scripts compile | No C# compiler is part of AssetRipper | [Project Repair](ProjectRepair.md) compiles them with the compiler of an installed Unity editor and repairs what does not compile. It is off by default |
| No name recovery beyond metadata | IL2CPP metadata keeps the original names unless the game is obfuscated, and inferring names would be a guess | Obfuscated names stay obfuscated |
| Validation against original IL uses builds of test projects | Real games have no original IL | All recovered corpus methods do what the original does, and they were also run next to the original. In real games, every body from native code is proven against the machine code, except on macOS (Intel), and the recovered scripts of four games were compiled. |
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
| The atlas of a dynamic TMP font asset that still holds characters is an image file | Corpus for Unity 2022.3, `CorpusConsola SDF` (42 glyphs) and `Anton SDF` (2 glyphs) | The characters in the atlas are there, but the image is not imported as the Alpha8 texture the font asset was made with. Unity 2022.3 does add characters to these fonts (42 to 45 and 2 to 8 glyphs), but into a texture that stays BC7. Whether the new characters look right was not checked. Atlases without characters are not affected, see [below](#empty-font-atlases). |
| Folder loading ignores APK files | Headless and GUI "Load Folder" with a folder containing only an APK | Nothing is loaded. Opening the APK as a file works. |
| Editor-only renderer settings (`m_StitchLightmapSeams`, `m_PreserveUVs`) and transform hints are not in builds | Every export | Defaults are used. Expected for builds. |
| Decompiled mode emits package source that does not compile | Corpus, Unity 2022.3, Decompiled mode without the new settings: the Input System's `InputActionRebindingExtensions.cs` (CS8174, twice) | The project does not compile. With Restore Package Script References the package is restored. With Just Make It Compile it is exported as a DLL. |
| Decompiled mode decompiles IL2CPP's `__Generated` assembly and Unity 6 engine modules missing from AssetRipper's reference table, such as `UnityEngine.UnityConsentModule` | IL2CPP and Unity 6 Decompiled exports | CS0106 (`abstract` struct) and CS8773 (parameterless struct constructor) errors. When one of the new settings is on, these are treated as the engine assemblies they are and are not exported. |
| The Debug build stops on a `Debug.Assert` in sprite processing | Shift At Midnight Demo | `SpriteProcessor` assigns a sprite's main asset twice. The Release build ignores the assertion and exports normally. |
| The game's IL2CPP metadata is encrypted | Animal Company (ships EasyAntiCheat; `global-metadata.dat` does not start with IL2CPP's signature, and Cpp2IL reports a failed magic number check) | No scripts are loaded ("Unknown" backend). The log explains it in one warning after Cpp2IL's exception ("IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with ... instead of IL2CPP's signature AF 1B B1 FA"), and the script recovery report names the same cause. Unencrypted Unity 6000.3 IL2CPP builds read fine. Its PlayerSettings is read with the corrected Unity 6 layout described in [Unity6PlayerSettings.md](Unity6PlayerSettings.md). Package restoration still works from the MonoScripts. |
| Asset GUIDs and `timeCreated` stamps differ between two exports of the same game | `AssetExportCollection` uses `UnityGuid.NewGuid()` | Exports are not byte-identical. Scripts, the manifest and the recovery report are. |

### Empty font atlases

TextMesh Pro clears its dynamic font assets when a player is built, and fills them again when a text needs a character. What is left of the atlas depends on the TextMesh Pro version that cleared it, not on the scripting backend. Font assets that were already empty keep the size they had, so a Unity 6 game can contain both sizes:

| Font assets | Atlas in the player | Where seen |
|---|---|---|
| Dynamic, emptied by TextMesh Pro 1.4 to 3.0 | 0x0 pixels, no image data | People Playground (2020.3), Lethal Company, Shift At Midnight, Among Us 3D (2022.3), Dictators (6000.0), and the corpus for 2021.3 to 6000.3 |
| Dynamic, emptied by the TextMesh Pro in uGUI 2 | 1x1 pixel, one byte | Content Warning (14), Scam With Your Friends (16), Dictators, MR DONALD, Gorilla Tag (1 each), and the corpus for 6000.0 and 7000.0 |
| Dynamic with characters, or static | Full size | Most games |

All of them are readable Alpha8 textures without mipmaps, with the data inside the texture and not in a `.resS` file. TextMesh Pro 3 resizes and fills an atlas when its width or height is 0, the one in uGUI 2 when it is 1 or less.

An atlas of 0x0 pixels used to get no file at all, so the font asset and all of its materials pointed at a GUID that no file had. An atlas of 1x1 pixel became an image, which Unity imports as RGBA32 instead of Alpha8. Both are now written as native Unity textures (`.texture2D`) with the same content Unity stores for such an atlas inside a font asset, so the references resolve and the atlas keeps its size, format and readable flag. UI Toolkit's `FontAsset` has the same fields and is handled the same way.

This was checked in Unity 2022.3.62f3 and 6000.0.79f1 with exports of the Mono corpus builds, the new exports both with the TextMesh Pro package restored and with its assemblies. Every font asset was asked for six characters, and a text with them was laid out:

| Emptied font assets | Before | Now |
|---|---|---|
| 0x0 pixels: 5 in 2022.3, 2 in 6000.0 | `MissingReferenceException`, no characters | Atlas filled at 512x512 or 1024x1024 as Alpha8, the text gets its mesh |
| 1x1 pixel: 5 in 6000.0 | The text gets its mesh, but the atlas grows as RGBA32 and only a quarter of the pixels are filled, so the characters are incomplete | Atlas filled at 1024x1024 as Alpha8, the text gets its mesh |

The check compares the atlas and the mesh and does not look at a rendered picture.

| Texture | Export |
|---|---|
| 0x0 pixels, without image data | Native texture, whether a font asset uses it or not. The empty texture of a legacy font stays a part of the font file. If the game does not contain that font's file, it is a native texture too. |
| 1 pixel wide or high, readable, and the atlas of a dynamic font asset | Native texture |
| 1 pixel wide or high, anything else | Image, as before |
| Has a size, but no image data | No file, as before, because the pixels are lost. None of the games above has a texture like that. |

When a texture cannot be exported, the log now says why: the game stores no image data for it, its resources file is missing, or that file is too short. Before, all of these were a missing file or a failed conversion.

### Why IL2CPP scripts did not load

When an IL2CPP game ends up with no scripts, `Il2CppMetadataInspector` (in `AssetRipper.Import`) reads the header and the length of `global-metadata.dat` and logs one warning with the cause, followed by what it means: script code and most MonoBehaviour data are not recovered, and every other asset exports normally. The load itself is unchanged. Nothing is inspected when script import is off (`ScriptContentLevel: Level0`) or the game is a Mono or CoreCLR game, and the script recovery report follows the same rule. The causes it names:

| Cause | How it is recognized |
|---|---|
| Missing | The IL2CPP binary (`GameAssembly.dll`, `libil2cpp.so`) is there, but the metadata file is not. Such a game is not treated as IL2CPP, so this warning is the only sign of it. |
| Could not be read | The file exists but cannot be opened. |
| Encrypted or obfuscated | The file does not start with IL2CPP's signature `AF 1B B1 FA`. The warning shows the four bytes found instead. |
| Unsupported version | The signature is right, but the version is outside the versions Cpp2IL reads (23 to 108, and 112). |
| Truncated | The file is shorter than its header, or than the end of the last section its header describes (pairs of offset and size before version 38, triples of offset, size and count from version 38). |
| Damaged or modified | The header size does not fit the version's layout, or a section has a negative offset or size. |

A header that passes these checks is not blamed, so nothing is logged when the failure lies elsewhere, such as an encrypted binary or metadata whose contents, not its header, were changed. On the corpus (2021.3, 2022.3, 6000.0 at version 31 and 6000.3 at version 39) and on two Steam IL2CPP games, every metadata file reads as complete, and the same files cut by one byte read as truncated.
