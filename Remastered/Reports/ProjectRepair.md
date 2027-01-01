# Project Repair

The scripts of an exported game often have errors: names that two types share, members that Unity's linker removed, constructors that C# writes in another way. One error is enough, and Unity compiles nothing. Project Repair compiles the exported scripts with the C# compiler of the installed Unity editor, repairs what does not compile, and repeats that until there are no errors or nothing helps any more. Then it compares every method with the one from before the repair. A repair that changes what the code does is taken back.

It is off by default. No code of the game runs, and Unity itself only starts if you allow it.

The errors that the export used to make itself are fixed for everybody, without this feature. They are described in [SourceFixes.md](SourceFixes.md).

## How to use it

You need a Unity editor on the same computer. The one with the version of the game is best, and the newest patch of the same `major.minor` is taken if that one is missing. No license is needed for the compiler alone.

- **After an export:** open View > Commands. The box "Repair Project" has the folder of the last export already. Load the game with the same settings if you come back later, because the program decompiles its types again.
- **With every export:** turn on "Repair Exported Projects" on the Additional Features tab. Do it before you load a Mono game, because then the program reads the whole game while it loads, and the comparison can follow a few more methods. The repair is a job of its own that starts when the export is done, so cancelling it never costs you the export.
- **Another editor:** "Unity Editor" on the same tab takes a folder, for example of another version. The result then says that errors can come from the other version.
- **Scripts of the game as source:** the script format decides what there is to repair. Hybrid has the game's own code as source and its libraries as DLLs. Decompiled has everything as source and more errors. Without scripts there is nothing to repair.

Pause, resume and cancel work like during an export. Until the last step everything is written into a folder of its own, so the project stays byte for byte the same if you cancel or if something fails.

### Let Unity check it

"Then Let Unity Open the Scripts" (`CheckRepairWithUnity`, off by default) adds the last proof. Unity opens a copy with only the scripts, the libraries and the settings, never the project itself. This runs the parts of the scripts that are made for the editor, with your rights. **Only allow it for a game that you trust.** If Unity finds more errors, they are repaired too, with at most three starts.

### HTTP

| Request | What it does |
|---|---|
| `POST /Export/Repair` with `Path`, optional `UseUnity=true` and `EditorPath` | Repairs the export in this folder. It answers when the repair is over. |
| `GET /Export/Repair/Report` | The last report as JSON, the same text as in `RepairReport.json` |
| `GET /Export/Repair/Editors` | The installed editors and the one that would be used |
| `GET /Export/Status`, `POST /Export/Pause`, `/Export/Resume`, `/Export/Cancel` | As for exports. `repair` in the status has the outcome. |

The outcome is `Compiles`, `CompilesInUnity`, `ErrorsLeft`, `RefusedByUnity` or `NotRun`, always with a sentence that says why.

## What it writes

Everything is below `AuxiliaryFiles/ProjectRepair` in the export:

| File | Contents |
|---|---|
| `RepairReport.md` | What was changed, for people: each lost body or member with the message of the compiler and why nothing smaller helped, then everything that was only written in another way, and every method that looks different from the one in the game, with the difference |
| `RepairReport.json` | The same for programs, and the names of all methods that the comparison could not decide |
| `Before` | The scripts as the export wrote them. Copy them over the project to undo the repair |
| `RepairJournal.json` | Which files were changed. A second repair starts from `Before`, and a script that you changed yourself is never touched |

If you edit one of the scripts while the repair runs, nothing is saved, and the message names the script. Two programs cannot repair the same project at the same time.

A body that could not be saved is a stub, and the recovered code stays above it as a comment, together with the message of the compiler.

## How it works

1. **Arguments.** The program finds out itself what Unity would give to its compiler: the libraries of this version, the modules in the manifest, the assembly definitions, the unsafe flag and the symbols. For Unity 2020.3 to 7 they are the same as the lists that Unity wrote itself. The list for 2018.4 has a few modules that Unity's own one lacks, and 2019.4 was not compared.
2. **Compile and repair.** The scripts are opened as syntax trees of the decompiler, which knows which type each name means. In every round an assembly gets the gentlest repairs that fit anywhere in it, and is compiled again.
3. **Compare.** The methods of the compiled assemblies are compared with those of the game from before the repair, by the same engine that proves the bodies of Script Content Level 3. Nothing runs for that.
4. **Unity**, if allowed.
5. **Save**, all files or none.

The repairs, from gentle to harmful:

