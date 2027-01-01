using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Generates bodies with exception handlers and looks at the source code. Every body is proven, too.
/// </summary>
internal class HandlerGenerationTests
{
	private const MethodAttributes FinalizerAttributes = MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig;

	private readonly EmissionFixture fixture = new();
	private readonly ProofSamplesWithHandlers samples;

	public HandlerGenerationTests()
	{
		samples = new ProofSamplesWithHandlers(fixture.Game, new ProofSamples(fixture.Game));
	}

	[Test]
	public async Task CopiesOnAllWaysAreOneFinallyBlock()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Print(samples.Guard())).IsEqualTo("try { P_0.Tick(); } finally { Unit.count = 1; }");
			await Assert.That(Print(samples.Early())).IsEqualTo("try { P_0.Tick(); if (P_1) { return 1; } P_0.Tick(); return 0; } finally { Unit.count = 2; }");
		}
	}

	/// <summary>
	/// Older versions of IL2CPP write the block once, with a variable that says whether there is an exception.
	/// </summary>
	[Test]
	public async Task ASharedBlockIsAFinallyBlockIfTheExceptionGoesOn()
	{
		LiftedMethod lifted = samples.Shared().Lift(new TermFactory(EngineLimits.Default));
		LiftedMethod thrown = samples.Shared(false).Lift(new TermFactory(EngineLimits.Default));

		using (Assert.Multiple())
		{
			await Assert.That(PassedExceptions.HasAny(lifted)).IsTrue();
			await Assert.That(Print(PassedExceptions.Apply(lifted))).IsEqualTo("try { P_0.Tick(); } finally { Unit.count = 1; }");
			await Assert.That(fixture.Check(lifted, fixture.Generate(PassedExceptions.Apply(lifted))).IsAccepted).IsTrue();
			await Assert.That(PassedExceptions.HasAny(thrown)).IsFalse();
			await Assert.That(PassedExceptions.Apply(thrown)).IsSameReferenceAs(thrown);
		}
	}

	/// <summary>
	/// Only an exception that comes from a handler on every way can go on.
	/// </summary>
	[Test]
	public async Task AnotherExceptionDoesNotGoOn()
	{
		SampleGame game = fixture.Game;
		ManagedType type = game.FindSystemType("Exception");
		ManagedMethod method = fixture.AddMethod(game.Unit.Definition!, "Mixed", MethodAttributes.Public | MethodAttributes.Static, null, [game.Unit, type]);
		TermFactory t = new(EngineLimits.Default);
		Term caught = CaughtException.Create(t, game.Model, 1);
		Term thrown = t.Symbol(2, 0, 64, type);
		LiftedMethod lifted = ProofSamples.Method(method, t,
			FlowSamples.Block(t, 0, [], [], r =>
			{
				r.CheckNotNull(0, t.Argument(0, game.Unit));
				r.VirtualCall(0, game.FindMethod("Unit", "Tick"), [t.Argument(0, game.Unit)]);
				return BlockExit.Jump(new BlockEdge(2, [t.Argument(1, type)]));
			}).Change(new BlockEdge(1, [])),
			ProofSamplesWithHandlers.Handler(FlowSamples.Block(t, 1, [], [caught], r => BlockExit.Jump(new BlockEdge(2, [caught]))), caught),
			FlowSamples.Block(t, 2, [thrown], [thrown], r => BlockExit.Throw(thrown, true)));

		await Assert.That(PassedExceptions.HasAny(lifted)).IsFalse();
	}

	[Test]
	public async Task TestsOfTheTypeAreCatchBlocks()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Print(samples.Rescue())).IsEqualTo("int num = P_1; try { P_0.Tick(); num++; P_0.Tick(); } catch (FormatException) { num *= 2; } return num;");
			await Assert.That(Print(samples.Report())).IsEqualTo("try { P_0.Tick(); } catch { Unit.count = 3; throw; }");
			await Assert.That(Print(samples.Choose())).IsEqualTo("try { P_0.Tick(); } catch (FormatException) { return 1; } catch (OverflowException) { return 2; } return 0;");
			await Assert.That(Print(samples.Wrap())).IsEqualTo("try { while (true) { P_0.Tick(); } } catch (FormatException ex) { Exception ex2 = ex; throw ex2; }");
		}
	}

	[Test]
	public async Task BlocksCanBeInOthers()
	{
		await Assert.That(Print(samples.Nested())).IsEqualTo("try { try { P_0.Tick(); } finally { P_0.Tick(); } } catch { Unit.count = 5; }");
	}

	/// <summary>
	/// If no handler inside of a <c>try</c> block can throw, only an exception that they do not take gets to its <c>finally</c> block.
	/// </summary>
	[Test]
	public async Task ABlockCanBeThereForWhatTheOthersDoNotTake()
	{
		await Assert.That(Print(samples.Rest())).IsEqualTo("try { P_0.Tick(); } catch (FormatException) { Unit.count = 3; } finally { Unit.count = 1; }");
	}

	[Test]
	public async Task ATestThatLeadsToACopyIsInTheBlock()
	{
		await Assert.That(Print(samples.Maybe())).IsEqualTo("try { if (P_1) { P_0.Tick(); } } finally { Unit.count = 1; }");
	}

	/// <summary>
	/// If a way out of the block does something else, the handler is no <c>finally</c> block.
	/// </summary>
	[Test]
	public async Task ACopyThatDiffersIsNoCopy()
	{
		ProofSample guard = samples.Guard();
		LiftedMethod lifted = guard.Lift(new TermFactory(EngineLimits.Default));
		Effect store = lifted.Blocks[1].Effects[0];
		LiftedBlock changed = FlowSamples.Block(lifted.Terms, 1, [], lifted.Blocks[1].KnownNonNull, r =>
		{
			r.Store(0, store.Arguments[0], store.Type!, lifted.Terms.Constant(2, 32));
			return lifted.Blocks[1].Exit;
		});

		await Assert.That(Print(new LiftedMethod(lifted.Method, lifted.Terms, [], lifted.Blocks.SetItem(1, changed)))).IsEqualTo("try { P_0.Tick(); } catch { Unit.count = 1; throw; } Unit.count = 2;");
	}

	/// <summary>
	/// A compiler can make two handlers of one if it knows more about a value on some of the ways.
	/// </summary>
	[Test]
	public async Task EqualHandlersAreOne()
	{
		await Assert.That(Print(samples.Doubled())).IsEqualTo("int num = 5; try { P_0.Tick(); num = Unit.count; P_0.Tick(); } finally { Unit.count = num; } return num;");
	}

	/// <summary>
	/// The native compiler clears the variable first, loads the object behind it, and has a store at the end of the block that cannot throw.
	/// </summary>
	[Test]
	public async Task ALockStatementComesBack()
	{
		SampleGame game = fixture.Game;
		(ManagedMethod enter, ManagedMethod leave) = game.AddMonitor();
		TermFactory t = new(EngineLimits.Default);
		Term unit = t.Argument(0, game.Unit);
		Term place = t.FieldAddress(unit, game.FindField("Unit", "target"));
		Term taken = t.VariableAddress(0, game.Boolean);
		Term count = t.FieldAddress(null, game.FindField("Unit", "count"));
		Term caught = CaughtException.Create(t, game.Model, 6);
		Term exception = t.Symbol(8, 0, 64, game.FindSystemType("Exception"));
		ImmutableArray<LiftedBlock> blocks =
		[
			FlowSamples.Block(t, 0, [], [], r =>
			{
				r.CheckNotNull(0, unit);
				r.Store(0, taken, game.Boolean, t.Constant(0, 8));
				return BlockExit.Jump(new BlockEdge(1, []));
			}),
			FlowSamples.Block(t, 1, [], [unit], r =>
			{
				Term gate = LoadGate(r);
				r.Call(0, enter, [gate, taken]);
				// This cannot change the variable, although the next block only knows that some calls came before.
				r.VirtualCall(0, game.FindMethod("Unit", "Tick"), [unit]);
				return BlockExit.Jump(new BlockEdge(2, [gate]));
			}).Change(new BlockEdge(6, [t.Load(t.Memory(1, 0), place, game.Unit)])),
			FlowSamples.Block(t, 2, [Gate(2)], [], r =>
			{
				r.Store(0, count, game.Int32, t.Constant(1, 32));
				return BlockExit.Jump(new BlockEdge(3, [Gate(2)]));
			}),
			FlowSamples.Block(t, 3, [Gate(3)], [], r => BlockExit.Branch(IsFree(r), new BlockEdge(5, []), new BlockEdge(4, [Gate(3)]))),
			FlowSamples.Block(t, 4, [Gate(4)], [], r =>
			{
				r.Call(0, leave, [Gate(4)]);
				return BlockExit.Jump(new BlockEdge(5, []));
			}),
			FlowSamples.Block(t, 5, [], [], r => BlockExit.Return(null)),
			ProofSamplesWithHandlers.Handler(FlowSamples.Block(t, 6, [Gate(6)], [caught], r => BlockExit.Branch(IsFree(r), new BlockEdge(8, [caught]), new BlockEdge(7, [Gate(6), caught]))), caught),
			FlowSamples.Block(t, 7, [Gate(7), t.Symbol(7, 1, 64, exception.Type)], [t.Symbol(7, 1, 64, exception.Type)], r =>
			{
				r.Call(0, leave, [Gate(7)]);
				return BlockExit.Jump(new BlockEdge(8, [t.Symbol(7, 1, 64, exception.Type)]));
			}),
			FlowSamples.Block(t, 8, [exception], [exception], r => BlockExit.Rethrow(exception)),
		];

		LiftedMethod lifted = new(fixture.AddMethod(game.Unit.Definition!, "Hold", MethodAttributes.Public | MethodAttributes.Static, null, [game.Unit]), t, [new FrameVariable(0, game.Boolean)], blocks);
		await Assert.That(Print(lifted)).IsEqualTo("lock (P_0.target) { P_0.Tick(); count = 1; }");

		Term Gate(int block)
		{
			return t.Symbol(block, 0, 64, game.Unit);
		}

		Term LoadGate(EffectRecorder recorder)
		{
			return recorder.Load(place, game.Unit);
		}

		Term IsFree(EffectRecorder recorder)
		{
			return t.IsZero(recorder.Load(taken, game.Boolean));
		}
	}

	/// <summary>
	/// A finalizer that calls the one of the base class at the end of a <c>try</c> block is a destructor. In any other form, C# has no name for it.
	/// </summary>
	[Test]
	public async Task AFinalizerIsADestructor()
	{
		SampleGame game = fixture.Game;
		ManagedMethod parent = fixture.AddMethod(game.FindType("Entity").Definition!, "Finalize", FinalizerAttributes, null, []);
		ManagedMethod finalizer = fixture.AddMethod(game.Unit.Definition!, "Finalize", FinalizerAttributes, null, []);
		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(LiftFinalizer(finalizer, null))).IsEqualTo(StubReason.CompilerGeneratedMember).Because("the call of the base class is missing");
			await Assert.That(PrintUnit(finalizer, LiftFinalizer(finalizer, parent))).Contains("~Unit() { count = 1; Tick(); }");
		}
	}

	/// <summary>
	/// The finalizer of <see cref="object"/> does nothing, so a linker can leave out its call. The compiler adds it again. The handler is still
	/// there, but it is empty.
	/// </summary>
	[Test]
	public async Task ADestructorDoesNotNeedTheCallOfAnEmptyFinalizer()
	{
		ManagedMethod finalizer = fixture.AddMethod(fixture.Game.Unit.Definition!, "Finalize", FinalizerAttributes, null, []);

		await Assert.That(PrintUnit(finalizer, LiftFinalizer(finalizer, null))).Contains("~Unit() { try { count = 1; Tick(); } finally { } }");
	}

	/// <param name="finalizer">The finalizer.</param>
	/// <param name="parent">The one of the base class if the machine code calls it.</param>
	private LiftedMethod LiftFinalizer(ManagedMethod finalizer, ManagedMethod? parent)
	{
		SampleGame game = fixture.Game;
		TermFactory t = new(EngineLimits.Default);
		Term self = t.Argument(0, game.Unit);
		Term caught = CaughtException.Create(t, game.Model, 2);
		return ProofSamples.Method(finalizer, t,
			FlowSamples.Block(t, 0, [], [self], r =>
			{
				r.Store(0, t.FieldAddress(null, game.FindField("Unit", "count")), game.Int32, t.Constant(1, 32));
				r.VirtualCall(0, game.FindMethod("Unit", "Tick"), [self]);
				return BlockExit.Jump(new BlockEdge(1, []));
			}).Change(new BlockEdge(2, [])),
			FlowSamples.Block(t, 1, [], [self], r => End(r, BlockExit.Jump(new BlockEdge(3, [])))),
			ProofSamplesWithHandlers.Handler(FlowSamples.Block(t, 2, [], [self, caught], r => End(r, BlockExit.Rethrow(caught))), caught),
			FlowSamples.Block(t, 3, [], [self], r => BlockExit.Return(null)));

		BlockExit End(EffectRecorder recorder, BlockExit exit)
		{
			if (parent is not null)
			{
				recorder.Call(0, parent, [self]);
			}
			return exit;
		}
	}

	private string PrintUnit(ManagedMethod finalizer, LiftedMethod lifted)
	{
		GeneratedBody body = fixture.Generate(lifted);
		if (!fixture.Check(lifted, body).IsAccepted)
		{
			return "refused";
		}
		new GeneratedBodyImporter().Attach(finalizer.Definition, body);
		return string.Join(' ', fixture.PrintType(fixture.Game.Unit).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}

	private string Print(ProofSample sample)
	{
		return Print(sample.Lift(new TermFactory(EngineLimits.Default)));
	}

	/// <summary>
	/// The source of the method in one line.
	/// </summary>
	private string Print(LiftedMethod lifted)
	{
		return string.Join(' ', fixture.Print(lifted).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}
}
