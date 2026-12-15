using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ScriptRecovery;

// The hooks change ScriptRecoveryContext.ScanLocalPackages, a static setting, so these tests run one at a time.
[NotInParallel(nameof(ScriptRecoveryContext.ScanLocalPackages))]
internal class ScriptRecoveryExportTests
{
	private const string TextMeshProUguiGuid = "f4688fdb7df04437aeb418b961361dc5";
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");
	private bool scanLocalPackages;

	[Before(HookType.Test)]
	public void SetUp()
	{
		// Only the embedded package index, so results do not depend on this machine.
		scanLocalPackages = ScriptRecoveryContext.ScanLocalPackages;
		ScriptRecoveryContext.ScanLocalPackages = false;
	}

	[After(HookType.Test)]
	public void TearDown()
	{
		ScriptRecoveryContext.ScanLocalPackages = scanLocalPackages;
	}

	[Test]
	public async Task RestoredPackageScriptsPointToThePackageAndTheManifestListsIt()
	{
		VirtualFileSystem fileSystem = ExportCorpus(jmic: false, rpsr: true);

		string label = ReadMonoBehaviour(fileSystem, "Label");
		string manifest = fileSystem.File.ReadAllText("/output/ExportedProject/Packages/manifest.json");
		using (Assert.Multiple())
		{
			await Assert.That(label).Contains($"m_Script: {{fileID: 11500000, guid: {TextMeshProUguiGuid}, type: 3}}");
			await Assert.That(manifest).Contains("\"com.unity.textmeshpro\": \"3.0.6\"");
			// The package's own assembly is not exported as a script or plugin.
			await Assert.That(AllFiles(fileSystem).Where(f => f.StartsWith("/output/ExportedProject/", StringComparison.Ordinal) && f.Contains("Unity.TextMeshPro", StringComparison.Ordinal))).IsEmpty();
			await Assert.That(fileSystem.File.Exists("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.json")).IsTrue();
			// Game scripts are decompiled as usual.
			await Assert.That(ReadScript(fileSystem, "Door.cs")).Contains("counter = 5");
		}
	}

	[Test]
	public async Task WithoutTheNewSettingsTheExportIsUnchanged()
	{
		VirtualFileSystem fileSystem = ExportCorpus(jmic: false, rpsr: false);

		string label = ReadMonoBehaviour(fileSystem, "Label");
		string manifest = fileSystem.File.ReadAllText("/output/ExportedProject/Packages/manifest.json");
		string door = ReadScript(fileSystem, "Door.cs");
		using (Assert.Multiple())
		{
			await Assert.That(label).DoesNotContain(TextMeshProUguiGuid);
			await Assert.That(manifest).DoesNotContain("com.unity.textmeshpro");
			await Assert.That(fileSystem.Directory.Exists("/output/AuxiliaryFiles/ScriptRecovery")).IsFalse();
			await Assert.That(door).Contains("counter = 5");
			await Assert.That(door).Contains("speed * 2");
		}
	}

	[Test]
	public async Task JustMakeItCompileKeepsStructureAndRemovesBehavior()
	{
		VirtualFileSystem fileSystem = ExportCorpus(jmic: true, rpsr: false);

		string door = ReadScript(fileSystem, "Door.cs");
		using (Assert.Multiple())
		{
			await Assert.That(door).Contains("public int speed;");
			await Assert.That(door).Contains("void Open()");
			await Assert.That(door).Contains("int Compute()");
			await Assert.That(door).DoesNotContain("speed * 2").Because("method bodies are stubs");
			await Assert.That(door).DoesNotContain("counter = 5").Because("static constructors are removed");
			await Assert.That(door).Contains("yield break;").Because("iterator stubs stay iterators");
			// Fully qualified, so it compiles whatever the file's using declarations are.
			await Assert.That(door).Contains("return global::System.Threading.Tasks.Task.CompletedTask;");
			await Assert.That(door).Matches(@"Probe\(ref int value\)\s*\{\s*return null;").Because("a method that cannot be an iterator keeps return null");
			// Packages are untouched without package restoration: the TMP assembly keeps its old export.
			await Assert.That(ReadMonoBehaviour(fileSystem, "Label")).DoesNotContain(TextMeshProUguiGuid);
		}
	}

