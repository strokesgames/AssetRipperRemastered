using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Methods with exception handlers for the checker.
/// </summary>
/// <remarks>
/// On the machine code side there is only one kind of handler, which gets every exception, and a <c>finally</c> block is there once for each
/// way out.
/// </remarks>
internal sealed class ProofSamplesWithHandlers
{
	private readonly SampleGame game;
	private readonly ProofSamples samples;

	private ManagedMethod Tick => game.FindMethod("Unit", "Tick");
	private ManagedField Count => game.FindField("Unit", "count");
	private ManagedType Format => game.FindSystemType("FormatException");
	private ManagedType Overflow => game.FindSystemType("OverflowException");
	private ManagedType Exception => game.FindSystemType("Exception");

	public ProofSamplesWithHandlers(SampleGame game, ProofSamples samples)
	{
		this.game = game;
		this.samples = samples;
	}

	/// <summary>
	/// All samples.
	/// </summary>
	public ImmutableArray<ProofSample> GetAll()
	{
		return [Guard(), Shared(), Rescue(), Report(), Choose(), Nested(), Rest(), Early(), Wrap()];
	}

	/// <summary><c>static void Guard(Unit unit) { try { unit.Tick(); } finally { Unit.count = 1; } }</c></summary>
	public ProofSample Guard()
	{
		return Guard("Guard", (t, method, tick) =>
		{
			Term caught = Catch(t, 2);
			return ProofSamples.Method(method, t,
				Protect(FlowSamples.Block(t, 0, [], [], r => tick(r, new BlockEdge(1, []))), 2),
				FlowSamples.Block(t, 1, [], [t.Argument(0, game.Unit)], r => SetCount(t, r, 1, BlockExit.Jump(new BlockEdge(3, [])))),
				Handler(FlowSamples.Block(t, 2, [], [caught], r => SetCount(t, r, 1, BlockExit.Rethrow(caught))), caught),
				FlowSamples.Block(t, 3, [], [], r => BlockExit.Return(null)));
		}, t => [new CutPoint(0, 0, []), new CutPoint(2, 7, [])]);
	}

