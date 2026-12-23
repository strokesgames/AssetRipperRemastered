using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Conditions of the machine code that make no difference, as the one for negative numbers in front of a square root.
/// </summary>
internal class EqualBranchesTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	public EqualBranchesTests()
	{
		Game.AddNumberMethods();
	}

	private SampleGame Game => fixture.Game;

	private ManagedType NumberMethods => Game.Model.NumberMethods.FindAll(NumberFunction.SquareRoot, 64)[0].Owner;

	private Term Number => terms.Argument(1, Game.Single);

	private Term IsNegative => terms.FloatCompare(TermKind.FloatGreater, terms.Constant(0, 32), Number);

	/// <summary>
	/// <c>return (float)Math.Sqrt(x);</c>, where one way uses the instruction and the other one calls the function.
	/// </summary>
	[Test]
	public async Task ASquareRootNeedsNoCondition()
	{
		LiftedMethod method = CreateRoot(NumberFunction.SquareRoot, NumberFunction.SquareRoot);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(method)).IsEqualTo("return (float)Math.Sqrt(P_0);");
			await Assert.That(EqualBranches.Apply(method).Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Return);
		}
	}

	/// <summary>
	/// The checker compares both ways of the machine code with the single one of the body.
	/// </summary>
	[Test]
	public async Task TheCheckerRefusesAConditionThatIsMissing()
	{
		LiftedMethod original = CreateRoot(NumberFunction.SquareRoot, NumberFunction.Logarithm);
		LiftedMethod changed = CreateRoot(NumberFunction.SquareRoot, NumberFunction.SquareRoot);

		using (Assert.Multiple())
		{
			await Assert.That(EqualBranches.Apply(original)).IsEqualTo(original);
			await Assert.That(fixture.Check(original, fixture.Generate(changed)).IsAccepted).IsFalse();
		}
	}

	/// <summary>
	/// <c>return x / (float)Math.Sqrt(x);</c>, where both ways meet before the division.
	/// </summary>
	[Test]
	public async Task TheNextBlockIsAPartOfTheStatement()
	{
		Term root = terms.Symbol(3, 0, 32, Game.Single);
		LiftedMethod method = CreateMeeting(CreateBlock(3, [root], r => BlockExit.Return(terms.FloatOperation(TermKind.FloatDivide, Number, root))));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(method)).IsEqualTo("return P_0 / (float)Math.Sqrt(P_0);");
			await Assert.That(EqualBranches.Apply(method).Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Return);
		}
	}

	/// <summary>
	/// <c>float root = 5; if (x &gt; 5) { root = (float)Math.Sqrt(x); } return x / root;</c>, where another way leads to the division.
	/// </summary>
	[Test]
	public async Task ABlockWithAnotherWayStaysAlone()
	{
		Term root = terms.Symbol(4, 0, 32, Game.Single);
		Term five = terms.Constant(0x40A00000, 32);
		ManagedMethod run = fixture.AddMethod("Run", Game.Single, Game.Single);
		LiftedMethod method = new(run, terms, [],
		[
			CreateBlock(0, [], r => BlockExit.Branch(terms.FloatCompare(TermKind.FloatGreater, Number, five), new BlockEdge(1, []), new BlockEdge(4, [five]))),
			CreateBlock(1, [], r =>
			{
				r.InitializeClass(0, NumberMethods);
				return BlockExit.Branch(IsNegative, new BlockEdge(2, []), new BlockEdge(3, []));
			}),
			CreateBlock(2, [], r => BlockExit.Jump(new BlockEdge(4, [terms.FloatFunction(NumberFunction.SquareRoot, Number)]))),
			CreateBlock(3, [], r => BlockExit.Jump(new BlockEdge(4, [terms.FloatFunction(NumberFunction.SquareRoot, Number)]))),
			CreateBlock(4, [root], r => BlockExit.Return(terms.FloatOperation(TermKind.FloatDivide, Number, root))),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(method)).IsEqualTo("float num = 5f;\nif (P_0 > 5f)\n{\nnum = (float)Math.Sqrt(P_0);\n}\nreturn P_0 / num;");
			await Assert.That(EqualBranches.Apply(method).Blocks[1].Exit.Kind).IsEqualTo(BlockExitKind.Jump);
		}
	}

	/// <summary>
	/// <c>if (0 &gt; x) { Tick(); }</c>
	/// </summary>
	[Test]
	public async Task ABlockThatDoesSomethingKeepsItsCondition()
	{
		ManagedMethod run = fixture.AddMethod("Run", null, Game.Single);
		LiftedMethod method = new(run, terms, [],
		[
			CreateBlock(0, [], r => BlockExit.Branch(IsNegative, new BlockEdge(1, []), new BlockEdge(2, []))),
			CreateBlock(1, [], r =>
			{
				r.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [terms.Argument(0, Game.Unit)]);
				return BlockExit.Return(null);
			}),
			CreateBlock(2, [], r => BlockExit.Return(null)),
		]);

		await Assert.That(EqualBranches.Apply(method)).IsEqualTo(method);
	}

	private LiftedMethod CreateRoot(NumberFunction negative, NumberFunction positive)
	{
		ManagedMethod method = fixture.AddMethod($"Compute{negative}{positive}", Game.Single, Game.Single);
		return new LiftedMethod(method, terms, [],
		[
			CreateBlock(0, [], r =>
			{
				r.InitializeClass(0, NumberMethods);
				return BlockExit.Branch(IsNegative, new BlockEdge(1, []), new BlockEdge(2, []));
			}),
			CreateBlock(1, [], r => BlockExit.Return(terms.FloatFunction(negative, Number))),
			CreateBlock(2, [], r => BlockExit.Return(terms.FloatFunction(positive, Number))),
		]);
	}

	private LiftedMethod CreateMeeting(LiftedBlock last)
	{
		ManagedMethod method = fixture.AddMethod("Compute", Game.Single, Game.Single);
		Term root = terms.FloatFunction(NumberFunction.SquareRoot, Number);
		return new LiftedMethod(method, terms, [],
		[
			CreateBlock(0, [], r =>
			{
				r.InitializeClass(0, NumberMethods);
				return BlockExit.Branch(IsNegative, new BlockEdge(1, []), new BlockEdge(2, []));
			}),
			CreateBlock(1, [], r => BlockExit.Jump(new BlockEdge(3, [root]))),
			CreateBlock(2, [], r => BlockExit.Jump(new BlockEdge(3, [root]))),
			last,
		]);
	}

	private LiftedBlock CreateBlock(int index, ImmutableArray<Term> parameters, Func<EffectRecorder, BlockExit> lift)
	{
		EffectRecorder recorder = new(terms, index, [], []);
		BlockExit exit = lift(recorder);
		return new LiftedBlock(index, (ulong)index, parameters, [], [], [.. recorder.Effects], exit);
	}
}
