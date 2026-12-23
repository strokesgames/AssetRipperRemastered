using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Recovered IL that the decompiler alone prints as C# that does not compile.
/// </summary>
internal class RecoveredSourceTests
{
	private readonly MonoManager manager = new(_ => { });
	private readonly ModuleDefinition module;
	private readonly TypeDefinition type;

	private CorLibTypeFactory Types => module.CorLibTypeFactory;

	public RecoveredSourceTests()
	{
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		AssemblyReference library = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!.AssemblyReferences.First(a => a.Name == "System.Runtime");
		module = new ModuleDefinition("Assembly-CSharp.dll", library);
		new AssemblyDefinition("Assembly-CSharp", new Version(0, 0, 0, 0)).Modules.Add(module);
		type = AddType("Player");
	}

	[Test]
	public async Task TwoOperatorsInARowAreTwoCasts()
	{
		TypeDefinition text = AddType("Text");
		TypeDefinition user = AddType("User");
		MethodDefinition toText = AddMethod(text, "op_Implicit", MethodAttributes.SpecialName | MethodAttributes.Static, text.ToTypeSignature(), [Types.String], new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
		MethodDefinition toUser = AddMethod(user, "op_Explicit", MethodAttributes.SpecialName | MethodAttributes.Static, user.ToTypeSignature(), [text.ToTypeSignature()], new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
		AddMethod(type, "FromString", MethodAttributes.Static, user.ToTypeSignature(), [Types.String], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, toText), new(CilOpCodes.Call, toUser), new(CilOpCodes.Ret));
		AddMethod(type, "FromText", MethodAttributes.Static, user.ToTypeSignature(), [text.ToTypeSignature()], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, toUser), new(CilOpCodes.Ret));

		string script = Decompile();

		using (Assert.Multiple())
		{
			await Assert.That(script).Contains("return (User)(Text)P_0;").Because("one cast only uses one operator");
			await Assert.That(script).Contains("return (User)P_0;").Because("the argument has the right type already");
		}
	}

	[Test]
	[Arguments(false, "Activator.CreateInstance<T>()")]
	[Arguments(true, "new T()")]
	public async Task OnlyTypesWithTheConstraintAreCreatedWithNew(bool hasConstraint, string expected)
	{
		MethodSignature signature = MethodSignature.CreateStatic(new GenericParameterSignature(GenericParameterType.Method, 0), 1, []);
		MethodDefinition create = new("Create", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature);
		create.GenericParameters.Add(new AsmResolver.DotNet.GenericParameter("T", hasConstraint ? GenericParameterAttributes.DefaultConstructorConstraint : default));
		TypeReference activator = new(module, Types.CorLibScope, "System", "Activator");
		MemberReference createInstance = new(activator, "CreateInstance", MethodSignature.CreateStatic(new GenericParameterSignature(GenericParameterType.Method, 0), 1, []));
		create.CilMethodBody = new CilMethodBody();
		create.CilMethodBody.Instructions.Add(CilOpCodes.Call, new MethodSpecification(createInstance, new GenericInstanceMethodSignature([new GenericParameterSignature(GenericParameterType.Method, 0)])));
		create.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		type.Methods.Add(create);

		await Assert.That(Decompile()).Contains($"return {expected};");
	}

	/// <summary>
	/// The body of a setter can only call its parameter <c>value</c>, whatever an obfuscator has left of the name.
	/// </summary>
	[Test]
	[Arguments("")]
	[Arguments("aBOGdjpoQCAT")]
	[Arguments(null)]
	public async Task TheParameterOfASetterIsCalledValue(string? name)
	{
		FieldDefinition field = new("speed", FieldAttributes.Private, Types.Int32);
		type.Fields.Add(field);
		MethodDefinition setter = AddMethod(type, "set_Speed", MethodAttributes.SpecialName, Types.Void, [Types.Int32], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, field), new(CilOpCodes.Ret));
		if (name is not null)
		{
			setter.ParameterDefinitions.Add(new ParameterDefinition(1, name, default(ParameterAttributes)));
		}
		PropertyDefinition property = new("Speed", default, PropertySignature.CreateInstance(Types.Int32));
		property.SetSemanticMethods(null, setter);
		type.Properties.Add(property);

		int count = AccessorParameterNames.Restore(module.Assembly!);

		using (Assert.Multiple())
		{
			await Assert.That(count).IsEqualTo(1);
			await Assert.That(AccessorParameterNames.Restore(module.Assembly!)).IsEqualTo(0).Because("the name is right now");
			await Assert.That(Decompile()).Contains("speed = value;");
		}
	}

	/// <summary>
	/// A property with an index and a name of its own is no indexer in C#, so the decompiler writes its accessors as methods.
	/// </summary>
	[Test]
	public async Task TheIndexOfASetterHasTheNameOfItsDeclaration()
	{
		FieldDefinition field = new("speed", FieldAttributes.Private, Types.Int32);
		type.Fields.Add(field);
		MethodDefinition setter = AddMethod(type, "set_Slot", MethodAttributes.SpecialName, Types.Void, [Types.Int32, Types.Int32], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Add), new(CilOpCodes.Stfld, field), new(CilOpCodes.Ret));
		PropertyDefinition property = new("Slot", default, PropertySignature.CreateInstance(Types.Int32, [Types.Int32]));
		property.SetSemanticMethods(null, setter);
		type.Properties.Add(property);

		AccessorParameterNames.Restore(module.Assembly!);
		string script = Decompile();

		using (Assert.Multiple())
		{
			await Assert.That(script).Contains("(int P_0, int value)");
			await Assert.That(script).Contains("speed = P_0 + value;");
		}
	}

	private TypeDefinition AddType(string name)
	{
		TypeDefinition result = new("Game", name, TypeAttributes.Public, Types.Object.Type);
		module.TopLevelTypes.Add(result);
		return result;
	}

	private static MethodDefinition AddMethod(TypeDefinition owner, string name, MethodAttributes attributes, TypeSignature result, TypeSignature[] parameters, params CilInstruction[] instructions)
	{
		bool isStatic = attributes.HasFlag(MethodAttributes.Static);
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.HideBySig | attributes, isStatic ? MethodSignature.CreateStatic(result, parameters) : MethodSignature.CreateInstance(result, parameters));
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.AddRange(instructions);
		owner.Methods.Add(method);
		return method;
	}

	private string Decompile()
	{
		using MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
		ScriptDecompiler decompiler = new(manager);
		decompiler.ScriptContentLevel = ScriptContentLevel.Level3;
		decompiler.ScriptingBackend = ScriptingBackend.IL2Cpp;
		VirtualFileSystem output = new();
		decompiler.DecompileWholeProject(manager.GetAssemblies().Single(a => a.Name == "Assembly-CSharp"), "/output", output);
		return output.File.ReadAllText(output.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(f => f.EndsWith("/Player.cs", StringComparison.Ordinal)));
	}
}