	/// <summary>
	/// The body of <see cref="Guard()"/> for machine code in one of its forms.
	/// </summary>
	/// <param name="name">The name of the method.</param>
	/// <param name="lift">Creates the meaning of the machine code. It gets a function for what is in the <c>try</c> block.</param>
	/// <param name="getCutPoints">The cut points.</param>
	private ProofSample Guard(string name, Func<TermFactory, ManagedMethod, Func<EffectRecorder, BlockEdge, BlockExit>, LiftedMethod> lift, Func<TermFactory, ImmutableArray<CutPoint>> getCutPoints)
	{
		ManagedMethod method = samples.AddMethod(name, samples.VoidType, game.Unit);
		return new ProofSample(method,
			t => lift(t, method, (recorder, next) =>
			{
				recorder.CheckNotNull(0, t.Argument(0, game.Unit));
				recorder.VirtualCall(0, Tick, [t.Argument(0, game.Unit)]);
				return BlockExit.Jump(next);
			}),
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 6),
				new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Endfinally),
				new(CilOpCodes.Ret),
			],
			[],
			getCutPoints,
			[])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Finally, null, 0, 3, 3, 6)],
		};
	}

	/// <summary>
	/// <c>static void Shared(Unit unit) { try { unit.Tick(); } finally { Unit.count = 1; } }</c> from an older version of IL2CPP: the block is
	/// there once, and behind it the exception is thrown if there is one.
	/// </summary>
	/// <param name="hasNoSource">Whether the function that throws the exception gets no method.</param>
	public ProofSample Shared(bool hasNoSource = true)
	{
		return Guard("Shared", (t, method, tick) =>
		{
			Term caught = Catch(t, 1);
			Term passed = t.Symbol(2, 0, 64, Exception);
			Term thrown = t.Symbol(4, 0, 64, Exception);
			return ProofSamples.Method(method, t,
				Protect(FlowSamples.Block(t, 0, [], [], r => tick(r, new BlockEdge(2, [t.Null()]))), 1),
				Handler(FlowSamples.Block(t, 1, [], [caught], r => BlockExit.Jump(new BlockEdge(2, [caught]))), caught),
				FlowSamples.Block(t, 2, [passed], [], r => SetCount(t, r, 1, BlockExit.Branch(t.IsZero(passed), new BlockEdge(3, []), new BlockEdge(4, [passed])))),
				FlowSamples.Block(t, 3, [], [], r => BlockExit.Return(null)),
				FlowSamples.Block(t, 4, [thrown], [thrown], r => BlockExit.Throw(thrown, hasNoSource)));
		}, t => [new CutPoint(0, 0, []), new CutPoint(1, 7, [])]);
	}

	/// <summary>
	/// <c>static int Rescue(Unit unit, int x) { try { unit.Tick(); x = x + 1; unit.Tick(); } catch (FormatException) { x = x * 2; } return x; }</c>
	/// </summary>
	public ProofSample Rescue()
	{
		ManagedMethod method = samples.AddMethod("Rescue", game.Int32, game.Unit, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term caught = Catch(t, 3);
				Term first = Number(t, 1);
				Term second = Number(t, 2);
				Term passed = t.Symbol(6, 0, 64, Exception);
				return ProofSamples.Method(method, t,
					FlowSamples.Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, [t.Argument(1, game.Int32)]))),
					Protect(FlowSamples.Block(t, 1, [first], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(2, [first]));
					}), 3, first),
					Protect(FlowSamples.Block(t, 2, [second], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(5, [t.Add(second, t.Constant(1, 32))]));
					}), 3, t.Add(second, t.Constant(1, 32))),
					Handler(FlowSamples.Block(t, 3, [Number(t, 3)], [caught], r =>
						BlockExit.Branch(t.IsInstance(caught, Format), new BlockEdge(4, [Number(t, 3)]), new BlockEdge(6, [caught]))), caught),
					FlowSamples.Block(t, 4, [Number(t, 4)], [], r => BlockExit.Jump(new BlockEdge(5, [t.Multiply(Number(t, 4), t.Constant(2, 32))]))),
					FlowSamples.Block(t, 5, [Number(t, 5)], [], r => BlockExit.Return(Number(t, 5))),
					FlowSamples.Block(t, 6, [passed], [passed], r => BlockExit.Rethrow(passed)));
			},
			[
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 17),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Mul), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 17),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32],
			t =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 2, [new LocalBinding(0, Number(t, 1))]),
				new CutPoint(3, 19, [new LocalBinding(0, Number(t, 3))]),
				new CutPoint(5, 17, [new LocalBinding(0, Number(t, 5))]),
			],
			[])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, Format, 2, 11, 11, 17)],
		};
	}

	/// <summary><c>static void Report(Unit unit) { try { unit.Tick(); } catch { Unit.count = 3; throw; } }</c></summary>
	public ProofSample Report()
	{
		ManagedMethod method = samples.AddMethod("Report", samples.VoidType, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term caught = Catch(t, 2);
				return ProofSamples.Method(method, t,
					Protect(Call(t, 0), 2),
					FlowSamples.Block(t, 1, [], [t.Argument(0, game.Unit)], r => BlockExit.Return(null)),
					Handler(FlowSamples.Block(t, 2, [], [caught], r => SetCount(t, r, 3, BlockExit.Rethrow(caught))), caught));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 7),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Rethrow),
				new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(2, 8, [])],
			[])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 3, 3, 7)],
		};
	}

	/// <summary>
	/// <c>static int Choose(Unit unit) { try { unit.Tick(); return 0; } catch (FormatException) { return 1; } catch (OverflowException) { return 2; } }</c>
	/// </summary>
	public ProofSample Choose()
	{
		ManagedMethod method = samples.AddMethod("Choose", game.Int32, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term caught = Catch(t, 2);
				Term second = t.Symbol(4, 0, 64, Exception);
				Term third = t.Symbol(6, 0, 64, Exception);
				return ProofSamples.Method(method, t,
					Protect(Call(t, 0), 2),
					FlowSamples.Block(t, 1, [], [], r => BlockExit.Return(t.Constant(0, 32))),
					Handler(FlowSamples.Block(t, 2, [], [caught], r => BlockExit.Branch(t.IsInstance(caught, Format), new BlockEdge(3, []), new BlockEdge(4, [caught]))), caught),
					FlowSamples.Block(t, 3, [], [], r => BlockExit.Return(t.Constant(1, 32))),
					FlowSamples.Block(t, 4, [second], [second], r => BlockExit.Branch(t.IsInstance(second, Overflow), new BlockEdge(5, []), new BlockEdge(6, [second]))),
					FlowSamples.Block(t, 5, [], [], r => BlockExit.Return(t.Constant(2, 32))),
					FlowSamples.Block(t, 6, [third], [third], r => BlockExit.Rethrow(third)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 13),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 13),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 13),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32],
			t => [new CutPoint(0, 0, []), new CutPoint(2, 15, [])],
			[])
		{
			Handlers =
			[
				new ProofSampleHandler(CilExceptionHandlerType.Exception, Format, 0, 5, 5, 9),
				new ProofSampleHandler(CilExceptionHandlerType.Exception, Overflow, 0, 5, 9, 13),
			],
		};
	}

	/// <summary><c>static void Nested(Unit unit) { try { try { unit.Tick(); } finally { unit.Tick(); } } catch { Unit.count = 5; } }</c></summary>
	public ProofSample Nested()
	{
		ManagedMethod method = samples.AddMethod("Nested", samples.VoidType, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term inner = Catch(t, 2);
				Term outer = Catch(t, 3);
				return ProofSamples.Method(method, t,
					Protect(Call(t, 0), 2),
					Protect(FlowSamples.Block(t, 1, [], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(4, []));
					}), 3),
					Handler(Protect(FlowSamples.Block(t, 2, [], [inner], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Rethrow(inner);
					}), 3), inner),
					Handler(FlowSamples.Block(t, 3, [], [outer], r => SetCount(t, r, 5, BlockExit.Return(null))), outer),
					FlowSamples.Block(t, 4, [], [], r => BlockExit.Return(null)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 6),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Endfinally),
				new(CilOpCodes.Leave_S, 11),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Leave_S, 11),
				new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(3, 12, []), new CutPoint(2, 13, [])],
			[])
		{
			Handlers =
			[
				new ProofSampleHandler(CilExceptionHandlerType.Finally, null, 0, 3, 3, 6),
				new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 7, 7, 11),
			],
		};
	}

	/// <summary>
	/// <c>static void Rest(Unit unit) { try { unit.Tick(); } catch (FormatException) { Unit.count = 3; } finally { Unit.count = 1; } }</c>
	/// </summary>
	public ProofSample Rest()
	{
		ManagedMethod method = samples.AddMethod("Rest", samples.VoidType, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term inner = Catch(t, 2);
				Term passed = t.Symbol(4, 0, 64, Exception);
				Term outer = Catch(t, 5);
				return ProofSamples.Method(method, t,
					Protect(Call(t, 0), 2),
					FlowSamples.Block(t, 1, [], [], r => SetCount(t, r, 1, BlockExit.Jump(new BlockEdge(6, [])))),
					Handler(FlowSamples.Block(t, 2, [], [inner], r => BlockExit.Branch(t.IsInstance(inner, Format), new BlockEdge(3, []), new BlockEdge(4, [inner]))), inner),
					FlowSamples.Block(t, 3, [], [], r => SetCount(t, r, 3, BlockExit.Jump(new BlockEdge(1, [])))),
					Protect(FlowSamples.Block(t, 4, [passed], [passed], r => BlockExit.Rethrow(passed)), 5),
					Handler(FlowSamples.Block(t, 5, [], [outer], r => SetCount(t, r, 1, BlockExit.Rethrow(outer))), outer),
					FlowSamples.Block(t, 6, [], [], r => BlockExit.Return(null)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 7),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Leave_S, 7),
				new(CilOpCodes.Leave_S, 11),
				new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Endfinally),
				new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(2, 13, []), new CutPoint(5, 12, [])],
			[])
		{
			Handlers =
			[
				new ProofSampleHandler(CilExceptionHandlerType.Exception, Format, 0, 3, 3, 7),
				new ProofSampleHandler(CilExceptionHandlerType.Finally, null, 0, 8, 8, 11),
			],
		};
	}

	/// <summary>
	/// <c>static int Early(Unit unit, bool stop) { try { unit.Tick(); if (stop) { return 1; } unit.Tick(); } finally { Unit.count = 2; } return 0; }</c>
	/// </summary>
	public ProofSample Early()
	{
		ManagedMethod method = samples.AddMethod("Early", game.Int32, game.Unit, game.Boolean);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term caught = Catch(t, 5);
				return ProofSamples.Method(method, t,
					Protect(FlowSamples.Block(t, 0, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Branch(t.IsZero(t.Argument(1, game.Boolean)), new BlockEdge(2, []), new BlockEdge(1, []));
					}), 5),
					FlowSamples.Block(t, 1, [], [unit], r => SetCount(t, r, 2, BlockExit.Jump(new BlockEdge(4, [t.Constant(1, 32)])))),
					Protect(FlowSamples.Block(t, 2, [], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(3, []));
					}), 5),
					FlowSamples.Block(t, 3, [], [unit], r => SetCount(t, r, 2, BlockExit.Jump(new BlockEdge(4, [t.Constant(0, 32)])))),
					FlowSamples.Block(t, 4, [Number(t, 4)], [], r => BlockExit.Return(Number(t, 4))),
					Handler(FlowSamples.Block(t, 5, [], [caught], r => SetCount(t, r, 2, BlockExit.Rethrow(caught))), caught));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Brfalse_S, 7),
				new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 15),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 13),
				new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Stsfld, Count.Definition), new(CilOpCodes.Endfinally),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32],
			t => [new CutPoint(0, 0, []), new CutPoint(5, 17, [])],
			[])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Finally, null, 0, 10, 10, 13)],
		};
	}

	/// <summary><c>static void Wrap(Unit unit) { while (true) { try { unit.Tick(); } catch (FormatException e) { throw e; } } }</c></summary>
	public ProofSample Wrap()
	{
		ManagedMethod method = samples.AddMethod("Wrap", samples.VoidType, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term caught = Catch(t, 2);
				return ProofSamples.Method(method, t,
					FlowSamples.Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, []))),
					Protect(FlowSamples.Block(t, 1, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(1, []));
					}), 2),
					Handler(FlowSamples.Block(t, 2, [], [caught], r => BlockExit.Branch(t.IsInstance(caught, Format), new BlockEdge(3, [caught]), new BlockEdge(4, [caught]))), caught),
					FlowSamples.Block(t, 3, [t.Symbol(3, 0, 64, Exception)], [t.Symbol(3, 0, 64, Exception)], r => BlockExit.Throw(t.Symbol(3, 0, 64, Exception))),
					FlowSamples.Block(t, 4, [t.Symbol(4, 0, 64, Exception)], [t.Symbol(4, 0, 64, Exception)], r => BlockExit.Rethrow(t.Symbol(4, 0, 64, Exception))));
			},
			[new(CilOpCodes.Nop), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Leave_S, 1), new(CilOpCodes.Throw)],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 1, []), new CutPoint(2, 5, [])],
			[])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, Format, 1, 4, 4, 5)],
		};
	}

	/// <summary>
	/// <c>static void Maybe(Unit unit, bool isWanted) { try { if (isWanted) { unit.Tick(); } } finally { Unit.count = 1; } }</c>, where nothing
	/// says that the test is in the <c>try</c> block.
	/// </summary>
	public ProofSample Maybe()
	{
		ManagedMethod method = samples.AddMethod("Maybe", samples.VoidType, game.Unit, game.Boolean);
		return new ProofSample(method,
			t =>
			{
				Term caught = Catch(t, 3);
				return ProofSamples.Method(method, t,
					FlowSamples.Block(t, 0, [], [], r => BlockExit.Branch(t.IsZero(t.Argument(1, game.Boolean)), new BlockEdge(2, []), new BlockEdge(1, []))),
					Protect(FlowSamples.Block(t, 1, [], [], r =>
					{
						r.CheckNotNull(0, t.Argument(0, game.Unit));
						r.VirtualCall(0, Tick, [t.Argument(0, game.Unit)]);
						return BlockExit.Jump(new BlockEdge(2, []));
					}), 3),
					FlowSamples.Block(t, 2, [], [], r => SetCount(t, r, 1, BlockExit.Jump(new BlockEdge(4, [])))),
					Handler(FlowSamples.Block(t, 3, [], [caught], r => SetCount(t, r, 1, BlockExit.Rethrow(caught))), caught),
					FlowSamples.Block(t, 4, [], [], r => BlockExit.Return(null)));
			},
			[], [], _ => [], []);
	}

	/// <summary>
	/// <c>static int Doubled(Unit unit) { int x = 5; try { unit.Tick(); x = Unit.count; unit.Tick(); } finally { Unit.count = x; } return x; }</c>,
	/// where the handler for the first call knows that <c>x</c> is 5.
	/// </summary>
	public ProofSample Doubled()
	{
		ManagedMethod method = samples.AddMethod("Doubled", game.Int32, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term place = t.FieldAddress(null, Count);
				Term first = Catch(t, 3);
				Term second = Catch(t, 4);
				return ProofSamples.Method(method, t,
					Protect(FlowSamples.Block(t, 0, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(1, [r.Load(place, game.Int32)]));
					}), 3),
					Protect(FlowSamples.Block(t, 1, [Number(t, 1)], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(2, [Number(t, 1)]));
					}), 4, Number(t, 1)),
					FlowSamples.Block(t, 2, [Number(t, 2)], [unit], r =>
					{
						r.Store(0, place, game.Int32, Number(t, 2));
						return BlockExit.Jump(new BlockEdge(5, [Number(t, 2)]));
					}),
					Handler(FlowSamples.Block(t, 3, [], [first], r => SetCount(t, r, 5, BlockExit.Rethrow(first))), first),
					Handler(FlowSamples.Block(t, 4, [Number(t, 4)], [second], r =>
					{
						r.Store(0, place, game.Int32, Number(t, 4));
						return BlockExit.Rethrow(second);
					}), second),
					FlowSamples.Block(t, 5, [Number(t, 5)], [], r => BlockExit.Return(Number(t, 5))));
			},
			[], [], _ => [], []);
	}

	private Term Catch(TermFactory terms, int block)
	{
		return CaughtException.Create(terms, game.Model, block);
	}

	private Term Number(TermFactory terms, int block)
	{
		return terms.Symbol(block, 0, 32, game.Int32);
	}

	/// <summary>
	/// A block that calls <c>unit.Tick()</c> and goes on at block 1.
	/// </summary>
	private LiftedBlock Call(TermFactory terms, int index)
	{
		Term unit = terms.Argument(0, game.Unit);
		return FlowSamples.Block(terms, index, [], [], r =>
		{
			r.CheckNotNull(0, unit);
			r.VirtualCall(0, Tick, [unit]);
			return BlockExit.Jump(new BlockEdge(1, []));
		});
	}

	private BlockExit SetCount(TermFactory terms, EffectRecorder recorder, int value, BlockExit exit)
	{
		recorder.Store(0, terms.FieldAddress(null, Count), game.Int32, terms.Constant((UInt128)value, 32));
		return exit;
	}

	private static LiftedBlock Protect(LiftedBlock block, int handler, params ImmutableArray<Term> arguments)
	{
		return block.Change(new BlockEdge(handler, arguments));
	}

	/// <summary>
	/// The same block as the start of a handler.
	/// </summary>
	public static LiftedBlock Handler(LiftedBlock block, Term exception)
	{
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, block.Effects, block.Exit, block.KnownConditions)
		{
			Exception = exception,
			Handler = block.Handler,
		};
	}
}
