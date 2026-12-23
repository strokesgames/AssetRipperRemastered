using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Methods for the checker that the common samples do not cover: two arguments of one type, comparisons, several statements, locals,
/// branches and loops.
/// </summary>
internal sealed class ProofSamples
{
	private readonly SampleGame game;
	private readonly TypeDefinition arena;

	/// <summary>
	/// The type <see cref="uint"/>.
	/// </summary>
	private ManagedType UInt32 => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.UInt32);

	/// <summary>
	/// The type <see cref="short"/>.
	/// </summary>
	private ManagedType Int16 => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Int16);

	/// <inheritdoc cref="Void"/>
	public ManagedType VoidType => Void;

	/// <summary>
	/// The type <see cref="void"/>.
	/// </summary>
	private ManagedType Void => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void);

	public ProofSamples(SampleGame game)
	{
		this.game = game;
		TypeReference systemObject = new(game.Scripts, game.Scripts.CorLibTypeFactory.CorLibScope, "System", "Object");
		arena = new TypeDefinition(null, "Arena", TypeAttributes.Public, systemObject);
		game.Scripts.TopLevelTypes.Add(arena);
	}

	/// <summary>
	/// The samples whose machine code has one block.
	/// </summary>
	public ImmutableArray<ProofSample> GetStraightLine()
	{
		return
		[
			.. SampleMethods.GetAll(game).Select(Convert),
			Subtract(), IsLess(), IsBelow(), IsSmaller(), Narrow(), Divide(), Scale(), Fight(), Heal(), Exchange(), Recruit(), Advance(), Total(), Shift(), Place(),
		];
	}

	/// <summary>
	/// The samples with branches.
	/// </summary>
	public ImmutableArray<ProofSample> GetBranching()
	{
		return [Greater(), GreaterWithoutBranch(), TickIfAny(), Sum(), Classify()];
	}

	/// <summary>
	/// A sample of all parts as a sample of the checker.
	/// </summary>
	public static ProofSample Convert(SampleMethod sample)
	{
		GeneratedBody body = sample.Generate();
		return new ProofSample(sample.Method, sample.Lift, [.. body.Body.Instructions], [], _ => body.Witness.CutPoints, body.Witness.EmptyCalls);
	}

	/// <summary><c>static int Subtract(int a, int b) { return a - b; }</c></summary>
	public ProofSample Subtract()
	{
		ManagedMethod method = AddMethod("Subtract", game.Int32, game.Int32, game.Int32);
		return OneBlock(method, (t, r) => t.Subtract(t.Argument(0, game.Int32), t.Argument(1, game.Int32)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Sub), new(CilOpCodes.Ret));
	}

	/// <summary><c>static bool IsLess(int a, int b) { return a &lt; b; }</c></summary>
	public ProofSample IsLess()
	{
		ManagedMethod method = AddMethod("IsLess", game.Boolean, game.Int32, game.Int32);
		return OneBlock(method, (t, r) => t.ZeroExtend(t.Less(true, t.Argument(0, game.Int32), t.Argument(1, game.Int32)), 8),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Clt), new(CilOpCodes.Ret));
	}

	/// <summary><c>static bool IsBelow(uint a, uint b) { return a &lt; b; }</c></summary>
	public ProofSample IsBelow()
	{
		ManagedMethod method = AddMethod("IsBelow", game.Boolean, UInt32, UInt32);
		return OneBlock(method, (t, r) => t.ZeroExtend(t.Less(false, t.Argument(0, UInt32), t.Argument(1, UInt32)), 8),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Clt_Un), new(CilOpCodes.Ret));
	}

	/// <summary><c>static bool IsSmaller(float a, float b) { return a &lt; b; }</c></summary>
	public ProofSample IsSmaller()
	{
		ManagedMethod method = AddMethod("IsSmaller", game.Boolean, game.Single, game.Single);
		return OneBlock(method, (t, r) => t.ZeroExtend(t.FloatCompare(TermKind.FloatGreater, t.Argument(1, game.Single), t.Argument(0, game.Single)), 8),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Clt), new(CilOpCodes.Ret));
	}

	/// <summary><c>static short Narrow(int a) { return (short)(a + 1); }</c></summary>
	public ProofSample Narrow()
	{
		ManagedMethod method = AddMethod("Narrow", Int16, game.Int32);
		return OneBlock(method, (t, r) => t.Truncate(t.Add(t.Argument(0, game.Int32), t.Constant(1, 32)), 16),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Conv_I2), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Divide(int a, int b) { return a / b; }</c></summary>
	public ProofSample Divide()
	{
		ManagedMethod method = AddMethod("Divide", game.Int32, game.Int32, game.Int32);
		return OneBlock(method, (t, r) =>
			{
				Term a = t.Argument(0, game.Int32);
				Term b = t.Argument(1, game.Int32);
				r.ThrowIf(0, t.IsZero(b), RuntimeException.DivideByZero);
				r.ThrowIf(0, t.And(t.Equal(a, t.SignedConstant(int.MinValue, 32)), t.Equal(b, t.SignedConstant(-1, 32))), RuntimeException.Overflow);
				return t.Divide(true, a, b);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Div), new(CilOpCodes.Ret));
	}

	/// <summary><c>static float Scale(float x) { return x * 2f - 1f; }</c></summary>
	public ProofSample Scale()
	{
		ManagedMethod method = AddMethod("Scale", game.Single, game.Single);
		return OneBlock(method, (t, r) => t.FloatOperation(TermKind.FloatSubtract,
				t.FloatOperation(TermKind.FloatMultiply, t.Argument(0, game.Single), t.Constant(0x40000000, 32)), t.Constant(0x3F800000, 32)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_R4, 2f), new(CilOpCodes.Mul), new(CilOpCodes.Ldc_R4, 1f), new(CilOpCodes.Sub), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Fight(Unit a, Unit b) { a.Attack(b); b.Attack(a); }</c></summary>
	public ProofSample Fight()
	{
		ManagedMethod method = AddMethod("Fight", Void, game.Unit, game.Unit);
		ManagedMethod attack = game.FindMethod("Unit", "Attack");
		return OneBlock(method, (t, r) =>
			{
				Term a = t.Argument(0, game.Unit);
				Term b = t.Argument(1, game.Unit);
				r.CheckNotNull(0, a);
				r.Call(0, attack, [a, b]);
				r.CheckNotNull(0, b);
				r.Call(0, attack, [b, a]);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, attack.Definition),
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, attack.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Heal(Unit unit, int amount) { unit.health = amount; unit.alive = true; unit.SetHealth(amount); }</c></summary>
	public ProofSample Heal()
	{
		ManagedMethod method = AddMethod("Heal", Void, game.Unit, game.Int32);
		ManagedField health = game.FindField("Unit", "health");
		ManagedField alive = game.FindField("Unit", "alive");
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		return OneBlock(method, (t, r) =>
			{
				Term unit = t.Argument(0, game.Unit);
				r.CheckNotNull(0, unit);
				r.Store(0, t.FieldAddress(unit, health), game.Int32, t.Argument(1, game.Int32));
				r.Store(0, t.FieldAddress(unit, alive), game.Boolean, t.Constant(1, 8));
				r.Call(0, setHealth, [unit, t.Argument(1, game.Int32)]);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, health.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, alive.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, setHealth.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Exchange(Unit a, Unit b) { int h = a.health; a.health = b.health; b.health = h; }</c></summary>
	public ProofSample Exchange()
	{
		ManagedMethod method = AddMethod("Exchange", Void, game.Unit, game.Unit);
		ManagedField health = game.FindField("Unit", "health");
		return OneBlock(method, (t, r) =>
			{
				Term a = t.Argument(0, game.Unit);
				Term b = t.Argument(1, game.Unit);
				r.CheckNotNull(0, a);
				Term old = r.Load(t.FieldAddress(a, health), game.Int32);
				r.CheckNotNull(0, b);
				r.Store(0, t.FieldAddress(a, health), game.Int32, r.Load(t.FieldAddress(b, health), game.Int32));
				r.Store(0, t.FieldAddress(b, health), game.Int32, old);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Stloc_0),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Stfld, health.Definition),
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Stfld, health.Definition), new(CilOpCodes.Ret)) with { Locals = [game.Int32] };
	}

	/// <summary><c>static Unit Recruit(int health) { Unit unit = new Unit(); unit.SetHealth(health); return unit; }</c></summary>
	public ProofSample Recruit()
	{
		ManagedMethod method = AddMethod("Recruit", game.Unit, game.Int32);
		ManagedMethod constructor = game.FindMethod("Unit", ".ctor");
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		return OneBlock(method, (t, r) =>
			{
				Term unit = r.Allocate(0, game.Unit);
				r.Call(0, constructor, [unit]);
				r.Call(0, setHealth, [unit, t.Argument(0, game.Int32)]);
				return unit;
			},
			new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Dup), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, setHealth.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Advance(Unit unit) { unit.Tick(); }</c>, a virtual call.</summary>
	public ProofSample Advance()
	{
		ManagedMethod method = AddMethod("Advance", Void, game.Unit);
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		return OneBlock(method, (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(0, game.Unit));
				r.VirtualCall(0, tick, [t.Argument(0, game.Unit)]);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, tick.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Total(Unit unit) { return Unit.GetCount() + unit.GetHealth(); }</c></summary>
	public ProofSample Total()
	{
		ManagedMethod method = AddMethod("Total", game.Int32, game.Unit);
		ManagedMethod getCount = game.FindMethod("Unit", "GetCount");
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		return OneBlock(method, (t, r) =>
			{
				Term count = r.Call(0, getCount, [])!;
				r.CheckNotNull(0, t.Argument(0, game.Unit));
				return t.Add(count, r.Call(0, getHealth, [t.Argument(0, game.Unit)])!);
			},
			new(CilOpCodes.Call, getCount.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getHealth.Definition), new(CilOpCodes.Add), new(CilOpCodes.Ret));
	}

	/// <summary><c>static Point Shift(Unit unit, Point by) { return new Point { X = unit.position.X + by.X, Y = by.Y }; }</c></summary>
	public ProofSample Shift()
	{
		ManagedMethod method = AddMethod("Shift", game.Point, game.Unit, game.Point);
		ManagedField position = game.FindField("Unit", "position");
		ManagedField x = game.FindField("Point", "X");
		ManagedField y = game.FindField("Point", "Y");
		return OneBlock(method, (t, r) =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term by = t.Argument(1, game.Point);
				r.CheckNotNull(0, unit);
				Term sum = t.Add(r.Load(t.FieldAddress(t.FieldAddress(unit, position), x), game.Int32), t.Member(by, 0, game.Int32));
				return t.Aggregate(game.Point, [sum, t.Member(by, 1, game.Int32)]);
			},
			new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Initobj, game.Point.Definition),
			new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, position.Definition), new(CilOpCodes.Ldfld, x.Definition),
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, x.Definition), new(CilOpCodes.Add), new(CilOpCodes.Stfld, x.Definition),
			new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, y.Definition), new(CilOpCodes.Stfld, y.Definition),
			new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret)) with { Locals = [game.Point] };
	}

	/// <summary><c>static void Place(Unit unit, Spot spot) { unit.position = spot.place; unit.speed = spot.angle; unit.MoveTo(unit.position); }</c></summary>
	public ProofSample Place()
	{
		ManagedType spot = game.FindType("Spot");
		ManagedMethod method = AddMethod("Place", Void, game.Unit, spot);
		ManagedField position = game.FindField("Unit", "position");
		ManagedField speed = game.FindField("Unit", "speed");
		ManagedMethod moveTo = game.FindMethod("Unit", "MoveTo");
		return OneBlock(method, (t, r) =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term value = t.Argument(1, spot);
				Term address = t.FieldAddress(unit, position);
				r.CheckNotNull(0, unit);
				// The machine code stores the fields in another order.
				r.Store(0, t.FieldAddress(address, game.FindField("Point", "Y")), game.Int32, t.Member(value, 1, game.Int32));
				r.Store(0, t.FieldAddress(unit, speed), game.Single, t.Member(value, 2, game.Single));
				r.Store(0, t.FieldAddress(address, game.FindField("Point", "X")), game.Int32, t.Member(value, 0, game.Int32));
				r.Call(0, moveTo, [unit, t.Aggregate(game.Point, [t.Member(value, 0, game.Int32), t.Member(value, 1, game.Int32)])]);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, game.FindField("Spot", "place").Definition), new(CilOpCodes.Stfld, position.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, game.FindField("Spot", "angle").Definition), new(CilOpCodes.Stfld, speed.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, position.Definition), new(CilOpCodes.Callvirt, moveTo.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Greater(int a, int b) { if (a &lt; b) { return b; } return a; }</c></summary>
	public ProofSample Greater()
	{
		ManagedMethod method = AddMethod("Greater", game.Int32, game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term a = t.Argument(0, game.Int32);
				Term b = t.Argument(1, game.Int32);
				return Method(method, t,
					Block(0, [], BlockExit.Branch(t.Less(true, a, b), new BlockEdge(1, []), new BlockEdge(2, []))),
					Block(1, [], BlockExit.Return(b)),
					Block(2, [], BlockExit.Return(a)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Bge_S, 5),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret),
			],
			[],
			_ => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 5, [])],
			[]);
	}

	/// <summary><c>static int GreaterWithoutBranch(int a, int b) { return a &lt; b ? b : a; }</c>, whose machine code has a conditional move.</summary>
	public ProofSample GreaterWithoutBranch()
	{
		ManagedMethod method = AddMethod("GreaterWithoutBranch", game.Int32, game.Int32, game.Int32);
		return OneBlock(method, (t, r) =>
			{
				Term a = t.Argument(0, game.Int32);
				Term b = t.Argument(1, game.Int32);
				return t.IfThenElse(t.Less(true, a, b), b, a);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Blt_S, 5),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Br_S, 6),
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void TickIfAny(Unit unit) { if (unit != null) { unit.Tick(); } }</c></summary>
	public ProofSample TickIfAny()
	{
		ManagedMethod method = AddMethod("TickIfAny", Void, game.Unit);
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				EffectRecorder recorder = new(t, 1, [unit], []);
				recorder.VirtualCall(0, tick, [unit]);
				LiftedBlock call = new(1, 0, [], [unit], [], [.. recorder.Effects], BlockExit.Return(null));
				return Method(method, t,
					Block(0, [], BlockExit.Branch(t.IsZero(unit), new BlockEdge(2, []), new BlockEdge(1, []))),
					call,
					Block(2, [], BlockExit.Return(null)));
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 5),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, tick.Definition), new(CilOpCodes.Ret),
				new(CilOpCodes.Ret),
			],
			[],
			_ => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 5, [])],
			[]);
	}

	/// <summary><c>static int Sum(int n) { int s = 0; for (int i = 0; i &lt; n; i++) { s += i; } return s; }</c></summary>
	public ProofSample Sum()
	{
		ManagedMethod method = AddMethod("Sum", game.Int32, game.Int32);
		return new ProofSample(method,
			t =>
			{
				Term n = t.Argument(0, game.Int32);
				Term s = t.Symbol(1, 0, 32, game.Int32);
				Term i = t.Symbol(1, 1, 32, game.Int32);
				Term result = t.Symbol(2, 0, 32, game.Int32);
				return Method(method, t,
					Block(0, [], BlockExit.Jump(new BlockEdge(1, [t.Constant(0, 32), t.Constant(0, 32)]))),
					Block(1, [s, i], BlockExit.Branch(t.Less(true, i, n), new BlockEdge(1, [t.Add(s, i), t.Add(i, t.Constant(1, 32))]), new BlockEdge(2, [s]))),
					Block(2, [result], BlockExit.Return(result)));
			},
			[
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Bge_S, 16),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldloc_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_1), new(CilOpCodes.Br_S, 4),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Int32],
			t =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 4, [new LocalBinding(0, t.Symbol(1, 0, 32, game.Int32)), new LocalBinding(1, t.Symbol(1, 1, 32, game.Int32))]),
				new CutPoint(2, 16, [new LocalBinding(0, t.Symbol(2, 0, 32, game.Int32))]),
			],
			[]);
	}

	/// <summary><c>static int Classify(int x) { switch (x) { case 1: return 10; case 2: return 20; default: return 30; } }</c></summary>
	public ProofSample Classify()
	{
		ManagedMethod method = AddMethod("Classify", game.Int32, game.Int32);
		return new ProofSample(method,
			t => Method(method, t,
				Block(0, [], BlockExit.Switch(t.Subtract(t.Argument(0, game.Int32), t.Constant(1, 32)), [new BlockEdge(1, []), new BlockEdge(2, [])], new BlockEdge(3, []))),
				Block(1, [], BlockExit.Return(t.Constant(10, 32))),
				Block(2, [], BlockExit.Return(t.Constant(20, 32))),
				Block(3, [], BlockExit.Return(t.Constant(30, 32)))),
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Sub), new(CilOpCodes.Switch, new int[] { 6, 8 }),
				new(CilOpCodes.Ldc_I4_S, (sbyte)30), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_S, (sbyte)10), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_S, (sbyte)20), new(CilOpCodes.Ret),
			],
			[],
			_ => [new CutPoint(0, 0, []), new CutPoint(1, 6, []), new CutPoint(2, 8, []), new CutPoint(3, 4, [])],
			[]);
	}

	/// <summary>
	/// Adds a static method to the class that holds the samples.
	/// </summary>
	public ManagedMethod AddMethod(string name, ManagedType returnType, params ManagedType[] parameters)
	{
		MethodSignature signature = MethodSignature.CreateStatic(returnType.Signature, parameters.Select(p => p.Signature));
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature);
		arena.Methods.Add(method);
		return game.Model.GetManagedMethod(method);
	}

	/// <summary>
	/// A method whose machine code has one block and whose IL has no locals.
	/// </summary>
	public static ProofSample OneBlock(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift, params ImmutableArray<CilInstruction> code)
	{
		return new ProofSample(method,
			t =>
			{
				ImmutableArray<Term> nonNull = EntryFacts.GetNonNull(method, t);
				ImmutableArray<ManagedType> initialized = EntryFacts.GetInitializedClasses(method);
				EffectRecorder recorder = new(t, 0, nonNull, initialized);
				Term? result = lift(t, recorder);
				return Method(method, t, new LiftedBlock(0, 0, [], nonNull, initialized, [.. recorder.Effects], BlockExit.Return(result)));
			},
			code, [], _ => [new CutPoint(0, 0, [])], []);
	}

	/// <summary>
	/// A method without variables whose blocks are well formed.
	/// </summary>
	public static LiftedMethod Method(ManagedMethod method, TermFactory terms, params ImmutableArray<LiftedBlock> blocks)
	{
		LiftedMethod result = new(method, terms, [], blocks);
		return LiftedMethodValidator.FindProblem(result) is { } problem ? throw new InvalidOperationException($"{method}: {problem}") : result;
	}

	private static LiftedBlock Block(int index, ImmutableArray<Term> parameters, BlockExit exit)
	{
		return new LiftedBlock(index, 0, parameters, [], [], [], exit);
	}
}