| Level | Examples | What it means for the code |
|---|---|---|
| Reference | An assembly or a module that is missing in the definition or in the manifest | Same code |
| Spelling | An alias for an ambiguous name, a cast that the game has too, an extension method with its class, the first value of a variable, `: this()`, a call of the base constructor | Same code, and the comparison has to show it |
| Declaration | A member that an interface asks for and the linker removed, `override`, `!=` for `==`, wider access, a constraint | Same code, or a new member that nothing in the game calls |
| Body | The body of one method becomes a stub | Lost, and listed |
| Part | An attribute or the first value of a field becomes a comment | Lost, and listed |
| Member | One member becomes a comment | Lost, and listed |

The last three only come when nothing else fits, and only when the assemblies below are compiled, because many errors come from the game's own library standing in for a source that is not ready yet. If an assembly does not compile in the end, it gets back everything that was taken away, so nothing is lost for nothing.

Three things are never removed, and an error stays in their place: a field that Unity saves, a method that an asset calls, and a member that other code uses. A type is never removed at all. An `override` and a member of an interface are only emptied, because without them the code would compile and call another method.

## The code has to do the same

Zero errors are worth nothing if the logic is gone, so this is a part of the program and not only of its tests. After the repair, every method is one of these, and the report has the numbers:

| Result | What happens |
|---|---|
| Proven the same, or the same everywhere it was compared | It stays |
| The comparison cannot decide, but the method uses the same members, the same texts and the same larger numbers | It stays. If a repair touched it, the report names it. Whole numbers up to 64 and the order of the statements are not looked at here, so this is no proof |
| Different | The repair is taken back and never tried there again. Another one follows, and at the end the stub |
| The comparison cannot decide, but it saw a difference before a call led into code that it cannot follow | The method is written more exactly, as for a different one without a repair. If the answer stays the same, it goes back to how it was, and the message and the report name it |
| Different, and no repair changed the method | See below |
| Empty before the repair | Counted |

A method can also be different without any repair and without an error. The class library of the editor has more methods than the one of an older game. If a game has its own extension method `TryDequeue` for queues, C# takes the new one of the class library and says nothing. The comparison notices it, and such a call is written with its class. In Mono games the decompiler writes `0f - x` for `-x`, which is another number for zero, and that is corrected in the same way. The same goes for a call that gets another overload (`Random.Range` with whole numbers), and for two references that the game compares as objects while the real class has an operator for it. What is still different after that is in the report, each method with what is different, and the message says how many there are. It can come from the export, or the comparison did not understand it.

## Results

Real games, exported and repaired with the published Windows program. The first four games are IL2CPP games on Script Content Level 3, the last two use Mono. Textures and sounds were left out of the input, everything else is the whole game. Errors are those of the first compilation. The four columns on the right count the methods that had code before the repair.

| Game and mode | Errors before | After | Lost | Proven the same | The same where compared | Not decided | Look different |
|---|---|---|---|---|---|---|---|
| Rec Room, Decompiled | 93 | 0 | 6 bodies, 2 attributes | 93,538 | 4,472 | 1,548 | 15 |
| Rec Room, Hybrid | 19 | 0 | 2 bodies | 67,425 | 2,563 | 698 | 8 |
| Among Us, Decompiled | 29 | 0 | 1 body | 41,822 | 2,298 | 537 | 0 |
| Among Us, Hybrid | 1 | 0 | nothing | 29,036 | 910 | 371 | 0 |
| Among Us 3D, Decompiled | 128 | 0 | 52 attributes | 30,061 | 940 | 187 | 0 |
| Among Us 3D, Hybrid | 0 | 0 | nothing | 108 | 5 | 0 | 0 |
| Fall Guys, Decompiled | 503 | 418 | 8 attributes, 3 members without code | 78,194 | 2,872 | 412 | 15 |
| Fall Guys, Hybrid | 3 | 0 | nothing | 1,685 | 51 | 7 | 0 |
| Content Warning, Hybrid | 0 | 0 | nothing | 7,639 | 67 | 138 | 0 |
| Lethal Company, Hybrid | 0 | 0 | nothing | 7,295 | 275 | 1,132 | 2 |
| Test project (Mono), Unity 2021.3, Decompiled | 5 | 0 | 2 bodies | 15,246 | 236 | 391 | 6 |
| Test project (Mono), Unity 6000.0, Decompiled | 6 | 1 | 2 bodies | 15,622 | 245 | 415 | 9 |
| Test project (Mono), Unity 6000.3, Decompiled | 41 | 5 | 17 bodies | 20,452 | 415 | 566 | 27 |
| Test project (Mono), Unity 6000.5, Decompiled | 50 | 36 | 6 bodies | 29,914 | 310 | 585 | 87 |

