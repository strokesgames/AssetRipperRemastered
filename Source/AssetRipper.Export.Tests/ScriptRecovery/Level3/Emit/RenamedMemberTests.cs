using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// An export gives some fields other names after the bodies are recovered. The bodies have to follow.
/// </summary>
internal class RenamedMemberTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// IL2CPP removes a property that nothing looks up, but not its accessor and the field behind it. The field then gets the name of the
	/// property.
	/// </summary>
	[Test]
	public async Task ABodyFollowsTheFieldBehindARemovedProperty()
	{
		ManagedField field = AddGeneratedField("<Rank>k__BackingField");
		ManagedMethod setter = fixture.AddMethod("set_Rank", null, Game.Int32);
		CilMethodBody body = Recover(setter, field);

		RepairNames();

		using (Assert.Multiple())
		{
			await Assert.That(field.Definition.Name!.Value).IsEqualTo("Rank").Because("otherwise this test shows nothing");
			await Assert.That(body.Instructions.Single(i => i.OpCode == CilOpCodes.Stfld).Operand).IsSameReferenceAs(field.Definition);
			await Assert.That(fixture.PrintType(setter.Owner, setter.Name)).IsEqualTo("Rank = P_0;");
		}
	}

	/// <summary>
	/// The accessors of the event are not those of a compiler any more, so the field cannot keep the name of the event.
	/// </summary>
	[Test]
	public async Task ABodyFollowsTheFieldBehindAnEvent()
	{
		ManagedField field = AddGeneratedField("Defeated");
		Game.Unit.Definition!.Events.Add(new EventDefinition("Defeated", EventAttributes.None, Game.Model.ObjectType.Definition));
		CilMethodBody body = Recover(fixture.AddMethod("Forget", null, Game.Int32), field);

		RepairNames();

		using (Assert.Multiple())
		{
			await Assert.That(field.Definition.Name!.Value).IsEqualTo("Defeated__BackingField").Because("otherwise this test shows nothing");
			await Assert.That(body.Instructions.Single(i => i.OpCode == CilOpCodes.Stfld).Operand).IsSameReferenceAs(field.Definition);
		}
	}

	[Test]
	public async Task MethodsOfTheModuleStayDefinitions()
	{
		ManagedMethod method = fixture.AddMethod("Rest", null);
		ManagedMethod setHealth = Game.FindMethod("Unit", "SetHealth");
		GeneratedBody body = fixture.Generate(EmissionFixture.Lift(method, (t, r) => r.Call(0, setHealth, [t.Argument(0, Game.Unit), t.Constant(5, 32)])));

		new GeneratedBodyImporter().Attach(method.Definition, body);

		await Assert.That(body.Body.Instructions.Single(i => i.OpCode == CilOpCodes.Call).Operand).IsSameReferenceAs(setHealth.Definition);
	}

	/// <summary>
	/// Generates <c>field = argument;</c>.
	/// </summary>
	private CilMethodBody Recover(ManagedMethod method, ManagedField field)
	{
		GeneratedBody body = fixture.Generate(EmissionFixture.Lift(method, (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, Game.Unit), field), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		}));
		new GeneratedBodyImporter().Attach(method.Definition, body);
		return method.Definition.CilMethodBody!;
	}

	private ManagedField AddGeneratedField(string name)
	{
		ManagedField field = fixture.AddField(Game.Unit.Definition!, name, Game.Int32, FieldAttributes.Private);
		TypeReference attribute = new(Game.Scripts, Game.Scripts.CorLibTypeFactory.CorLibScope, "System.Runtime.CompilerServices", "CompilerGeneratedAttribute");
		MemberReference constructor = new(attribute, ".ctor", MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void));
		field.Definition.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature()));
		return field;
	}

	private void RepairNames()
	{
		BaseManager manager = new(_ => { });
		manager.Add(Game.Scripts.Assembly!);
		new ObfuscationRepairProcessor().Process(new GameData(new GameBundle(), UnityVersion.Parse("2022.3.62f3"), manager, null));
	}
}
