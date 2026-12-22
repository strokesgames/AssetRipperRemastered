using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

internal class FieldNameTests
{
	/// <summary>
	/// An event and the field behind it have the same name. Obfuscators can make such a field public, but the source of another type
	/// still means the event.
	/// </summary>
	[Test]
	public async Task TheFieldBehindAnEventHasANameOnlyInsideItsType()
	{
		EmissionFixture fixture = new();
		TypeDefinition unit = fixture.Game.Unit.Definition!;
		ManagedField field = fixture.AddField(unit, "Defeated", fixture.Game.Model.ObjectType);
		TypeDefinition part = fixture.AddType("Part", fixture.Game.Model.ObjectType.Definition!, TypeAttributes.NestedPublic, unit);
		ManagedMethod inside = fixture.AddMethod(part, "Look", MethodAttributes.Public, null);
		ManagedMethod outside = fixture.AddMethod(fixture.AddType("Camera", fixture.Game.Model.ObjectType.Definition!), "Look", MethodAttributes.Public, null);
		AccessRules rules = new(fixture.Game.Model);

		using (Assert.Multiple())
		{
			await Assert.That(rules.IsCompilerGenerated(outside, field)).IsFalse().Because("there is no event yet");
			unit.Events.Add(new EventDefinition("Defeated", EventAttributes.None, fixture.Game.Model.ObjectType.Definition));
			await Assert.That(rules.IsCompilerGenerated(outside, field)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(inside, field)).IsFalse();
			await Assert.That(rules.IsCompilerGenerated(fixture.Game.FindMethod("Unit", "Enlist"), field)).IsFalse();
		}
	}
}
