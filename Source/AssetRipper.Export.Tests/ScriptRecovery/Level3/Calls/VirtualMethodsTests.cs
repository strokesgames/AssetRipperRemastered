using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// Calls of a method that is two types up, which is what is left when the native compiler puts the override in between into its caller.
/// </summary>
/// <remarks>
/// C# has no name for such a call. A cast would print <c>((Unit)this).Tick()</c>, which calls the caller again until the stack is full.
/// </remarks>
internal class VirtualMethodsTests
{
	private const MethodAttributes Override = MethodAttributes.Public | MethodAttributes.Virtual;

	private readonly EmissionFixture fixture = new();
	private readonly TypeDefinition elite;
	private readonly ManagedMethod unitTick;
	private readonly ManagedMethod bossTick;

	private SampleGame Game => fixture.Game;

	public VirtualMethodsTests()
	{
		unitTick = Game.FindMethod("Unit", "Tick");
		elite = fixture.AddType("Elite", Game.Unit.Definition!);
		bossTick = fixture.AddMethod(fixture.AddType("Boss", elite), "Tick", Override, null);
	}

	/// <summary>
	/// Whether <c>base.Tick()</c> in Boss is the method of Unit, asked in both places that decide about it.
	/// </summary>
	private (bool Engine, bool Matcher) Answers => (VirtualMethods.IsBaseCall(Game.Model, bossTick, unitTick), NativeMethodRecovery.IsOverriddenBaseMethod(bossTick.Definition, unitTick.Definition));

	[Test]
	public async Task ATypeWithoutTheNameIsNotInTheWay()
	{
		fixture.AddMethod(elite, "Rest", Override, null);

		await Assert.That(Answers).IsEqualTo((true, true));
	}

	[Test]
	public async Task AnOverrideInBetweenIsInTheWay()
	{
		fixture.AddMethod(elite, "Tick", Override, null);

		await Assert.That(Answers).IsEqualTo((false, false));
	}

	[Test]
	public async Task AMethodThatHidesTheNameIsInTheWay()
	{
		// public new void Tick()
		fixture.AddMethod(elite, "Tick", MethodAttributes.Public, null);

		await Assert.That(Answers).IsEqualTo((false, false));
	}

	[Test]
	public async Task AnOverloadIsInTheWay()
	{
		// C# does not look at the methods of Unit if one of Elite can take the arguments.
		fixture.AddMethod(elite, "Tick", MethodAttributes.Public, null, Game.Int32);

		await Assert.That(Answers).IsEqualTo((false, false));
	}

	[Test]
	public async Task AnotherMemberWithTheNameIsInTheWay()
	{
		fixture.AddField(elite, "Tick", Game.Int32);

		await Assert.That(Answers).IsEqualTo((false, false));
	}

	/// <summary>
	/// The source names the property, so a method called <c>get_Rank</c> is not needed to hide it.
	/// </summary>
	[Test]
	public async Task AnAccessorHasTheNameOfItsProperty()
	{
		ManagedMethod getter = fixture.AddMethod(Game.Unit.Definition!, "get_Rank", Override | MethodAttributes.NewSlot, Game.Int32);
		PropertyDefinition property = new("Rank", PropertyAttributes.None, PropertySignature.CreateInstance(Game.Int32.Signature));
		property.SetSemanticMethods(getter.Definition, null);
		Game.Unit.Definition!.Properties.Add(property);

		using (Assert.Multiple())
		{
			await Assert.That(VirtualMethods.IsBaseCall(Game.Model, bossTick, getter)).IsTrue();
			fixture.AddField(elite, "Rank", Game.Int32);
			await Assert.That(VirtualMethods.IsBaseCall(Game.Model, bossTick, getter)).IsFalse();
		}
	}
}
