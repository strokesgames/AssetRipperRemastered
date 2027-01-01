using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Processing.Tests;

/// <summary>
/// Publicizing changes who can use a field, but not whether Unity stores it.
/// </summary>
/// <remarks>
/// [NonSerialized] only exists in source code. In an assembly it is a flag of the field, and a custom attribute with the same name means nothing to Unity.
/// </remarks>
internal class SafeAssemblyPublicizingProcessorTests
{
	/// <param name="hasAttributeType">Whether the core library of the game contains the type of the attribute. The stripping of unused code can remove it.</param>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task PrivateFieldsThatUnityDoesNotStoreGetTheFlag(bool hasAttributeType)
	{
		using MonoManager manager = new(_ => { });
		if (hasAttributeType)
		{
			Read(manager, CreateCoreLibrary());
		}
		AssemblyDefinition game = Read(manager, CreateGame());

		new SafeAssemblyPublicizingProcessor().Process(new GameData(new GameBundle(), new UnityVersion(2022, 3, 62, UnityVersionType.Final), manager, null));

		FieldDefinition[] fields = ReadSavedFields(manager, game);
		using (Assert.Multiple())
		{
			await Assert.That(NamesOf(fields)).IsEqualTo("number counter cached secret effect m_XMin");
			await Assert.That(fields.All(field => field.IsPublic)).IsTrue();
			await Assert.That(NamesOf(fields.Where(field => field.IsNotSerialized))).IsEqualTo("counter cached");
			await Assert.That(NamesOf(fields.Where(field => HasAttribute(field, "NonSerializedAttribute")))).IsEqualTo("");
			await Assert.That(NamesOf(fields.Where(field => HasAttribute(field, "SerializeField")))).IsEqualTo("secret");
			await Assert.That(NamesOf(fields.Where(field => HasAttribute(field, "SerializeReference")))).IsEqualTo("effect");
		}
	}

	private static string NamesOf(IEnumerable<FieldDefinition> fields) => string.Join(' ', fields.Select(field => field.Name));

	private static bool HasAttribute(FieldDefinition field, string name)
	{
		return field.CustomAttributes.Any(attribute => attribute.Constructor?.DeclaringType?.Name == name);
	}

	/// <summary>
	/// Creates a script with private fields, and a structure of the engine whose private fields are stored without an attribute.
	/// </summary>
	private static ModuleDefinition CreateGame()
	{
		ModuleDefinition module = CreateModule("Assembly-CSharp");
		TypeDefinition script = new("Game", "Door", TypeAttributes.Public | TypeAttributes.Class);
		module.TopLevelTypes.Add(script);
		AddField(script, "number", FieldAttributes.Public, null);
		AddField(script, "counter", FieldAttributes.Private, null);
		AddField(script, "cached", FieldAttributes.Private | FieldAttributes.NotSerialized, null);
		AddField(script, "secret", FieldAttributes.Private, "SerializeField");
		AddField(script, "effect", FieldAttributes.Family, "SerializeReference");

		TypeDefinition structure = new("UnityEngine", "RectInt", TypeAttributes.Public | TypeAttributes.Sealed);
		module.TopLevelTypes.Add(structure);
		AddField(structure, "m_XMin", FieldAttributes.Private, null);
		return module;
	}

	private static ModuleDefinition CreateCoreLibrary()
	{
		ModuleDefinition module = CreateModule("mscorlib");
		TypeDefinition attribute = new("System", "NonSerializedAttribute", TypeAttributes.Public | TypeAttributes.Class);
		attribute.Methods.Add(new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(module.CorLibTypeFactory.Void)));
		module.TopLevelTypes.Add(attribute);
		return module;
	}

	private static ModuleDefinition CreateModule(string name)
	{
		AssemblyDefinition assembly = new(name, new Version(4, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", KnownCorLibs.MsCorLib_v4_0_0_0);
		assembly.Modules.Add(module);
		return module;
	}

	private static void AddField(TypeDefinition type, string name, FieldAttributes attributes, string? unityAttribute)
	{
		ModuleDefinition module = type.DeclaringModule!;
		FieldDefinition field = new(name, attributes, module.CorLibTypeFactory.Int32);
		type.Fields.Add(field);
		if (unityAttribute is not null)
		{
			TypeReference attribute = new(module, new AssemblyReference("UnityEngine.CoreModule", new Version(0, 0, 0, 0)), "UnityEngine", unityAttribute);
			field.CustomAttributes.Add(new CustomAttribute(attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void)), new CustomAttributeSignature()));
		}
	}

	private static AssemblyDefinition Read(MonoManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		return manager.Read(stream, module.Name!);
	}

	/// <returns>The fields in the assembly that is exported.</returns>
	private static FieldDefinition[] ReadSavedFields(MonoManager manager, AssemblyDefinition assembly)
	{
		using Stream stream = manager.GetStreamForAssembly(assembly);
		MemoryStream copy = new();
		stream.Position = 0;
		stream.CopyTo(copy);
		return AssemblyDefinition.FromBytes(copy.ToArray()).ManifestModule!.GetAllTypes().SelectMany(type => type.Fields).ToArray();
	}
}
