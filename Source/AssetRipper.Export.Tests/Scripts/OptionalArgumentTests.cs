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
/// Tests that the source of recovered methods has every argument of a call, even if it equals the default value.
/// </summary>
/// <remarks>
/// The decompiler leaves such arguments out if it thinks that the call still means the same. With two methods <c>Hide(int = 0)</c> and
/// <c>Hide(string = null, int = 0)</c> it is wrong: the compiler cannot decide what <c>Hide()</c> means (CS0121).
/// </remarks>
internal class OptionalArgumentTests
{
	[Test]
	public async Task RecoveredCallsHaveAllArguments()
	{
		await Assert.That(Decompile(ScriptContentLevel.Level3, ScriptingBackend.IL2Cpp)).Contains("Hide(null, 0);");
	}

	[Test]
	[Arguments(ScriptContentLevel.Level2, ScriptingBackend.IL2Cpp)]
	[Arguments(ScriptContentLevel.Level3, ScriptingBackend.Mono)]
	[Arguments(ScriptContentLevel.Level2, ScriptingBackend.Mono)]
	public async Task OtherExportsDoNotChange(ScriptContentLevel level, ScriptingBackend backend)
	{
		await Assert.That(Decompile(level, backend)).Contains("Hide();");
	}

	private static string Decompile(ScriptContentLevel level, ScriptingBackend backend)
	{
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		AssemblyReference library = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!.AssemblyReferences.First(a => a.Name == "System.Runtime");
		AssemblyDefinition assembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Assembly-CSharp.dll", library);
		assembly.Modules.Add(module);
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeDefinition screen = new("Game", "Screen", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, types.Object.Type);
		module.TopLevelTypes.Add(screen);
		AddMethod(screen, "Hide", [types.Int32], new CilInstruction(CilOpCodes.Ret));
		MethodDefinition hide = AddMethod(screen, "Hide", [types.String, types.Int32], new CilInstruction(CilOpCodes.Ret));
		AddMethod(screen, "Close", [], new(CilOpCodes.Ldnull), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Call, hide), new(CilOpCodes.Ret));
		using MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);

		ScriptDecompiler decompiler = new(manager);
		decompiler.ScriptContentLevel = level;
		decompiler.ScriptingBackend = backend;
		VirtualFileSystem output = new();
		decompiler.DecompileWholeProject(manager.GetAssemblies().Single(a => a.Name == "Assembly-CSharp"), "/output", output);
		return output.File.ReadAllText(output.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(f => f.EndsWith("/Screen.cs", StringComparison.Ordinal)));
	}

	/// <summary>
	/// Adds a static method whose parameters all have a default value.
	/// </summary>
	private static MethodDefinition AddMethod(TypeDefinition type, string name, TypeSignature[] parameters, params CilInstruction[] instructions)
	{
		CorLibTypeFactory types = type.DeclaringModule!.CorLibTypeFactory;
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, MethodSignature.CreateStatic(types.Void, parameters));
		for (int i = 0; i < parameters.Length; i++)
		{
			ParameterDefinition parameter = new((ushort)(i + 1), $"p{i}", ParameterAttributes.Optional | ParameterAttributes.HasDefault);
			parameter.Constant = parameters[i] == types.Int32 ? Constant.FromValue(0) : Constant.FromNull();
			method.ParameterDefinitions.Add(parameter);
		}
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.AddRange(instructions);
		type.Methods.Add(method);
		return method;
	}
}
