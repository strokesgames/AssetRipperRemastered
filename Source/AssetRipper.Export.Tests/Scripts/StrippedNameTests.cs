using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that names which only mean one thing in a stripped game still compile in a project that has the whole class library (CS0104).
/// </summary>
internal class StrippedNameTests
{
	private const string Alias = "using Debug = UnityEngine.Debug;";

	[Test]
	public async Task AStrippedNameGetsAnAlias()
	{
		string script = Decompile("Game", "Player", "UnityEngine", "Debug", true);

		using (Assert.Multiple())
		{
			await Assert.That(script).Contains("using System.Diagnostics;");
			await Assert.That(script).Contains(Alias);
			await Assert.That(script.IndexOf(Alias, StringComparison.Ordinal)).IsGreaterThan(script.LastIndexOf("using UnityEngine;", StringComparison.Ordinal));
			await Assert.That(script).Contains("Debug.Log(\"hello\");");
			await Assert.That(script.Split(Alias).Length).IsEqualTo(2).Because("the name occurs twice, the alias once");
		}
	}

	[Test]
	public async Task NamesThatMeanOneThingAreLeftAlone()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Decompile("Game", "Player", "UnityEngine", "Debug", false)).DoesNotContain(Alias).Because("nothing imports System.Diagnostics");
			await Assert.That(Decompile("Game", "Player", "UnityEngine", "Screen", true)).DoesNotContain("using Screen").Because("System.Diagnostics has no such type");
			await Assert.That(Decompile("UnityEngine.Extra", "Player", "UnityEngine", "Debug", true)).DoesNotContain(Alias).Because("the namespace around the code comes first");
		}
	}

	[Test]
	public async Task OtherExportsDoNotChange()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Decompile("Game", "Player", "UnityEngine", "Debug", true, ScriptContentLevel.Level2)).DoesNotContain(Alias);
			await Assert.That(Decompile("Game", "Player", "UnityEngine", "Debug", true, ScriptContentLevel.Level3, ScriptingBackend.Mono)).DoesNotContain(Alias);
		}
	}

	/// <summary>
	/// Decompiles a class with a method that calls <c>Log</c> of another class twice.
	/// </summary>
	private static string Decompile(string @namespace, string name, string calledNamespace, string calledName, bool isHiddenFromDebugger,
		ScriptContentLevel level = ScriptContentLevel.Level3, ScriptingBackend backend = ScriptingBackend.IL2Cpp)
	{
		MonoManager manager = new((_) => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		AssemblyReference library = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!.AssemblyReferences.First(a => a.Name == "System.Runtime");

		ModuleDefinition engine = CreateModule("UnityEngine.CoreModule", library);
		MethodDefinition log = AddMethod(engine, calledNamespace, calledName, "Log", MethodSignature.CreateStatic(engine.CorLibTypeFactory.Void, [engine.CorLibTypeFactory.String]), new CilInstruction(CilOpCodes.Ret));
		Read(manager, engine);

		ModuleDefinition game = CreateModule("Assembly-CSharp", library);
		IMethodDescriptor called = game.DefaultImporter.ImportMethod(log);
		MethodDefinition method = AddMethod(game, @namespace, name, "Greet", MethodSignature.CreateStatic(game.CorLibTypeFactory.Void),
			new(CilOpCodes.Ldstr, "hello"), new(CilOpCodes.Call, called), new(CilOpCodes.Ldstr, "again"), new(CilOpCodes.Call, called), new(CilOpCodes.Ret));
		if (isHiddenFromDebugger)
		{
			TypeReference attribute = new(game, game.CorLibTypeFactory.CorLibScope, "System.Diagnostics", "DebuggerHiddenAttribute");
			method.CustomAttributes.Add(new CustomAttribute(new MemberReference(attribute, ".ctor", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void)), new CustomAttributeSignature()));
		}
		Read(manager, game);

		ScriptDecompiler decompiler = new(manager);
		decompiler.ScriptContentLevel = level;
		decompiler.ScriptingBackend = backend;
		VirtualFileSystem fileSystem = new();
		decompiler.DecompileWholeProject(manager.GetAssemblies().Single(a => a.Name == "Assembly-CSharp"), "/output", fileSystem);
		return fileSystem.File.ReadAllText(fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(f => f.EndsWith($"/{name}.cs", StringComparison.Ordinal)));
	}

	private static ModuleDefinition CreateModule(string name, AssemblyReference library)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", library);
		assembly.Modules.Add(module);
		return module;
	}

	/// <summary>
	/// Adds a static class with one method.
	/// </summary>
	private static MethodDefinition AddMethod(ModuleDefinition module, string @namespace, string typeName, string name, MethodSignature signature, params CilInstruction[] instructions)
	{
		TypeDefinition type = new(@namespace, typeName, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.CorLibTypeFactory.Object.Type);
		module.TopLevelTypes.Add(type);
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature);
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.AddRange(instructions);
		type.Methods.Add(method);
		return method;
	}

	private static void Read(MonoManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
	}
}
