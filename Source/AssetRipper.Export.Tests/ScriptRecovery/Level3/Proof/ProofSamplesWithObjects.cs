using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Methods for the checker that work with arrays, casts, boxes and exceptions.
/// </summary>
internal sealed class ProofSamplesWithObjects
{
	private readonly SampleGame game;
	private readonly ProofSamples samples;
	private readonly ManagedType numbers;
	private readonly ManagedType units;

	public ProofSamplesWithObjects(SampleGame game)
	{
		this.game = game;
		samples = new ProofSamples(game);
		numbers = game.Model.GetArrayType(game.Int32);
		units = game.Model.GetArrayType(game.Unit);
	}

	/// <summary>
	/// All samples.
	/// </summary>
	public ImmutableArray<ProofSample> GetAll()
	{
		return [Pick(), Place(), Assign(), Count(), Create(), Convert(), Test(), Promote(), Wrap(), Unwrap(), Fail(), Inspect(), Look(), Reload(), Name()];
	}

	/// <summary><c>static int Pick(int[] numbers, int index) { return numbers[index]; }</c></summary>
	public ProofSample Pick()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Pick", game.Int32, numbers, game.Int32), (t, r) =>
			{
				Term array = t.Argument(0, numbers);
				r.CheckNotNull(0, array);
				r.CheckIndex(0, array, t.Argument(1, game.Int32));
				return r.Load(t.ElementAddress(array, t.Argument(1, game.Int32), game.Int32), game.Int32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldelem_I4), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Place(int[] numbers, int index) { numbers[index] = 5; numbers[0] = index; }</c></summary>
	public ProofSample Place()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Place", samples.VoidType, numbers, game.Int32), (t, r) =>
			{
				Term array = t.Argument(0, numbers);
				Term index = t.Argument(1, game.Int32);
				r.CheckNotNull(0, array);
				r.CheckIndex(0, array, index);
				r.Store(0, t.ElementAddress(array, index, game.Int32), game.Int32, t.Constant(5, 32));
				r.CheckIndex(0, array, t.Constant(0, 32));
				r.Store(0, t.ElementAddress(array, t.Constant(0, 32), game.Int32), game.Int32, index);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stelem_I4),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stelem_I4), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Assign(Unit[] units, Unit unit) { units[1] = unit; }</c></summary>
	public ProofSample Assign()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Assign", samples.VoidType, units, game.Unit), (t, r) =>
			{
				Term array = t.Argument(0, units);
				Term unit = t.Argument(1, game.Unit);
				r.CheckNotNull(0, array);
				r.CheckElement(0, array, game.Unit, unit);
				r.CheckIndex(0, array, t.Constant(1, 32));
				r.Store(0, t.ElementAddress(array, t.Constant(1, 32), game.Unit), game.Unit, unit);
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stelem_Ref), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Count(Unit[] units) { return units.Length; }</c></summary>
	public ProofSample Count()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Count", game.Int32, units), (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(0, units));
				return t.ArrayLength(t.Argument(0, units));
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldlen), new(CilOpCodes.Conv_I4), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int[] Create(int length) { return new int[length]; }</c></summary>
	public ProofSample Create()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Create", numbers, game.Int32), (t, r) => r.AllocateArray(0, numbers, t.Argument(0, game.Int32)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newarr, game.Int32.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static Unit Convert(object value) { return (Unit)value; }</c></summary>
	public ProofSample Convert()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Convert", game.Unit, game.Model.ObjectType), (t, r) =>
			{
				r.CheckCast(0, t.Argument(0, game.Model.ObjectType), game.Unit);
				return t.Argument(0, game.Model.ObjectType);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, game.Unit.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static bool Test(object value) { return value is Unit; }</c></summary>
	public ProofSample Test()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Test", game.Boolean, game.Model.ObjectType), (t, r) => t.ZeroExtend(t.IsInstance(t.Argument(0, game.Model.ObjectType), game.Unit), 8),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, game.Unit.Definition), new(CilOpCodes.Ldnull), new(CilOpCodes.Cgt_Un), new(CilOpCodes.Ret));
	}

	/// <summary><c>static Unit Promote(object value) { return value as Unit; }</c></summary>
	public ProofSample Promote()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Promote", game.Unit, game.Model.ObjectType), (t, r) =>
			{
				Term value = t.Argument(0, game.Model.ObjectType);
				return t.IfThenElse(t.IsInstance(value, game.Unit), value, t.Null());
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, game.Unit.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static object Wrap(int value) { return value; }</c></summary>
	public ProofSample Wrap()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Wrap", game.Model.ObjectType, game.Int32), (t, r) => r.Box(0, game.Int32, t.Argument(0, game.Int32), game.Model.ObjectType),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Box, game.Int32.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Unwrap(object value) { return (int)value; }</c></summary>
	public ProofSample Unwrap()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Unwrap", game.Int32, game.Model.ObjectType), (t, r) =>
			{
				Term value = t.Argument(0, game.Model.ObjectType);
				r.CheckNotNull(0, value);
				r.ThrowIf(0, t.Not(t.IsBoxed(value, game.Int32)), RuntimeException.InvalidCast);
				return r.Load(t.BoxedValueAddress(value, game.Int32), game.Int32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Unbox_Any, game.Int32.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Inspect(object value) { return (value as Unit).health; }</c></summary>
	public ProofSample Inspect()
	{
		return ProofSamples.OneBlock(samples.AddMethod("Inspect", game.Int32, game.Model.ObjectType), (t, r) =>
			{
				Term value = t.Argument(0, game.Model.ObjectType);
				r.CheckNotNull(0, t.IfThenElse(t.IsInstance(value, game.Unit), value, t.Null()));
				return r.Load(t.FieldAddress(value, game.FindField("Unit", "health")), game.Int32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, game.Unit.Definition), new(CilOpCodes.Ldfld, game.FindField("Unit", "health").Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static int Look(object value) { if (value is Unit) { return ((Unit)value).health; } return 7; }</c></summary>
	public ProofSample Look()
	{
		ManagedMethod method = samples.AddMethod("Look", game.Int32, game.Model.ObjectType);
		return new ProofSample(method,
			t =>
			{
				Term value = t.Argument(0, game.Model.ObjectType);
				Term isUnit = t.IsInstance(value, game.Unit);
				EffectRecorder recorder = new(t, 1, [value], [], [isUnit]);
				Term health = recorder.Load(t.FieldAddress(value, game.FindField("Unit", "health")), game.Int32);
				return new LiftedMethod(method, t, [],
				[
					new LiftedBlock(0, 0, [], [], [], [], BlockExit.Branch(isUnit, new BlockEdge(1, []), new BlockEdge(2, []))),
					new LiftedBlock(1, 0, [], [value], [], [], BlockExit.Return(health), [isUnit]),
					new LiftedBlock(2, 0, [], [], [], [], BlockExit.Return(t.Constant(7, 32))),
				]);
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, game.Unit.Definition), new(CilOpCodes.Brfalse_S, 7),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, game.Unit.Definition), new(CilOpCodes.Ldfld, game.FindField("Unit", "health").Definition), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Ret),
			],
			[],
			_ => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 7, [])],
			[]);
	}

	/// <summary><c>static int Reload(Unit unit) { if (unit.target != null) { return unit.target.health; } return 7; }</c>, which reads the field twice.</summary>
	public ProofSample Reload()
	{
		ManagedMethod method = samples.AddMethod("Reload", game.Int32, game.Unit);
		return new ProofSample(method,
			t =>
			{
				Term unit = t.Argument(0, game.Unit);
				Term address = t.FieldAddress(unit, game.FindField("Unit", "target"));
				EffectRecorder first = new(t, 0, [], []);
				first.CheckNotNull(0, unit);
				Term isNull = t.IsZero(first.Load(address, game.Unit));
				EffectRecorder second = new(t, 1, [unit], []);
				Term target = second.Load(address, game.Unit);
				Term health = second.Load(t.FieldAddress(target, game.FindField("Unit", "health")), game.Int32);
				return new LiftedMethod(method, t, [],
				[
					new LiftedBlock(0, 0, [], [], [], [.. first.Effects], BlockExit.Branch(isNull, new BlockEdge(2, []), new BlockEdge(1, []))),
					new LiftedBlock(1, 0, [], [unit, target], [], [], BlockExit.Return(health)),
					new LiftedBlock(2, 0, [], [unit], [], [], BlockExit.Return(t.Constant(7, 32))),
				]);
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, game.FindField("Unit", "target").Definition), new(CilOpCodes.Brfalse_S, 7),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, game.FindField("Unit", "target").Definition), new(CilOpCodes.Ldfld, game.FindField("Unit", "health").Definition), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Ret),
			],
			[],
			_ => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 7, [])],
			[]);
	}

	/// <summary><c>static string Name(Mode mode) { return mode.ToString(); }</c>, whose machine code calls the method of <see cref="Enum"/>.</summary>
	public ProofSample Name()
	{
		ManagedType mode = game.FindType("Mode");
		(ManagedMethod ofObject, ManagedMethod ofEnum) = game.AddTextMethods();
		return ProofSamples.OneBlock(samples.AddMethod("Name", game.Model.StringType, mode), (t, r) =>
			{
				Term box = r.Box(0, mode, t.Argument(0, mode), game.Model.ObjectType);
				return r.Call(0, ofEnum, [box]);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Box, mode.Definition), new(CilOpCodes.Callvirt, ofObject.Definition), new(CilOpCodes.Ret));
	}

	/// <summary><c>static void Fail(object value, object other) { throw value; }</c>, as if every object were an exception.</summary>
	public ProofSample Fail()
	{
		ManagedMethod method = samples.AddMethod("Fail", samples.VoidType, game.Model.ObjectType, game.Model.ObjectType);
		return new ProofSample(method,
			t =>
			{
				EffectRecorder recorder = new(t, 0, [], []);
				recorder.CheckNotNull(0, t.Argument(0, game.Model.ObjectType));
				return new LiftedMethod(method, t, [], [new LiftedBlock(0, 0, [], [], [], [.. recorder.Effects], BlockExit.Throw(t.Argument(0, game.Model.ObjectType)))]);
			},
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Throw)], [], _ => [new CutPoint(0, 0, [])], []);
	}
}
