# Fixes that make decompiled scripts compile

Obfuscators, Unity's linker and IL2CPP leave things in an assembly that the runtime accepts and C# does not. Eight small fixes repair them before or while the scripts are written, and four more repair the libraries of IL2CPP games. They are always on, need no Unity editor, and leave a game alone that has none of these faults. The code is in `Source/AssetRipper.Processing/Assemblies`, `Source/AssetRipper.Import/Structure/Assembly/Managers` and `Source/AssetRipper.Export.UnityProjects/Scripts`, the order in `SourceFixProcessors.cs` and `LibraryFixProcessors.cs`.

What is left after them needs a look at the compiler's messages. That is what [Project Repair](ProjectRepair.md) does.

## What they do

| Fix | Fault | Errors without it | Changes the output of |
|---|---|---|---|
| `AccessorNameProcessor` | An obfuscator gives a method the same name in a whole hierarchy, but every property and event a name of its own. Properties and events get the name of their accessors, and the accessors `get_`, `set_`, `add_` and `remove_`. If all properties of the hierarchy have the same name already, they keep it and only the accessors change | CS0115, CS0470, CS0534, CS0535, CS0738 | obfuscated games |
| `GenericTypeNameProcessor` | An obfuscator removed the number of type parameters from the name of a generic type (`Cache` in place of `` Cache`2 ``), and the decompiler does not find the type from another assembly | CS0246, CS0305 | obfuscated games |
| `AttributePropertyProcessor` | The linker removed the getter of a property that an attribute sets in its brackets, `[Command(Order = 3)]` | CS0617 | games with such an attribute |
| `PointerStubProcessor` | The empty methods of IL2CPP games store the null of an object in an `out` parameter that is a pointer | CS0234, CS0246, CS0269 | IL2CPP games with such a method |
| `AssemblyReferenceClosure` | An assembly definition named only the assemblies that the code uses, not those behind them | CS0012, CS0115, CS0208 | mode Decompiled |
| `SameSignatureProcessor` | Methods of one type that differ only in the result, or in `ref` and `out`. All but one get another name, for example `Read_String` | CS0111, CS0121, CS0663 | obfuscated games |
| `NestedTypeAccessProcessor` | A nested type is more hidden than a member that shows it. It becomes exactly as visible as C# asks for | CS0050 to CS0061, CS0703 | assemblies that become source |
| `EditorFolderNames` | A namespace such as `Game.Avatars.Editor` became a folder `Editor`, and Unity compiles the scripts below it for the editor. The folder is called `Editor_` now | CS0234, CS0246, only in Unity, and components without a script | `Assembly-CSharp` and `Assembly-CSharp-firstpass` of games with such a namespace |

`SafeFileName` is no fix for the compiler. The names of assemblies become the names of files and folders, and a library called `..\..\name` landed outside of the export. Such a name becomes `.._.._name` now. Names without `/`, `\`, `:` and the other characters that Windows forbids stay as they are.

### Libraries of IL2CPP games

The project gets the libraries of an IL2CPP game as DLLs in the mode Hybrid. Unity reads them with its own tools, and scripts are compiled against them.

| Fix | Fault | What happened without it |
|---|---|---|
| `EmptyAttributeTexts` | A text without letters in an attribute came back as `null` (metadata 29 and up) | `[MovedFrom("")]` in `Unity.XR.Interaction.Toolkit` became `[MovedFrom(null)]`. The tool that Unity runs on every library crashes on that, and Unity compiles nothing at all. In scripts, `[AddComponentMenu("")]` is right again |
| `ObjectAttributeValueProcessor` | A value of the type `object` in an attribute lost its type (metadata 29 and up) | The attribute could not be read, for example `[InputControl(minValue = -1f)]` in the Input System |
| `ClassLibraryKeyProcessor` | References to the class library have the key of the player, and the editor has another one | CS0012, types of `System` in a library are not the ones of the scripts |
| `InModifierProcessor` | `in` parameters and `ref readonly` results lost the mark that C# looks for | CS0570, the member cannot be used |

### What stays

`ObfuscationRepairProcessor` still handles what is left, for example the properties that implement one of an interface explicitly. The references to a backing field that it renames follow now, also in generic types.

## What they never do

- **They do not change code.** Only names, access, attributes and the operands that point to a renamed member change. The one exception is the pointer stub, which is no recovered code. A missing accessor is added as a new method.
- **They do not read a Mono game through for nothing.** Nearly every attribute has a property without a setter, so `AttributePropertyProcessor` used to read everything of every assembly to look for an attribute that sets one. That cost seconds, and AsmResolver writes what was read in another way, so every DLL of the export had other bytes. For a Mono game it now asks the stored bytes of the attributes in the files first (`AttributeNameSearch`): the name of the property and the name of the attribute type have to be there. The default export of the 2022.3 and 6000.0 Mono test players has the same files as without the fixes again, DLLs included. A Mono game that does need one of the fixes is read through as before, and then the bytes of its DLLs change too. IL2CPP games are not asked this way, because their assemblies are made in memory. With Repair Exported Project on, a Mono game is read through as before too: the repair compares code with the loaded assemblies, and on the 6000.0 test player one of its comparisons came out differently with assemblies that were not read (the scripts were the same).
- **A name that is also a text stays.** Unity finds the methods of a `UnityEvent`, an animation event, `Invoke`, `StartCoroutine` and `SendMessage` by name. If the code, a constant, an attribute, an animation event or the data of a component has a name as text, the member keeps it, and the error stays.
- **A property keeps its name if Unity saves the field behind it**, and a type keeps its name if a `MonoScript` names it.
- **The engine and the class library are left alone.** If a member implements or overrides one of theirs, it gets their name.
- A getter that comes back returns the field that the setter writes. If nobody knows the field, it throws. A setter only comes back if its field is known.

## Results

The assemblies of four games after Level 3, exported with these fixes in mode Decompiled and compiled with the compiler of Unity 2022.3.62f3 and its references. The count is without the fixes for the libraries, and the one without any fix comes from a prototype that exported the same assemblies. Fall Guys is counted without its 14 Sentry libraries, which define types of the class library themselves. Every assembly was compiled against the libraries of the game, so an error can also come from a name that the decompiler had to write in another way than the library has it. Fall Guys has 77 errors when each library that compiles takes the place of the one of the game.

| Game | Errors without the fixes | With them | Members with another name | Nested types with another access |
|---|---|---|---|---|
| Among Us | 155 | 35 | 1,189 properties, events and accessors, 17 methods | 0 |
| Among Us 3D | 697 | 51 | none | 0 |
| Fall Guys | 890 | 93 | 1,106 properties, events and accessors, 17 methods | 7 |
| Rec Room | 2,409 | 172 | 22,180 properties, events and accessors, 25 methods | 35 |

The list of operations of every method body (127,084 to 195,553 per game) is the same before and after each fix, except in the pointer stubs: 30 in Among Us 3D and one each in Fall Guys and Rec Room. No fix lost a reference.

Five builds of the test project were exported with and without the fixes and are the same in every file: Unity 2022.3.62f3 (IL2CPP and Mono), 6000.0.79f1 (IL2CPP) and 6000.5.3f1 (Mono) in the mode Hybrid, and 2022.3.62f3 (Mono) in the mode Decompiled. In the DLLs, only what the table above names is different, and one spelling: in three attributes of Mono builds (nine in Unity 6000.5) a generic type is written as `X[[Y]]` and no longer as `X[Y]`, which means the same. In the mode Decompiled, the IL2CPP builds of 2021.3.58f1 and 2022.3.62f3 differ in 31 scripts each, only in texts and values of attributes that were wrong before.

Among Us was also loaded from the game itself and not only from its assemblies: the same 35 errors, and no fix changed the operations of a method.

## Limits

| Limitation | Effect |
|---|---|
| Two methods that C# cannot tell apart keep their name if it is also a text | CS0111 stays |
| A text that contains a name, but is not equal to it, does not count | A game that builds member names out of parts would not find a renamed member. In an obfuscated game it would not find it in the original either |
| An assembly definition names all assemblies behind the used ones, not only those that the compiler really needs | More entries than in the original project |
| Unity before 2017.3 has no assembly definitions, so a folder `Editor` of any library counts there | Only the folders of `Assembly-CSharp` and `Assembly-CSharp-firstpass` get another name |
| Only nested types become visible | A hidden type at the top level that a visible member shows still makes an error |
