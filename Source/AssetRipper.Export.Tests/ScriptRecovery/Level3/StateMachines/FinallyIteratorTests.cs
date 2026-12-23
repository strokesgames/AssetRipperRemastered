using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The machine code of <c>try { yield return 1; GetCount(); } finally { Clean(); }</c>.
/// </summary>
/// <remarks>
/// Native compilers put the method of the <c>finally</c> block into <c>MoveNext</c> and into <c>Dispose</c>, and Clang also puts
/// <c>Dispose</c> into the handler around the iterator.
/// </remarks>
internal class FinallyIteratorTests
{
	private const int Outside = -1;
	private const int Inside = -3;

	private readonly SampleIterator iterator = new();
	private readonly ManagedMethod clean;
	private readonly ManagedMethod dispose;

	private SampleGame Game => iterator.Game;

	private EmissionFixture Fixture => iterator.Fixture;

	private ManagedMethod Work => Game.FindMethod("Unit", "GetCount");

	public FinallyIteratorTests()
	{
		clean = Fixture.AddMethod(Game.Unit.Definition!, "Clean", MethodAttributes.Public | MethodAttributes.Static, null);
		Fixture.Define(iterator.States, "<>m__Finally1", MethodAttributes.Private, null, [], (t, r) =>
		{
			Leave(t, r);
			return null;
		});
		dispose = Game.Model.GetManagedMethod(iterator.States, iterator.States.Definition!.Methods.Single(m => m.Name == "System.IDisposable.Dispose"), []);
		Fixture.Meanings[dispose] = new CalleeMeaning(LiftDispose());
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheHandlerIsAroundEverythingAndCallsDispose(bool isDisposeInHandler)
	{
		LiftedMethod method = LiftMoveNext(isDisposeInHandler);
		GeneratedBody body = Fixture.Generate(method);

		using (Assert.Multiple())
		{
			await Assert.That(LiftedMethodValidator.FindProblem(method)).IsNull();
			await Assert.That(Fixture.Check(method, body).IsAccepted).IsTrue();
			await Assert.That(Fixture.Check(LiftMoveNext(!isDisposeInHandler), body).IsAccepted).IsFalse().Because("the body says whether the code of a method is in place of its call");
			await Assert.That(body.Body.ExceptionHandlers).HasCount().EqualTo(1);
			await Assert.That(((CilInstructionLabel)body.Body.ExceptionHandlers[0].TryStart!).Instruction).IsSameReferenceAs(body.Body.Instructions[0]);
			await Assert.That(FindCalls(body, "System.IDisposable.Dispose")).IsEqualTo(1);
			await Assert.That(FindCalls(body, "<>m__Finally1")).IsEqualTo(1);
			await Assert.That(FindCalls(body, "Clean")).IsEqualTo(0).Because("the finally block has it");
		}
	}

	/// <summary>
	/// If the handler does anything else than <c>Dispose</c>, the call would be wrong.
	/// </summary>
	[Test]
	[Arguments(Inside, 2)]
	[Arguments(-5, 1)]
	public async Task AnotherHandlerIsNotDispose(int inside, int waiting)
	{
		LiftedMethod other = LiftMoveNext(true, inside, waiting);
		GeneratedBody right = Fixture.Generate(LiftMoveNext(true));

		using (Assert.Multiple())
		{
			await Assert.That(Fixture.Check(other, right).IsAccepted).IsFalse();
			await Assert.That(GetDisposeCalls()).IsEqualTo(0);
		}

		int GetDisposeCalls()
		{
			try
			{
				return FindCalls(Fixture.Generate(other), "System.IDisposable.Dispose");
			}
			catch (StubException)
			{
				return 0;
			}
		}
	}

	private static int FindCalls(GeneratedBody body, string name)
	{
		return body.Body.Instructions.Count(i => i.OpCode.Code is CilCode.Call or CilCode.Callvirt && i.Operand is AsmResolver.DotNet.IMethodDescriptor callee && callee.Name == name);
	}

	/// <summary>
	/// What the method of the <c>finally</c> block does.
	/// </summary>
	private void Leave(TermFactory terms, EffectRecorder recorder)
	{
		SetState(terms, recorder, Outside);
		recorder.Call(0, clean, []);
	}

	private void SetState(TermFactory terms, EffectRecorder recorder, int state)
	{
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, iterator.States), iterator.State), Game.Int32, terms.Constant(unchecked((uint)state), 32));
	}

	private Term IsState(TermFactory terms, int block, int state)
	{
		return terms.Equal(terms.Load(terms.Memory(block, 0), terms.FieldAddress(terms.Argument(0, iterator.States), iterator.State), Game.Int32), terms.Constant(unchecked((uint)state), 32));
	}

	private LiftedMethod LiftDispose()
	{
		TermFactory terms = new(EngineLimits.Default);
		return new LiftedMethod(dispose, terms, [],
		[
			Block(terms, 0, r => BlockExit.Branch(IsState(terms, 0, Inside), new BlockEdge(2, []), new BlockEdge(1, []))),
			Block(terms, 1, r => BlockExit.Branch(IsState(terms, 1, 1), new BlockEdge(2, []), new BlockEdge(3, []))),
			Block(terms, 2, r =>
			{
				Leave(terms, r);
				return BlockExit.Jump(new BlockEdge(3, []));
			}),
			Block(terms, 3, r => BlockExit.Return(null)),
		]);
	}

	/// <param name="isDisposeInHandler">Whether the handler has the code of <c>Dispose</c> and not a call.</param>
	/// <param name="inside">The state inside of the <c>try</c> block for which the code in the handler looks.</param>
	/// <param name="waiting">The other state for which it looks.</param>
	private LiftedMethod LiftMoveNext(bool isDisposeInHandler, int inside = Inside, int waiting = 1)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, iterator.States);
		BlockEdge handler = new(8, []);
		List<LiftedBlock> blocks =
		[
			Block(terms, 0, r => BlockExit.Branch(IsState(terms, 0, 0), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(terms, 1, r =>
			{
				SetState(terms, r, Outside);
				SetState(terms, r, Inside);
				r.Store(0, terms.FieldAddress(self, iterator.Current), Game.Int32, terms.Constant(1, 32));
				SetState(terms, r, 1);
				return BlockExit.Return(terms.Constant(1, 8));
			}),
			Block(terms, 2, r => BlockExit.Branch(IsState(terms, 2, 1), new BlockEdge(3, []), new BlockEdge(7, []))),
			Block(terms, 3, r =>
			{
				SetState(terms, r, Inside);
				return BlockExit.Jump(new BlockEdge(4, []));
			}),
			Block(terms, 4, r =>
			{
				r.Call(0, Work, []);
				return BlockExit.Jump(new BlockEdge(5, []));
			}).Change(handler),
			Block(terms, 5, r =>
			{
				SetState(terms, r, Outside);
				return BlockExit.Jump(new BlockEdge(6, []));
			}),
			Block(terms, 6, r =>
			{
				r.Call(0, clean, []);
				return BlockExit.Jump(new BlockEdge(7, []));
			}).Change(handler),
			Block(terms, 7, r => BlockExit.Return(terms.Constant(0, 8))),
		];
		Term exception = terms.Symbol(8, int.MaxValue, 64, Game.Model.ExceptionType);
		if (!isDisposeInHandler)
		{
			blocks.Add(Catch(r =>
			{
				r.Call(0, dispose, [self]);
				return BlockExit.Rethrow(exception);
			}));
		}
		else
		{
			Term[] passed = [.. Enumerable.Range(9, 3).Select(i => terms.Symbol(i, 0, 64, Game.Model.ExceptionType))];
			blocks.AddRange(
			[
				Catch(r => BlockExit.Branch(IsState(terms, 8, inside), new BlockEdge(10, [exception]), new BlockEdge(9, [exception]))),
				Block(terms, 9, r => BlockExit.Branch(IsState(terms, 9, waiting), new BlockEdge(10, [passed[0]]), new BlockEdge(11, [passed[0]])), passed[0]),
				Block(terms, 10, r =>
				{
					Leave(terms, r);
					return BlockExit.Jump(new BlockEdge(11, [passed[1]]));
				}, passed[1]),
				Block(terms, 11, r => BlockExit.Rethrow(passed[2]), passed[2]),
			]);
		}
		return new LiftedMethod(iterator.MoveNext, terms, [], [.. blocks]);

		LiftedBlock Catch(Func<EffectRecorder, BlockExit> run)
		{
			LiftedBlock block = Block(terms, 8, run);
			return new LiftedBlock(8, 8, [], [self, exception], [], block.Effects, block.Exit) { Exception = exception };
		}
	}

	private LiftedBlock Block(TermFactory terms, int index, Func<EffectRecorder, BlockExit> run, params ImmutableArray<Term> parameters)
	{
		ImmutableArray<Term> known = [terms.Argument(0, iterator.States), .. parameters];
		EffectRecorder recorder = new(terms, index, known, []);
		BlockExit exit = run(recorder);
		return new LiftedBlock(index, (ulong)index, parameters, known, [], [.. recorder.Effects], exit);
	}
}
