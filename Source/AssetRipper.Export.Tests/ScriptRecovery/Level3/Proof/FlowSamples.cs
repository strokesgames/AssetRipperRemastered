using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Methods for the checker whose blocks and IL do not simply match one by one: loops with several variables, checks that moved out of a
/// loop, code that one side has twice, and blocks without a place in the IL.
/// </summary>
internal sealed class FlowSamples
{
	private readonly SampleGame game;
	private readonly ProofSamples samples;

	private ManagedType UInt32 => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.UInt32);

	private ManagedType Void => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void);

	private ManagedMethod Tick => game.FindMethod("Unit", "Tick");

	private ManagedMethod GetHealth => game.FindMethod("Unit", "GetHealth");

	private ManagedMethod SetHealth => game.FindMethod("Unit", "SetHealth");

	private ManagedMethod Attack => game.FindMethod("Unit", "Attack");

	public FlowSamples(SampleGame game, ProofSamples samples)
	{
		this.game = game;
		this.samples = samples;
	}

	/// <summary>
	/// All samples.
	/// </summary>
	public ImmutableArray<ProofSample> GetAll()
	{
		return [Fibonacci(), Digits(), Drain(), Serve(), Pairs(), AreBothPositive(), IsNegative(), Finish(), Restore(), Clamp(), Park(), Follow(false)];
	}

	/// <summary><c>static int Fibonacci(int n) { int a = 0, b = 1; for (int i = 0; i &lt; n; i++) { int c = a + b; a = b; b = c; } return a; }</c></summary>
	public ProofSample Fibonacci()
	{
		ManagedMethod method = samples.AddMethod("Fibonacci", game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term a = t.Symbol(1, 0, 32, game.Int32);
				Term b = t.Symbol(1, 1, 32, game.Int32);
				Term i = t.Symbol(1, 2, 32, game.Int32);
				Term result = t.Symbol(2, 0, 32, game.Int32);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, [t.Constant(0, 32), t.Constant(1, 32), t.Constant(0, 32)]))),
					Block(t, 1, [a, b, i], [], r => BlockExit.Branch(t.Less(true, i, t.Argument(0, game.Int32)),
						new BlockEdge(1, [b, t.Add(a, b), t.Add(i, t.Constant(1, 32))]), new BlockEdge(2, [a]))),
					Block(t, 2, [result], [], r => BlockExit.Return(result)));
			},
			[
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stloc_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_2),
				new(CilOpCodes.Ldloc_2), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Bge_S, 20),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldloc_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_1), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_2), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_2), new(CilOpCodes.Br_S, 6),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Int32, game.Int32],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 6, [.. Enumerable.Range(0, 3).Select(i => new LocalBinding(i, t.Symbol(1, i, 32, game.Int32)))])],
			[]);
	}

	/// <summary><c>static void Park(Unit unit, Spot spot, int count) { Point place = count != 0 ? spot.place : default; unit.position = place; }</c></summary>
	/// <remarks>
	/// The machine code has a register for each field of the structure where the ways meet, the IL has one local.
	/// </remarks>
	public ProofSample Park()
	{
		ManagedType spot = game.FindType("Spot");
		ManagedMethod method = samples.AddMethod("Park", Void, game.Unit, spot, game.Int32);
		ManagedField position = game.FindField("Unit", "position");
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term x = t.Symbol(3, 0, 32, game.Int32);
				Term y = t.Symbol(3, 1, 32, game.Int32);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Branch(t.IsZero(t.Argument(2, game.Int32)), new BlockEdge(2, []), new BlockEdge(1, []))),
					Block(t, 1, [], [], r => BlockExit.Jump(new BlockEdge(3, [t.Member(t.Argument(1, spot), 0, game.Int32), t.Member(t.Argument(1, spot), 1, game.Int32)]))),
					Block(t, 2, [], [], r => BlockExit.Jump(new BlockEdge(3, [t.Constant(0, 32), t.Constant(0, 32)]))),
					Block(t, 3, [x, y], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.Store(0, t.FieldAddress(t.FieldAddress(unit, position), game.FindField("Point", "Y")), game.Int32, y);
						r.Store(0, t.FieldAddress(t.FieldAddress(unit, position), game.FindField("Point", "X")), game.Int32, x);
						return BlockExit.Return(null);
					}));
			},
			[
				new(CilOpCodes.Ldarg_2), new(CilOpCodes.Brfalse_S, 6),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, game.FindField("Spot", "place").Definition), new(CilOpCodes.Stloc_0), new(CilOpCodes.Br_S, 8),
				new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Initobj, game.Point.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Stfld, position.Definition), new(CilOpCodes.Ret),
			],
			[game.Point],
			t => [new CutPoint(0, 0, []), new CutPoint(3, 8, [new LocalBinding(0, t.Aggregate(game.Point, [t.Symbol(3, 0, 32, game.Int32), t.Symbol(3, 1, 32, game.Int32)]))])],
			[]);
	}

	/// <summary><c>static int Digits(uint x) { uint rest = x; int n = 0; do { n++; rest /= 10; } while (rest > 0); return n; }</c></summary>
	public ProofSample Digits()
	{
		ManagedMethod method = samples.AddMethod("Digits", game.Int32, UInt32);
		return new ProofSample(method,
			t =>
			{
				Term n = t.Symbol(1, 0, 32, game.Int32);
				Term rest = t.Symbol(1, 1, 32, UInt32);
				Term result = t.Symbol(2, 0, 32, game.Int32);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, [t.Constant(0, 32), t.Argument(0, UInt32)]))),
					Block(t, 1, [n, rest], [], r =>
					{
						Term next = t.Divide(false, rest, t.Constant(10, 32));
						Term count = t.Add(n, t.Constant(1, 32));
						return BlockExit.Branch(t.IsZero(next), new BlockEdge(2, [count]), new BlockEdge(1, [count, next]));
					}),
					Block(t, 2, [result], [], r => BlockExit.Return(result)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Stloc_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldc_I4_S, (sbyte)10), new(CilOpCodes.Div_Un), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Bgt_Un_S, 4),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, UInt32],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 4, [new LocalBinding(0, t.Symbol(1, 0, 32, game.Int32)), new LocalBinding(1, t.Symbol(1, 1, 32, UInt32))])],
			[]);
	}

	/// <summary>
	/// <c>static void Drain(Unit unit) { while (unit.GetHealth() > 0) { unit.Tick(); } }</c>, whose loop checks the object only once per
	/// round.
	/// </summary>
	public ProofSample Drain()
	{
		ManagedMethod method = samples.AddMethod("Drain", Void, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, []))),
					Block(t, 1, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						return BlockExit.Branch(t.Less(true, t.Constant(0, 32), r.Call(0, GetHealth, [unit])!), new BlockEdge(2, []), new BlockEdge(3, []));
					}),
					Block(t, 2, [], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(1, []));
					}),
					Block(t, 3, [], [unit], r => BlockExit.Return(null)));
			},
			[
				new(CilOpCodes.Nop),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth.Definition), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ble_S, 8),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Br_S, 1),
				new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 1, []), new CutPoint(2, 5, []), new CutPoint(3, 8, [])],
			[]);
	}

	/// <summary>
	/// <c>static void Follow(Unit unit, bool more) { Unit target = unit.target; do { target.Tick(); } while (more); }</c>. The compiler
	/// checks the target before the loop, where the IL has already read it. So the local holds what is in memory there.
	/// </summary>
	/// <param name="isCleared">Whether the machine code sets the field to null before it reads it, but the IL behind that.</param>
	public ProofSample Follow(bool isCleared)
	{
		ManagedMethod method = samples.AddMethod("Follow", Void, game.Unit, game.Boolean);
		ManagedField target = game.FindField("Unit", "target");
		int start = isCleared ? 6 : 3;
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term address = t.FieldAddress(unit, target);
				Term followed = t.Symbol(2, 0, 64, game.Unit);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						if (isCleared)
						{
							r.Store(0, address, game.Unit, t.Constant(0, 64));
						}
						return BlockExit.Jump(new BlockEdge(1, []));
					}),
					Block(t, 1, [], [unit], r =>
					{
						Term found = r.Load(address, game.Unit);
						r.CheckNotNull(0, found);
						return BlockExit.Jump(new BlockEdge(2, [found]));
					}),
					Block(t, 2, [followed], [unit, followed], r =>
					{
						r.VirtualCall(0, Tick, [followed]);
						return BlockExit.Branch(t.IsZero(t.Argument(1, game.Boolean)), new BlockEdge(3, []), new BlockEdge(2, [followed]));
					}),
					Block(t, 3, [], [unit], r => BlockExit.Return(null)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, target.Definition), new(CilOpCodes.Stloc_0),
				.. isCleared ? [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Stfld, target.Definition)] : Array.Empty<CilInstruction>(),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Brtrue_S, start),
				new(CilOpCodes.Ret),
			],
			[game.Unit],
			t =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, start, [new LocalBinding(0, t.Load(t.Memory(1, 0), t.FieldAddress(t.Argument(0, game.Unit), target), game.Unit))]),
				new CutPoint(2, start, [new LocalBinding(0, t.Symbol(2, 0, 64, game.Unit))]),
				new CutPoint(3, start + 4, []),
			],
			[]);
	}

	/// <summary>
	/// <c>static void Serve(Unit unit) { while (true) { unit.Tick(); } }</c>. The compiler has moved the null check out of the loop, so the
	/// IL does the work of two blocks before it comes to a cut point.
	/// </summary>
	public ProofSample Serve()
	{
		ManagedMethod method = samples.AddMethod("Serve", Void, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						return BlockExit.Jump(new BlockEdge(1, []));
					}),
					Block(t, 1, [], [unit], r =>
					{
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(1, []));
					}));
			},
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition), new(CilOpCodes.Br_S, 0)],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 0, [])],
			[]);
	}

	/// <summary><c>static int Pairs(int n) { int s = 0; for (int i = 0; i &lt; n; i++) { for (int j = 0; j &lt; i; j++) { s += j; } } return s; }</c></summary>
	public ProofSample Pairs()
	{
		ManagedMethod method = samples.AddMethod("Pairs", game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term zero = t.Constant(0, 32);
				Term one = t.Constant(1, 32);
				Term outerSum = t.Symbol(1, 0, 32, game.Int32);
				Term outer = t.Symbol(1, 1, 32, game.Int32);
				Term sum = t.Symbol(2, 0, 32, game.Int32);
				Term i = t.Symbol(2, 1, 32, game.Int32);
				Term j = t.Symbol(2, 2, 32, game.Int32);
				Term result = t.Symbol(3, 0, 32, game.Int32);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, [zero, zero]))),
					Block(t, 1, [outerSum, outer], [], r => BlockExit.Branch(t.Less(true, outer, t.Argument(0, game.Int32)), new BlockEdge(2, [outerSum, outer, zero]), new BlockEdge(3, [outerSum]))),
					Block(t, 2, [sum, i, j], [], r => BlockExit.Branch(t.Less(true, j, i), new BlockEdge(2, [t.Add(sum, j), i, t.Add(j, one)]), new BlockEdge(1, [sum, t.Add(i, one)]))),
					Block(t, 3, [result], [], r => BlockExit.Return(result)));
			},
			[
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Bge_S, 26),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_2),
				new(CilOpCodes.Ldloc_2), new(CilOpCodes.Ldloc_1), new(CilOpCodes.Bge_S, 21),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldloc_2), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_2), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_2), new(CilOpCodes.Br_S, 9),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_1), new(CilOpCodes.Br_S, 4),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Int32, game.Int32],
			t =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 4, [new LocalBinding(0, t.Symbol(1, 0, 32, game.Int32)), new LocalBinding(1, t.Symbol(1, 1, 32, game.Int32))]),
				new CutPoint(2, 9, [.. Enumerable.Range(0, 3).Select(i => new LocalBinding(i, t.Symbol(2, i, 32, game.Int32)))]),
				new CutPoint(3, 26, [new LocalBinding(0, t.Symbol(3, 0, 32, game.Int32))]),
			],
			[]);
	}

	/// <summary>
	/// <c>static bool AreBothPositive(int a, int b) { return a > 0 &amp;&amp; b > 0; }</c>. The IL returns in two places, the machine code in one.
	/// </summary>
	public ProofSample AreBothPositive()
	{
		ManagedMethod method = samples.AddMethod("AreBothPositive", game.Boolean, game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term zero = t.Constant(0, 32);
				Term result = t.Symbol(2, 0, 1, null);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Branch(t.Less(true, zero, t.Argument(0, game.Int32)), new BlockEdge(1, []), new BlockEdge(2, [t.False]))),
					Block(t, 1, [], [], r => BlockExit.Branch(t.Less(true, zero, t.Argument(1, game.Int32)), new BlockEdge(2, [t.True]), new BlockEdge(2, [t.False]))),
					Block(t, 2, [result], [], r => BlockExit.Return(t.ZeroExtend(result, 8))));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ble_S, 7),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Cgt), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 3, [])],
			[]);
	}

	/// <summary>
	/// <c>static bool IsNegative(int a) { return a &lt; 0; }</c>, whose machine code branches and whose IL does not.
	/// </summary>
	public ProofSample IsNegative()
	{
		ManagedMethod method = samples.AddMethod("IsNegative", game.Boolean, game.Int32);
		return new ProofSample(method,
			t => ProofSamples.Method(method, t,
				Block(t, 0, [], [], r => BlockExit.Branch(t.Less(true, t.Argument(0, game.Int32), t.Constant(0, 32)), new BlockEdge(1, []), new BlockEdge(2, []))),
				Block(t, 1, [], [], r => BlockExit.Return(t.Constant(1, 8))),
				Block(t, 2, [], [], r => BlockExit.Return(t.Constant(0, 8)))),
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Clt), new(CilOpCodes.Ret)],
			[],
			t => [new CutPoint(0, 0, [])],
			[]);
	}

	/// <summary>
	/// <c>static void Finish(Unit unit, int health) { if (health > 5) { unit.Tick(); unit.SetHealth(1); return; } unit.Attack(unit); unit.SetHealth(1); }</c>,
	/// whose last call the machine code has only once.
	/// </summary>
	public ProofSample Finish()
	{
		ManagedMethod method = samples.AddMethod("Finish", Void, game.Unit, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Branch(t.Less(true, t.Constant(5, 32), t.Argument(1, game.Int32)), new BlockEdge(1, []), new BlockEdge(2, []))),
					Block(t, 1, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.VirtualCall(0, Tick, [unit]);
						return BlockExit.Jump(new BlockEdge(3, []));
					}),
					Block(t, 2, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.Call(0, Attack, [unit, unit]);
						return BlockExit.Jump(new BlockEdge(3, []));
					}),
					Block(t, 3, [], [unit], r =>
					{
						r.Call(0, SetHealth, [unit, t.Constant(1, 32)]);
						return BlockExit.Return(null);
					}));
			},
			[
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Ble_S, 9),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Callvirt, SetHealth.Definition), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Attack.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Callvirt, SetHealth.Definition), new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 9, []), new CutPoint(3, 5, []), new CutPoint(3, 12, [])],
			[]);
	}

	/// <summary>
	/// <c>static void Restore(Unit unit, int health) { if (health &lt; 0) { unit.health = 0; } unit.alive = true; }</c>, in which only one way
	/// checks the object before the last store.
	/// </summary>
	public ProofSample Restore()
	{
		ManagedMethod method = samples.AddMethod("Restore", Void, game.Unit, game.Int32);
		ManagedField health = game.FindField("Unit", "health");
		ManagedField alive = game.FindField("Unit", "alive");
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Branch(t.Less(true, t.Argument(1, game.Int32), t.Constant(0, 32)), new BlockEdge(1, []), new BlockEdge(2, []))),
					Block(t, 1, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.Store(0, t.FieldAddress(unit, health), game.Int32, t.Constant(0, 32));
						return BlockExit.Jump(new BlockEdge(2, []));
					}),
					Block(t, 2, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						r.Store(0, t.FieldAddress(unit, alive), game.Boolean, t.Constant(1, 8));
						return BlockExit.Return(null);
					}));
			},
			[
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Bge_S, 6),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stfld, health.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, alive.Definition), new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 6, [])],
			[]);
	}

	/// <summary>
	/// <c>static int Clamp(int a, int limit) { return a &lt; 0 ? 0 : a > limit ? limit : a; }</c>, whose IL keeps values on the stack across
	/// the borders of blocks.
	/// </summary>
	public ProofSample Clamp()
	{
		ManagedMethod method = samples.AddMethod("Clamp", game.Int32, game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term a = t.Argument(0, game.Int32);
				Term limit = t.Argument(1, game.Int32);
				Term result = t.Symbol(2, 0, 32, game.Int32);
				return ProofSamples.Method(method, t,
					Block(t, 0, [], [], r => BlockExit.Branch(t.Less(true, a, t.Constant(0, 32)), new BlockEdge(2, [t.Constant(0, 32)]), new BlockEdge(1, []))),
					Block(t, 1, [], [], r => BlockExit.Branch(t.Less(true, limit, a), new BlockEdge(2, [limit]), new BlockEdge(2, [a]))),
					Block(t, 2, [result], [], r => BlockExit.Return(result)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Blt_S, 9),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Bgt_S, 11),
				new(CilOpCodes.Nop), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Br_S, 12),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Br_S, 12),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret),
			],
			[],
			t => [new CutPoint(0, 0, [])],
			[]);
	}

	/// <summary>
	/// A block whose effects come from a recorder.
	/// </summary>
	public static LiftedBlock Block(TermFactory terms, int index, ImmutableArray<Term> parameters, ImmutableArray<Term> knownNonNull, Func<EffectRecorder, BlockExit> lift)
	{
		EffectRecorder recorder = new(terms, index, knownNonNull, []);
		BlockExit exit = lift(recorder);
		return new LiftedBlock(index, 0, parameters, knownNonNull, [], [.. recorder.Effects], exit);
	}
}
