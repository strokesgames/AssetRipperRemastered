using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests;

/// <summary>
/// The class of a <c>[SerializeReference]</c> value can be declared inside of another class. Unity then writes its name as <c>Outer/Inner</c>.
/// </summary>
internal class NestedReferenceTypeTests
{
	[Test]
	[Arguments("Outer", "Outer")]
	[Arguments("Outer/Inner", "Inner")]
	[Arguments("Outer/Inner/Innermost", "Innermost")]
	public async Task ClassesAreFoundByTheNameThatUnityWrites(string name, string expected)
	{
		TypeDefinition type = CreateManager().GetTypeDefinition(new ScriptIdentifier("Assembly-CSharp", "Game", name));

		await Assert.That(type.Name?.Value).IsEqualTo(expected);
	}

	[Test]
	[Arguments("Game", "Outer/Missing")]
	[Arguments("Game", "Missing/Inner")]
	[Arguments("Game", "Inner")]
	[Arguments("Other", "Outer/Inner")]
	public async Task OtherNamesAreNotFound(string @namespace, string name)
	{
		await Assert.That(() => CreateManager().GetTypeDefinition(new ScriptIdentifier("Assembly-CSharp", @namespace, name))).ThrowsExactly<ArgumentException>();
	}

	private static MonoManager CreateManager()
	{
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		ModuleDefinition module = new("Assembly-CSharp.dll");
		new AssemblyDefinition("Assembly-CSharp", new Version(0, 0, 0, 0)).Modules.Add(module);
		TypeDefinition outer = new("Game", "Outer", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type);
		TypeDefinition inner = new(null, "Inner", TypeAttributes.NestedPublic, module.CorLibTypeFactory.Object.Type);
		inner.NestedTypes.Add(new TypeDefinition(null, "Innermost", TypeAttributes.NestedPublic, module.CorLibTypeFactory.Object.Type));
		outer.NestedTypes.Add(inner);
		module.TopLevelTypes.Add(outer);
		// The module is read lazily, so the stream has to stay open.
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
		return manager;
	}
}
