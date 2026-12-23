using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Stores to variables of the frame that nothing reads.
/// </summary>
internal class DeadFrameStoresTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly ManagedMethod caller;
	private readonly ManagedMethod read;
	private readonly ManagedMethod assign;

	/// <summary>
	/// <c>static void Read(ref int value)</c> and <c>static void Assign(out int value)</c>
	/// </summary>
	public DeadFrameStoresTests()
	{
		TypeDefinition unit = Game.Unit.Definition!;
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		caller = fixture.AddMethod("Run", Game.Int32);
		read = fixture.AddMethod(unit, "Read", MethodAttributes.Public | MethodAttributes.Static, null, reference);
		assign = fixture.AddMethod(unit, "Assign", MethodAttributes.Public | MethodAttributes.Static, null, reference);
		assign.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "value", ParameterAttributes.Out));
	}

	private SampleGame Game => fixture.Game;

	private Term First => terms.VariableAddress(0, Game.Int32);

	private Term Second => terms.VariableAddress(1, Game.Int32);

	[Test]
	public async Task AStoreThatNothingReadsIsDead()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Count(Block(0, BlockExit.Return(null), r => Store(r, First, 5)))).IsEqualTo(0);
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				Store(r, First, 5);
				r.Call(0, read, [First]);
			}))).IsEqualTo(1);
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				r.Call(0, read, [First]);
				Store(r, First, 5);
			}))).IsEqualTo(0);
		}
	}

	[Test]
	public async Task OtherVariablesStayAsTheyAre()
	{
		await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
		{
			Store(r, First, 5);
			Store(r, Second, 6);
		}))).IsEqualTo(1);
	}

	[Test]
	public async Task AnOutParameterDoesNotReadTheVariable()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				Store(r, First, 5);
				r.Call(0, assign, [First]);
				r.Call(0, read, [First]);
			}))).IsEqualTo(0);
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				Store(r, First, 5);
				r.Call(0, read, [First]);
				r.Call(0, assign, [First]);
			}))).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The block behind it reads the variable from the memory at its start.
	/// </summary>
	[Test]
	public async Task ALaterBlockCanReadTheVariable()
	{
		LiftedBlock first = Block(0, BlockExit.Jump(new BlockEdge(1, [])), r => Store(r, First, 5));
		EffectRecorder recorder = new(terms, 1, [], []);
		LiftedBlock reader = Block(1, BlockExit.Return(recorder.Load(First, Game.Int32)), r => { });
		LiftedBlock other = Block(1, BlockExit.Return(recorder.Load(Second, Game.Int32)), r => { });

		using (Assert.Multiple())
		{
			await Assert.That(Count(first, reader)).IsEqualTo(1);
			await Assert.That(Count(first, other)).IsEqualTo(0);
		}
	}

	/// <summary>
	/// <c>ref int place = ref Find(ref x); x = 5; Read(ref place);</c>, where nobody knows whether the place is <c>x</c>.
	/// </summary>
	[Test]
	public async Task AnAddressThatAMethodReturnsCanLeadToTheVariable()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		ManagedMethod find = fixture.AddMethod(Game.Unit.Definition!, "Find", MethodAttributes.Public | MethodAttributes.Static, reference, reference);
		EffectRecorder recorder = new(terms, 1, [], []);
		Term place = terms.Symbol(1, 0, 64, reference);
		LiftedBlock reader = new(1, 0, [place], [], [], [], BlockExit.Return(recorder.Load(place, Game.Int32)));

		using (Assert.Multiple())
		{
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				Term found = r.Call(0, find, [First])!;
				Store(r, First, 5);
				r.Call(0, read, [found]);
			}))).IsEqualTo(1);
			await Assert.That(Count(Block(0, BlockExit.Return(null), r =>
			{
				r.Call(0, find, [First]);
				Store(r, First, 5);
			}))).IsEqualTo(0);
			await Assert.That(Count(Block(0, BlockExit.Jump(new BlockEdge(1, [terms.Result(0, 0, reference)])), r =>
			{
				r.Call(0, find, [First]);
				Store(r, First, 5);
			}), reader)).IsEqualTo(1);
		}
	}

	/// <summary>
	/// In a loop, the start of the block comes after its end.
	/// </summary>
	[Test]
	public async Task TheNextRoundCanReadTheVariable()
	{
		EffectRecorder recorder = new(terms, 0, [], []);
		Term old = recorder.Load(First, Game.Int32);
		Term condition = terms.Equal(old, terms.Constant(0, 32));

		using (Assert.Multiple())
		{
			await Assert.That(Count(Block(0, BlockExit.Branch(condition, new BlockEdge(0, []), new BlockEdge(1, [])), r => Store(r, First, 5)), Block(1, BlockExit.Return(null), r => { }))).IsEqualTo(1);
			await Assert.That(Count(Block(0, BlockExit.Branch(condition, new BlockEdge(1, []), new BlockEdge(1, [])), r => Store(r, First, 5)), Block(1, BlockExit.Return(null), r => { }))).IsEqualTo(0).Because("nothing comes back");
		}
	}

	/// <summary>
	/// The number of effects that are left if only the first variable counts.
	/// </summary>
	private int Count(params LiftedBlock[] blocks)
	{
		ImmutableArray<FrameVariable> variables = [new FrameVariable(0, Game.Int32), new FrameVariable(1, Game.Int32)];
		LiftedMethod method = DeadFrameStores.Remove(new LiftedMethod(caller, terms, variables, [.. blocks]), new HashSet<int> { 0 });
		return method.Blocks.Sum(b => b.Effects.Count(e => e.Kind is EffectKind.Store));
	}

	private LiftedBlock Block(int index, BlockExit exit, Action<EffectRecorder> record)
	{
		EffectRecorder recorder = new(terms, index, [], []);
		record(recorder);
		return new LiftedBlock(index, 0, [], [], [], [.. recorder.Effects], exit);
	}

	private void Store(EffectRecorder recorder, Term address, uint value)
	{
		recorder.Store(0, address, Game.Int32, terms.Constant(value, 32));
	}
}
