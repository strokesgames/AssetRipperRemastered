using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// Which of several methods with the same code fits the types of the arguments.
/// </summary>
internal class CalleeHabitsTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly ManagedType token;
	private readonly ManagedType ticket;
	private readonly ManagedType purse;

	public CalleeHabitsTests()
	{
		token = AddStructure("Token");
		ticket = AddStructure("Ticket");
		purse = AddStructure("Purse", token);
	}

	/// <summary>
	/// The number in a token could be the one in a ticket as far as the machine is concerned, but the source would have to say why.
	/// </summary>
	[Test]
	public async Task ThePartsOfOneStructureAreNoOtherStructure()
	{
		Term number = terms.Member(terms.Argument(0, token), 0, fixture.Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Fits(ticket, terms.Aggregate(ticket, [number]))).IsFalse();
			await Assert.That(Fits(ticket, terms.Argument(0, ticket))).IsTrue();
			await Assert.That(Fits(fixture.Game.Int32, number)).IsTrue();
			await Assert.That(Fits(ticket, terms.Aggregate(ticket, [terms.Add(number, terms.Constant(1, 32))]))).IsTrue().Because("that is a new number");
		}
	}

	[Test]
	public async Task AStructureInsideOfAnotherOneIsStillThatStructure()
	{
		Term number = terms.Member(terms.Argument(0, purse), 1, fixture.Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Fits(token, terms.Aggregate(token, [number]))).IsTrue();
			await Assert.That(Fits(ticket, terms.Aggregate(ticket, [number]))).IsFalse();
		}
	}

	private bool Fits(ManagedType parameter, Term argument)
	{
		ManagedMethod method = fixture.AddMethod(fixture.Game.Unit.Definition!, "Use", MethodAttributes.Public | MethodAttributes.Static, null, parameter);
		return CalleeHabits.HasOwnTypes(fixture.Game.Model, method, [argument]);
	}

	/// <summary>
	/// Adds a structure with a number and perhaps another structure behind it.
	/// </summary>
	private ManagedType AddStructure(string name, ManagedType? inner = null)
	{
		TypeDefinition type = fixture.AddType(name, fixture.Game.Point.Definition!.BaseType!);
		fixture.AddField(type, "number", fixture.Game.Int32);
		if (inner is not null)
		{
			fixture.AddField(type, "inner", inner);
		}
		return fixture.Game.FindType(name);
	}
}