	[Test]
	public async Task JustMakeItCompileKeepsPackagesCompiledInDecompiledMode()
	{
		// Decompiled package code often does not compile, and a shell would be a fake copy of the package.
		VirtualFileSystem fileSystem = ExportCorpus(jmic: true, rpsr: false, ScriptExportMode.Decompiled);
		VirtualFileSystem before = ExportCorpus(jmic: false, rpsr: false, ScriptExportMode.Decompiled);

		using (Assert.Multiple())
		{
			await Assert.That(AllFiles(fileSystem).Any(f => f.EndsWith("/Unity.TextMeshPro.dll", StringComparison.Ordinal))).IsTrue().Because("the game's compiled package assembly is exported");
			await Assert.That(AllFiles(fileSystem).Where(f => f.EndsWith("/TextMeshProUGUI.cs", StringComparison.Ordinal))).IsEmpty().Because("no decompiled or shelled package source");
			await Assert.That(ReadScript(fileSystem, "Door.cs")).DoesNotContain("speed * 2").Because("game scripts are still shells");
			await Assert.That(AllFiles(before).Any(f => f.EndsWith("/TextMeshProUGUI.cs", StringComparison.Ordinal))).IsTrue().Because("without the setting, the package is decompiled as before");
		}
	}

	[Test]
	public async Task JustMakeItCompileRemovesNetcodePostProcessorMembers()
	{
		// Unity runs Netcode's IL post-processor again when it compiles the project; in source these members would use package internals.
		VirtualFileSystem fileSystem = ExportCorpus(jmic: true, rpsr: false);

		string player = ReadScript(fileSystem, "Player.cs");
		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("void Jump()");
			await Assert.That(player).DoesNotContain("__initializeVariables");
			await Assert.That(player).DoesNotContain("__getTypeName");
			await Assert.That(player).DoesNotContain("__rpc_handler_");
			await Assert.That(AllFiles(fileSystem).Where(f => f.Contains("NetworkVariableSerializationHelper", StringComparison.Ordinal))).IsEmpty();
		}
	}

	[Test]
	public async Task BothSettingsTogether()
	{
		VirtualFileSystem fileSystem = ExportCorpus(jmic: true, rpsr: true);

		using (Assert.Multiple())
		{
			await Assert.That(ReadMonoBehaviour(fileSystem, "Label")).Contains(TextMeshProUguiGuid);
			await Assert.That(ReadScript(fileSystem, "Door.cs")).DoesNotContain("speed * 2");
			await Assert.That(fileSystem.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md")).Contains("| Missing | 0 |");
		}
	}

	[Test]
	public async Task ParameterRegistersFollowThePlatformCallingConvention()
	{
		ModuleDefinition module = new("Registers.dll");
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeDefinition vector = new("UnityEngine", "Vector3", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
			new TypeReference(module, types.CorLibScope, "System", "ValueType"));
		module.TopLevelTypes.Add(vector);
		TypeSignature vectorType = vector.ToTypeSignature(true);

		MethodDefinition structFirst = new("Set", MethodAttributes.Public, MethodSignature.CreateInstance(types.Void, [vectorType, types.Int32, types.Int32]));
		MethodDefinition sevenInts = new("Many", MethodAttributes.Public, MethodSignature.CreateInstance(types.Void, Enumerable.Repeat<TypeSignature>(types.Int32, 7).ToArray()));
		MethodDefinition mixed = new("Mixed", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(types.Void, [types.Int32, types.Single, types.Int32]));

		using (Assert.Multiple())
		{
			// Windows passes a Vector3 by pointer in one register; System V passes it in XMM registers.
			await Assert.That(NativeMethodRecovery.GetParameterRegister(structFirst, 2, windows: true, out _)).IsEqualTo("r9");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(structFirst, 2, windows: false, out string? reason)).IsNull();
			await Assert.That(reason).IsEqualTo("struct parameter before the value");
			// Parameters on the stack are not supported.
			await Assert.That(NativeMethodRecovery.GetParameterRegister(sevenInts, 4, windows: false, out _)).IsEqualTo("r9");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(sevenInts, 5, windows: false, out reason)).IsNull();
			await Assert.That(reason).IsEqualTo("parameter passed on the stack");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(sevenInts, 3, windows: true, out _)).IsNull();
			// Floating point parameters: by position on Windows, numbered separately on System V.
			await Assert.That(NativeMethodRecovery.GetParameterRegister(mixed, 1, windows: true, out _)).IsEqualTo("xmm1");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(mixed, 1, windows: false, out _)).IsEqualTo("xmm0");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(mixed, 2, windows: true, out _)).IsEqualTo("r8");
			await Assert.That(NativeMethodRecovery.GetParameterRegister(mixed, 2, windows: false, out _)).IsEqualTo("rsi");
		}
	}

	[Test]
	public async Task MissingScriptScannerReadsEveryYamlFile()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Assets");
		// A state machine behaviour in an animator controller
		fileSystem.File.WriteAllText("/project/Assets/Player.controller", """
			%YAML 1.1
			%TAG !u! tag:unity3d.com,2011:
			--- !u!114 &500
			MonoBehaviour:
			  m_GameObject: {fileID: 0}
			  m_Script: {fileID: 11500000, guid: 44444444444444444444444444444444, type: 3}
			""".Replace("\r\n", "\n"));
		fileSystem.File.WriteAllBytes("/project/Assets/Texture.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

		MissingScriptScanner.ScanResult result = MissingScriptScanner.Scan(fileSystem, "/project", _ => null, new HashSet<string>(), _ => null);

		using (Assert.Multiple())
		{
			await Assert.That(result.References).Count().IsEqualTo(1);
			await Assert.That(result.Count(MissingScriptScanner.ReferenceKind.Missing)).IsEqualTo(1);
		}
	}

	[Test]
	public async Task MissingScriptScannerClassifiesEveryReference()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Assets/Scripts");
		fileSystem.File.WriteAllText("/project/Assets/Scripts/Door.cs", "class Door {}");
		fileSystem.File.WriteAllText("/project/Assets/Scripts/Door.cs.meta", "fileFormatVersion: 2\nguid: 11111111111111111111111111111111\n");
		fileSystem.File.WriteAllText("/project/Assets/Scene.unity", """
			%YAML 1.1
			%TAG !u! tag:unity3d.com,2011:
			--- !u!1 &100
			GameObject:
			  m_Name: Root
			--- !u!4 &101
			Transform:
			  m_GameObject: {fileID: 100}
			  m_Father: {fileID: 0}
			--- !u!1 &200
			GameObject:
			  m_Name: Child
			--- !u!4 &201
			Transform:
			  m_GameObject: {fileID: 200}
			  m_Father: {fileID: 101}
			--- !u!114 &300
			MonoBehaviour:
			  m_GameObject: {fileID: 200}
			  m_Script: {fileID: 11500000, guid: 11111111111111111111111111111111, type: 3}
			--- !u!114 &301
			MonoBehaviour:
			  m_GameObject: {fileID: 200}
			  m_Script: {fileID: 11500000, guid: f4688fdb7df04437aeb418b961361dc5, type: 3}
			--- !u!114 &302
			MonoBehaviour:
			  m_GameObject: {fileID: 100}
			  m_Script: {fileID: 11500000, guid: 22222222222222222222222222222222, type: 3}
			--- !u!114 &303
			MonoBehaviour:
			  m_GameObject: {fileID: 100}
			  m_Script: {fileID: 0}
			--- !u!114 &304
			MonoBehaviour:
			  m_GameObject: {fileID: 100}
			  m_Script: {fileID: 1234, guid: 33333333333333333333333333333333, type: 3}
			""".Replace("\r\n", "\n"));

		MissingScriptScanner.ScanResult result = MissingScriptScanner.Scan(
			fileSystem,
			"/project",
			guid => guid == TextMeshProUguiGuid ? ("com.unity.textmeshpro", "TMPro.TextMeshProUGUI") : null,
			new HashSet<string> { "33333333333333333333333333333333" },
			_ => null);

		using (Assert.Multiple())
		{
			await Assert.That(result.References).Count().IsEqualTo(5);
			await Assert.That(result.Count(MissingScriptScanner.ReferenceKind.GameScript)).IsEqualTo(1);
			await Assert.That(result.Count(MissingScriptScanner.ReferenceKind.PackageScript)).IsEqualTo(1);
			await Assert.That(result.Count(MissingScriptScanner.ReferenceKind.BuiltIn)).IsEqualTo(1);
			await Assert.That(result.Count(MissingScriptScanner.ReferenceKind.Missing)).IsEqualTo(2);
			await Assert.That(result.TmpReferences).IsEqualTo(1);
			await Assert.That(result.References.First(r => r.Kind == MissingScriptScanner.ReferenceKind.GameScript).GameObjectPath).IsEqualTo("Root/Child");
		}
	}

	[Test]
	public async Task CompilerGeneratedIteratorAndCacheBodiesAreRebuilt()
	{
		ModuleDefinition module = new("Generated.dll", KnownCorLibs.NetStandard_v2_0_0_0);
		AssemblyDefinition assembly = new("Generated", new Version(0, 0, 0, 0));
		assembly.Modules.Add(module);
		TypeDefinition owner = new("Game", "Owner", TypeAttributes.Public | TypeAttributes.Class, module.CorLibTypeFactory.Object.Type);
		module.TopLevelTypes.Add(owner);

		TypeDefinition iterator = new(null, "<Run>d__3", TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.Class, module.CorLibTypeFactory.Object.Type);
		owner.NestedTypes.Add(iterator);
		TypeReference enumerator = new(module, module.CorLibTypeFactory.CorLibScope, "System.Collections", "IEnumerator");
		iterator.Interfaces.Add(new InterfaceImplementation(enumerator));
		iterator.Fields.Add(new FieldDefinition("<>1__state", FieldAttributes.Private, module.CorLibTypeFactory.Int32));
		iterator.Fields.Add(new FieldDefinition("<>2__current", FieldAttributes.Private, module.CorLibTypeFactory.Int32));
		MethodDefinition reset = Stub(iterator, "System.Collections.IEnumerator.Reset", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
		MethodDefinition current = Stub(iterator, "System.Collections.IEnumerator.get_Current", MethodSignature.CreateInstance(module.CorLibTypeFactory.Object));

		TypeDefinition cache = new(null, "<>c", TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.Class, module.CorLibTypeFactory.Object.Type);
		owner.NestedTypes.Add(cache);
		cache.Fields.Add(new FieldDefinition("<>9", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, cache.ToTypeSignature()));
		Stub(cache, ".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void), MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName);
		MethodDefinition initializer = Stub(cache, ".cctor", MethodSignature.CreateStatic(module.CorLibTypeFactory.Void), MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName);

		MethodDefinition other = Stub(owner, "Run", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));

		using (Assert.Multiple())
		{
			await Assert.That(CompilerGeneratedBodies.TryRebuild(reset, out string? resetPattern)).IsTrue();
			await Assert.That(resetPattern).IsEqualTo("iterator Reset");
			await Assert.That(Describe(reset)).IsEqualTo("newobj System.NotSupportedException::.ctor; throw");
			await Assert.That(CompilerGeneratedBodies.TryRebuild(current, out _)).IsTrue();
			// The current value is an int, returned as object.
			await Assert.That(Describe(current)).IsEqualTo("ldarg.0; ldfld <>2__current; box System.Int32; ret");
			await Assert.That(CompilerGeneratedBodies.TryRebuild(initializer, out string? cachePattern)).IsTrue();
			await Assert.That(cachePattern).IsEqualTo("lambda cache initializer");
			await Assert.That(Describe(initializer)).IsEqualTo("newobj Game.Owner+<>c::.ctor; stsfld <>9; ret");
			await Assert.That(CompilerGeneratedBodies.TryRebuild(other, out _)).IsFalse();
		}
	}

	private static MethodDefinition Stub(TypeDefinition type, string name, MethodSignature signature, MethodAttributes extra = 0)
	{
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.HideBySig | extra, signature);
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		type.Methods.Add(method);
		return method;
	}

	private static string Describe(MethodDefinition method)
	{
		return string.Join("; ", method.CilMethodBody!.Instructions.Select(i => i.Operand switch
		{
			null => i.OpCode.Mnemonic,
			IMethodDescriptor m => $"{i.OpCode.Mnemonic} {m.DeclaringType?.FullName}::{m.Name}",
			IFieldDescriptor f => $"{i.OpCode.Mnemonic} {f.Name}",
			ITypeDefOrRef t => $"{i.OpCode.Mnemonic} {t.FullName}",
			_ => $"{i.OpCode.Mnemonic} {i.Operand}",
		}));
	}

	/// <summary>
	/// A game with one game script and one TextMeshPro component.
	/// </summary>
	private static VirtualFileSystem ExportCorpus(bool jmic, bool rpsr, ScriptExportMode mode = ScriptExportMode.Hybrid)
	{
		MonoManager manager = new((_) => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		ModuleDefinition unityEngine = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!;
		TypeDefinition monoBehaviour = unityEngine.TopLevelTypes.Single(t => t.Name == "MonoBehaviour");

		ModuleDefinition tmp = CreateModule("Unity.TextMeshPro", unityEngine);
		AddBehaviour(tmp, monoBehaviour, "TMPro", "TextMeshProUGUI");
		Read(manager, tmp);

		// Netcode for GameObjects, whose IL post-processor adds members to compiled network behaviours
		ModuleDefinition netcode = CreateModule("Unity.Netcode.Runtime", unityEngine);
		TypeDefinition networkBehaviour = AddBehaviour(netcode, monoBehaviour, "Unity.Netcode", "NetworkBehaviour");
		AddMethod(networkBehaviour, "__initializeVariables", MethodSignature.CreateInstance(netcode.CorLibTypeFactory.Void), MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.NewSlot,
			new CilInstruction(CilOpCodes.Ret));
		AddMethod(networkBehaviour, "__getTypeName", MethodSignature.CreateInstance(netcode.CorLibTypeFactory.String), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual | MethodAttributes.NewSlot,
			new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Ret));
		Read(manager, netcode);

		ModuleDefinition game = CreateModule("Assembly-CSharp", unityEngine);
		TypeDefinition door = AddBehaviour(game, monoBehaviour, null, "Door");
		FieldDefinition speed = new("speed", FieldAttributes.Public, game.CorLibTypeFactory.Int32);
		FieldDefinition counter = new("counter", FieldAttributes.Private | FieldAttributes.Static, game.CorLibTypeFactory.Int32);
		door.Fields.Add(speed);
		door.Fields.Add(counter);
		AddMethod(door, ".cctor", MethodSignature.CreateStatic(game.CorLibTypeFactory.Void), MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
			CilInstruction.CreateLdcI4(5), new(CilOpCodes.Stsfld, counter), new(CilOpCodes.Ret));
		AddMethod(door, "Open", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Public,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, speed), CilInstruction.CreateLdcI4(1), new(CilOpCodes.Add), new(CilOpCodes.Stfld, speed), new(CilOpCodes.Ret));
		AddMethod(door, "Compute", MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32), MethodAttributes.Public,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, speed), CilInstruction.CreateLdcI4(2), new(CilOpCodes.Mul), new(CilOpCodes.Ret));
		TypeReference enumerator = new(game, game.CorLibTypeFactory.CorLibScope, "System.Collections", "IEnumerator");
		AddMethod(door, "Run", MethodSignature.CreateInstance(enumerator.ToTypeSignature(false)), MethodAttributes.Public,
			new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
		TypeReference task = new(game, game.CorLibTypeFactory.CorLibScope, "System.Threading.Tasks", "Task");
		AddMethod(door, "LoadAsync", MethodSignature.CreateInstance(task.ToTypeSignature(false)), MethodAttributes.Public,
			new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Ret));
		// Not an iterator: an iterator cannot have a ref parameter.
		AddMethod(door, "Probe", MethodSignature.CreateInstance(enumerator.ToTypeSignature(false), [new ByReferenceTypeSignature(game.CorLibTypeFactory.Int32)]), MethodAttributes.Public,
			new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
		door.Methods.Single(m => m.Name == "Probe").ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		TypeDefinition player = AddBehaviour(game, networkBehaviour, null, "Player");
		AddMethod(player, "Jump", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Public, new CilInstruction(CilOpCodes.Ret));
		AddMethod(player, "__initializeVariables", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Family | MethodAttributes.Virtual,
			new CilInstruction(CilOpCodes.Ret));
		AddMethod(player, "__getTypeName", MethodSignature.CreateInstance(game.CorLibTypeFactory.String), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual,
			new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Ret));
		AddMethod(player, "__rpc_handler_1234", MethodSignature.CreateStatic(game.CorLibTypeFactory.Void, [game.DefaultImporter.ImportType(networkBehaviour).ToTypeSignature(false)]), MethodAttributes.Private | MethodAttributes.Static,
			new CilInstruction(CilOpCodes.Ret));
		TypeDefinition helper = new("__GEN", "NetworkVariableSerializationHelper", TypeAttributes.NotPublic | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, game.CorLibTypeFactory.Object.Type);
		game.TopLevelTypes.Add(helper);
		AddMethod(helper, "InitializeSerialization", MethodSignature.CreateStatic(game.CorLibTypeFactory.Void), MethodAttributes.Assembly | MethodAttributes.Static, new CilInstruction(CilOpCodes.Ret));
		Read(manager, game);

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2021);
		IMonoScript doorScript = collection.CreateMonoScript();
		doorScript.ClassName_R = "Door";
		doorScript.AssemblyName = "Assembly-CSharp";
		IMonoScript tmpScript = collection.CreateMonoScript();
		tmpScript.ClassName_R = "TextMeshProUGUI";
		tmpScript.Namespace = "TMPro";
		tmpScript.AssemblyName = "Unity.TextMeshPro";
		IMonoBehaviour doorBehaviour = collection.CreateMonoBehaviour();
		doorBehaviour.ScriptP = doorScript;
		doorBehaviour.Name = "Door";
		IMonoBehaviour labelBehaviour = collection.CreateMonoBehaviour();
		labelBehaviour.ScriptP = tmpScript;
		labelBehaviour.Name = "Label";

		FullConfiguration settings = new();
		settings.ExportSettings.JustMakeItCompile = jmic;
		settings.ExportSettings.RestorePackageScriptReferences = rpsr;
		settings.ExportSettings.ScriptExportMode = mode;
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);
		return fileSystem;
	}

	private static ModuleDefinition CreateModule(string name, ModuleDefinition unityEngine)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", unityEngine.AssemblyReferences.First(a => a.Name == "System.Runtime"));
		assembly.Modules.Add(module);
		return module;
	}

	private static TypeDefinition AddBehaviour(ModuleDefinition module, TypeDefinition monoBehaviour, string? @namespace, string name)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, module.DefaultImporter.ImportType(monoBehaviour));
		module.TopLevelTypes.Add(type);
		MethodDefinition baseConstructor = monoBehaviour.Methods.First(m => m.IsConstructor && !m.IsStatic);
		AddMethod(type, ".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void), MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, module.DefaultImporter.ImportMethod(baseConstructor)), new(CilOpCodes.Ret));
		return type;
	}

	private static void AddMethod(TypeDefinition type, string name, MethodSignature signature, MethodAttributes attributes, params CilInstruction[] instructions)
	{
		MethodDefinition method = new(name, attributes | MethodAttributes.HideBySig, signature);
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.AddRange(instructions);
		type.Methods.Add(method);
	}

	private static void Read(MonoManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
	}

	private static IEnumerable<string> AllFiles(VirtualFileSystem fileSystem)
	{
		return fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories);
	}

	private static string ReadMonoBehaviour(VirtualFileSystem fileSystem, string name)
	{
		string path = AllFiles(fileSystem).Single(f => f.EndsWith($"/{name}.asset", StringComparison.Ordinal));
		return fileSystem.File.ReadAllText(path);
	}

	private static string ReadScript(VirtualFileSystem fileSystem, string fileName)
	{
		string path = AllFiles(fileSystem).Single(f => f.EndsWith("/" + fileName, StringComparison.Ordinal));
		return fileSystem.File.ReadAllText(path);
	}
}