The rows for Rec Room and Among Us in the mode Decompiled are from the newest program, and that export of Rec Room has about 3,300 more methods with code than the one before. The row for Unity 6000.0 is a few hours older. The others were measured before the last changes of the comparison and of the repairs. Calls of the class library that the comparison cannot follow count as "not decided" now and no longer as "proven" in some cases, so a new run can have a few more of those.

- The **test project with Unity 6** does not reach 0 errors in the mode Decompiled. What stays are modules of the engine and libraries that become source there. With 6000.0, 11 more bodies in one script of the Input System were lost until the repair learned that a type of the editor can hide the one that is meant. 6000.3.1f1 was compiled with the editor of 6000.3.30f1, whose TextMeshPro is another one.
- **Rec Room** was made with Unity 2019.4.26f1 and compiled with 2020.3.48f1. Five of the six bodies that it loses use `XRDevice.model` or `Boundary`, which 2020.3 does not have any more. The sixth is the `MoveNext` of an iterator in `ParallelWorkQueue`: it calls a lambda method by a name that the class does not have. In 29 of the methods that are not decided, the comparison saw a difference behind a call that it cannot follow. Writing them more exactly did not settle it, so they were put back as they were, and the message and the report name them. Seven of them switch over a text, which every compiler does with its own numbers, and most of the others are in the libraries BouncyCastle, Json.NET and SteamVR. They were not read one by one. The two attributes are `[ComImport]` without the `[Guid]` that no player keeps.
- **Among Us** loses the constructor of `TypeConverterOptions`: it calls a method of `Assembly-CSharp` that its library cannot see. Two repaired methods are among the 537 that are not decided, and in 9 of the 537 the comparison saw a difference behind a call that it cannot follow. The message says both.
- **Among Us 3D** had 49 attributes in `AssemblyInfo.cs` that Unity's Burst had written, and three that name the class of an iterator. They are comments now.
- **Fall Guys**: all errors that are left are in the libraries of Sentry, which bring types of the class library along. In the mode Hybrid they are DLLs and make no trouble.
- **Fall Guys, Decompiled** also has five repaired methods that were not compared, because their assemblies still have errors. The 15 that look different were only counted and not read.
- **Content Warning** and **Lethal Company** have no errors. The two methods of Lethal Company that look different are a false alarm: the game loads two numbers and throws them away. Six and four calculations were written as `-x`, because the decompiler had made `0f - x` of them, which is another number for zero.

Unity itself opened a copy of the scripts of five exports of these games and compiled all assemblies at the first start. Rec Room in both modes is the export of the table. The others were made some hours earlier with older versions of the same program, and Unity was not asked again about the newer ones:

| Export | Unity | Assemblies |
|---|---|---|
| Rec Room, Decompiled | 2020.3.48f1 | 87 |
| Rec Room, Hybrid | 2020.3.48f1 | 3 |
| Among Us, Decompiled | 2022.3.62f3 | 30 |
| Among Us 3D, Hybrid | 2022.3.62f3 | 2 |
| The IL2CPP test project, Decompiled | 2022.3.62f3 | 12 |

Without the fixes for the libraries, Unity refuses the export of Among Us 3D before it compiles anything (see [SourceFixes.md](SourceFixes.md)).

The repair took between 22 seconds and 15 minutes per game on a PC that was busy with other work, and 17 seconds for the test project. The game has to stay loaded, so the memory is what the game needs and one to three gigabytes more: 3.5 GB in Among Us, 8.7 GB in Rec Room.

## How it was tested

