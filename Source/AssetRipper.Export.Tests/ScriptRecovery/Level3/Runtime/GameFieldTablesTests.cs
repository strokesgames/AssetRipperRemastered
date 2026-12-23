using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What is known about the places of fields without reading them from the binary.
/// </summary>
internal class GameFieldTablesTests
{
	private readonly SampleGame game = new();

	[Test]
	public async Task TheOnlyStaticFieldOfAClassIsFirst()
	{
		FieldDefinition only = AddField("Single", FieldAttributes.Static);
		TypeDefinition owner = only.DeclaringType!;
		FieldDefinition constant = AddField("Limit", FieldAttributes.Static | FieldAttributes.Literal, owner);
		FieldDefinition ofObject = AddField("count", 0, owner);
		bool isAlone = GameFieldTables.IsOnlyStaticField(only);
		FieldDefinition second = AddField("Second", FieldAttributes.Static, owner);

		using (Assert.Multiple())
		{
			await Assert.That(isAlone).IsTrue().Because("neither a constant nor a field of an object is in the storage");
			await Assert.That(GameFieldTables.IsOnlyStaticField(only)).IsFalse().Because("nothing says which one is first");
			await Assert.That(GameFieldTables.IsOnlyStaticField(second)).IsFalse();
			await Assert.That(GameFieldTables.IsOnlyStaticField(constant)).IsFalse();
			await Assert.That(GameFieldTables.IsOnlyStaticField(ofObject)).IsFalse();
		}
	}

	private FieldDefinition AddField(string name, FieldAttributes attributes, TypeDefinition? owner = null)
	{
		if (owner is null)
		{
			owner = new TypeDefinition("Game", "Settings", TypeAttributes.Class);
			game.Scripts.TopLevelTypes.Add(owner);
		}
		FieldDefinition field = new(name, attributes | FieldAttributes.Public, game.Scripts.CorLibTypeFactory.Int32);
		owner.Fields.Add(field);
		return field;
	}
}