- Unit tests make small games with each fault, look at the error of the compiler first, repair, compile again and compare the instructions with those from before. Others cover the loop, the review of the logic, saving, the cancel in every phase, the lists of libraries for each Unity version, the web routes and the page.
- Rec Room was checked further, because it lost the most in the first versions. A second, slower comparison with its own compiler looked at the repaired scripts and at the bodies from before the export changed any name: 92,100 methods are the same, 3,835 did the same everywhere they were compared or run with random values, and 514 are not decided. None is missing, and the five that the report calls emptied are the only ones without their code. Eighteen look different. No repair had touched any of them, and each was read: seven use the time or the number of an object, which is another one in every run, three call something that Unity 2020.3 has in another form, three set their first values in another order, two throw an exception at another moment, one lost a cast in the decompiler, and two are not understood by the comparison. These numbers are from an earlier export of the day. The export of the table was compared in the same way, but without the runs with random values: 93,965 methods are the same, 4,923 did the same everywhere they were compared, 770 are not decided, none is missing, and the six that the report calls emptied are the only ones without their code. Eleven look different, and no repair had touched any of them. Ten of them looked different in the same way in an earlier export of the day. The eleventh, `SCrypt.SMix` of BouncyCastle, asks an array for its length where the game asks for its first index, and was not read further. One library that the export writes as scripts, `System.Runtime.CompilerServices.Unsafe`, has no counterpart among the recovered assemblies and was left out of this comparison. In Unity 2020.3.48f1, 54 pieces of its gameplay ran in the repaired project of the table on made-up values, such as bowling and disc golf scores, timers, circuits and equipment. 53 gave what the machine code of the game says. The last one writes into a `Text` of Unity's UI library, which Level 3 leaves empty.
- With real editors: the test project was built with four Unity versions and repaired twice each time, and the second repair gave the same files byte for byte. A cancel in four phases left the project byte for byte as it was. Wrong folders, network paths, another version of the editor and a script that somebody had changed were tried in the published program.
- A review with 44 small games and 538 changes that were planted into the repaired scripts of a real game found two ways to hide a change, which are closed now: a method of the class library that only throws made everything behind it look proven, and an added `!=` was called by comparisons that only meant the reference. In the game's own assembly, about a quarter of the planted changes come back as "not decided" and not as "different", so read that number as what it says.
- A second review with 37 more small games found that such a "not decided" could hide a difference that the comparison had seen itself: behind a call like `Split` or `int.Parse`, a lost cast in `n = (byte)(n + 1)` stayed lost, and the message said nothing. Such methods are repaired like different ones now, or named. It also found that `[NonSerialized]` was put on fields of classes that Unity never saves, which is only done for Unity's objects and serializable types now. Three of its findings are not repaired, and the message names the methods in each of them: a first value of a field that the compiler understands in another way, `return n = (byte)(n + 1)` with the value used, and a type of the game that a type of the editor hides without an error. Its planted change in `PlatformConsole.Use` of Among Us, which one comparison called the same, was not run again with all methods compared.
- With the settings off, an export differs from one without this feature only in what [SourceFixes.md](SourceFixes.md) describes.

## Limits

| Limitation | Effect |
|---|---|
| A library that defines types of the class library itself does not compile as source | Errors stay, and nothing in it is changed for the worse. The mode Hybrid has it as a DLL |
| Another version of the editor has other types and members | Bodies can be lost that the right version would keep. The report says which editor was used |
| Methods that were empty before the repair stay empty | The report counts them. Level 3 also leaves the libraries of Unity's packages empty |
| The comparison cannot decide everything, and it can be wrong | Such methods are named in the report. If a repaired method looks different and the comparison is wrong, its body is emptied for nothing, but never changed without a word |
| A difference behind a call that the comparison cannot follow is only seen, not proven | The method is written more exactly. If that does not settle it, it stays as the export wrote it and is named. Two other ways to "not decided" with a difference in the text, a call that is closed and the states of an iterator, are only in the list `undecided_methods` |
| The decompiler can write something that means nearly the same, without an error | Five kinds are repaired: calls that go to a new method of the class library, calls that get another overload, references that are compared with an operator, `0 - x`, and a cast that is lost when `n = (byte)(n + 1)` becomes `n++` for a field. Others are only named, for example the same with a variable or with the value used, a first value of a field, a loop that reads its array from the field again in every round, or fields and properties that get their first values in another order |
| With Unity 6 and the mode Decompiled, some of the engine's modules and packages become source | A few errors stay, and bodies of the Input System and TextMeshPro can be lost, more of them if the editor has another patch than the game. Use the mode Hybrid there |
| An own line in `Properties/AssemblyInfo.cs` that is only an attribute looks like one of the export | It becomes a comment if it does not compile, and is listed. A file with any other code in it is left alone |
| Unity checks the scripts and libraries only | The import of scenes and assets is not part of it |
| Packages that the export restores are only complete in Unity | Errors with them wait until Unity has fetched the packages, so they need "Then Let Unity Open the Scripts" |
| The repair of a type as a whole, or of its last member that others need, does not exist | The error stays and is listed |
| Only editors on Windows were used so far | The code knows the folders of macOS and Linux |
