using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// C# uses an <c>out</c> parameter only after all of its fields have a value.
/// </summary>
internal class OutParameterTests
{
	private const MethodAttributes Public = MethodAttributes.Public;

	private readonly EmissionFixture fixture = new();
	private readonly ManagedType info;
	private readonly ManagedField name;
	private readonly ManagedField first;
	private readonly ManagedField second;
	private readonly SampleTypeLayout layout;
	private int count;

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>public struct Info { public Unit Name { get; set; } }</c> and <c>public struct Pair { public int first; public int second; }</c>
	/// </summary>
	public OutParameterTests()
	{
		info = AddStructure("Info");
		name = fixture.AddProperty(info.Definition!, "Name", Game.Unit);
		TypeDefinition pair = AddStructure("Pair").Definition!;
		first = fixture.AddField(pair, "first", Game.Int32);
		second = fixture.AddField(pair, "second", Game.Int32);
		layout = new SampleTypeLayout(Game.Model);
		ManagedMethod setter = Game.Model.GetManagedMethod(info.Definition!.Methods.Single(m => m.Name == "set_Name"));
		fixture.Meanings[setter] = new CalleeMeaning(EmissionFixture.Lift(setter, (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, setter.ArgumentTypes[0]), name), Game.Unit, t.Argument(1, Game.Unit));
			return null;
		}, null, layout));
	}

	/// <summary>
	/// <c>output = default; output.Update();</c>. The setter of the only property would do the same, but it is a method.
	/// </summary>
	[Test]
	public async Task AStructureWithOnePropertyIsClearedAsAWhole()
	{
		ManagedMethod update = fixture.AddMethod(info.Definition!, "Update", Public, null);
		string source = fixture.Print(Lift(info, (t, r, output) =>
		{
			r.Store(0, t.FieldAddress(output, name), Game.Unit, t.Null());
			r.Call(0, update, [output]);
		}));

		await Assert.That(source).IsEqualTo("output = default;\noutput.Update();");
	}

	/// <summary>
	/// <c>output = default; output.Name = this;</c>, where the compiler has left out the first store.
	/// </summary>
	[Test]
	public async Task AnotherValueComesInsideOfANewStructure()
	{
		string source = fixture.Print(Lift(info, (t, r, output) => r.Store(0, t.FieldAddress(output, name), Game.Unit, t.Argument(0, Game.Unit))));

		await Assert.That(source).IsEqualTo("output = new Info\n{\nName = this\n};");
	}

	/// <summary>
	/// A parameter that has a value uses its property again.
	/// </summary>
	[Test]
	public async Task TheSecondValueGoesThroughTheProperty()
	{
		ManagedMethod update = fixture.AddMethod(info.Definition!, "Update", Public, null);
		string source = fixture.Print(Lift(info, (t, r, output) =>
		{
			r.Store(0, t.FieldAddress(output, name), Game.Unit, t.Null());
			r.Call(0, update, [output]);
			r.Store(0, t.FieldAddress(output, name), Game.Unit, t.Argument(0, Game.Unit));
		}));

		await Assert.That(source).IsEqualTo("output = default;\noutput.Update();\noutput.Name = this;");
	}

	/// <summary>
	/// <c>output = Pair.Create();</c> and <c>output.Reset();</c> do the same, but nothing can be reset that has no value.
	/// </summary>
	[Test]
	public async Task AMethodOfTheParameterDoesNotGiveItItsFirstValue()
	{
		ManagedType pair = first.Owner;
		ManagedField total = fixture.AddField(pair.Definition!, "total", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedField limit = fixture.AddField(pair.Definition!, "limit", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		SampleTypeLayout types = new(Game.Model);
		ManagedMethod reset = fixture.AddMethod(pair.Definition!, "Reset", Public, null);
		ManagedMethod create = fixture.AddMethod(pair.Definition!, "Create", Public | MethodAttributes.Static, pair);
		fixture.Meanings[reset] = new CalleeMeaning(EmissionFixture.Lift(reset, (t, r) =>
		{
			Set(t, r, t.Argument(0, reset.ArgumentTypes[0]), Read(t, r, total), Read(t, r, limit));
			return null;
		}, null, types));
		string isSecond = fixture.Print(Lift(pair, (t, r, output) =>
		{
			Set(t, r, output, t.Constant(1, 32), t.Constant(2, 32));
			r.Call(0, Game.FindMethod("Unit", "Enlist"), [t.Argument(0, Game.Unit)]);
			Set(t, r, output, Read(t, r, total), Read(t, r, limit));
		}));
		StubReason? withoutCreate = fixture.FindReason(Lift(pair, (t, r, output) => Set(t, r, output, Read(t, r, total), Read(t, r, limit))));
		fixture.Meanings[create] = new CalleeMeaning(EmissionFixture.Lift(create, (t, r) => t.Aggregate(pair, [Read(t, r, total), Read(t, r, limit)]), null, types));
		string isFirst = fixture.Print(Lift(pair, (t, r, output) => Set(t, r, output, Read(t, r, total), Read(t, r, limit))));

		using (Assert.Multiple())
		{
			await Assert.That(isFirst).IsEqualTo("output = Pair.Create();");
			await Assert.That(isSecond).EndsWith("output.Reset();");
			await Assert.That(withoutCreate).IsEqualTo(StubReason.InaccessibleMember);
		}

		Term Read(TermFactory t, EffectRecorder r, ManagedField field)
		{
			return r.Load(t.FieldAddress(null, field), Game.Int32);
		}
	}

	[Test]
	public async Task EveryUseOfTheParameterNeedsAValue()
	{
		ManagedMethod run = CreateRun(first.Owner);
		CilInstruction load = new(CilOpCodes.Ldarg_1);
		CilInstruction number = new(CilOpCodes.Ldc_I4_5);
		CilInstruction end = new(CilOpCodes.Ret);
		CilInstruction setFirst = new(CilOpCodes.Stfld, first.Definition);
		CilInstruction setSecond = new(CilOpCodes.Stfld, second.Definition);
		CilInstruction clear = new(CilOpCodes.Initobj, first.Owner.Definition!);
		ManagedMethod show = fixture.AddMethod(first.Owner.Definition!, "Show", Public, null);
		CilInstruction call = new(CilOpCodes.Call, show.Definition);
		CilInstruction fill = new(CilOpCodes.Call, run.Definition);

		using (Assert.Multiple())
		{
			await Accept(load, clear, end);
			await Accept(load, number, setFirst, load, number, setSecond, load, call, end);
			await Accept(load, number, setFirst, load, new CilInstruction(CilOpCodes.Ldfld, first.Definition), new CilInstruction(CilOpCodes.Pop), load, clear, end);
			await Accept(new CilInstruction(CilOpCodes.Ldarg_0), load, fill, end);
			await Accept(new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Throw));
			await Refuse("a method before a value", load, call, load, clear, end);
			await Refuse("a method after half of it", load, number, setFirst, load, call, load, clear, end);
			await Refuse("the end after half of it", load, number, setFirst, end);
			await Refuse("a field without a value", load, new CilInstruction(CilOpCodes.Ldfld, second.Definition), new CilInstruction(CilOpCodes.Pop), load, clear, end);
			await Refuse("nothing at all", end);
		}

		async Task Accept(params CilInstruction[] instructions)
		{
			await Assert.That(FindProblem(run, instructions)).IsNull();
		}

		async Task Refuse(string mistake, params CilInstruction[] instructions)
		{
			await Assert.That(FindProblem(run, instructions)).IsNotNull().Because(mistake);
		}
	}

	/// <summary>
	/// <c>if (count != 0) { output = default; }</c>
	/// </summary>
	[Test]
	public async Task EveryWayGivesTheParameterAValue()
	{
		ManagedMethod run = CreateRun(first.Owner);
		CilInstruction end = new(CilOpCodes.Ret);
		CilInstruction clear = new(CilOpCodes.Initobj, first.Owner.Definition!);
		CilInstruction otherWay = new(CilOpCodes.Ldarg_1);

		using (Assert.Multiple())
		{
			await Assert.That(FindProblem(run, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse, end.CreateLabel()), new(CilOpCodes.Ldarg_1), clear, end)).IsNotNull();
			await Assert.That(FindProblem(run, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse, otherWay.CreateLabel()), new(CilOpCodes.Ldarg_1), clear, new(CilOpCodes.Ret), otherWay, clear, end)).IsNull();
		}
	}

	/// <summary>
	/// <c>try { output = default; } finally { }</c>. The <c>finally</c> block also runs if the first line throws, but nothing behind it does.
	/// </summary>
	[Test]
	public async Task AFinallyBlockDoesNotForgetTheValue()
	{
		ManagedMethod run = CreateRun(first.Owner);
		CilMethodBody good = Create(true);
		CilMethodBody bad = Create(false);

		using (Assert.Multiple())
		{
			await Assert.That(OutParameterRules.FindProblem(run, layout, good)).IsNull();
			await Assert.That(OutParameterRules.FindProblem(run, layout, bad)).IsNotNull();
		}

		CilMethodBody Create(bool isAssigned)
		{
			CilMethodBody body = new();
			CilInstruction end = new(CilOpCodes.Ret);
			CilInstruction start = new(CilOpCodes.Ldarg_1);
			CilInstruction last = new(CilOpCodes.Endfinally);
			body.Instructions.AddRange([start, isAssigned ? new CilInstruction(CilOpCodes.Initobj, first.Owner.Definition!) : new CilInstruction(CilOpCodes.Pop), new CilInstruction(CilOpCodes.Leave, end.CreateLabel()), last, end]);
			CilExceptionHandler handler = new();
			handler.HandlerType = CilExceptionHandlerType.Finally;
			handler.TryStart = start.CreateLabel();
			handler.TryEnd = last.CreateLabel();
			handler.HandlerStart = last.CreateLabel();
			handler.HandlerEnd = end.CreateLabel();
			body.ExceptionHandlers.Add(handler);
			return body;
		}
	}

	private string? FindProblem(ManagedMethod method, params CilInstruction[] instructions)
	{
		CilMethodBody body = new();
		foreach (CilInstruction instruction in instructions)
		{
			body.Instructions.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
		}
		// The labels name the instructions that were copied.
		foreach (CilInstruction instruction in body.Instructions.Where(i => i.Operand is CilInstructionLabel))
		{
			instruction.Operand = body.Instructions[instructions.IndexOf(((CilInstructionLabel)instruction.Operand!).Instruction!)].CreateLabel();
		}
		return OutParameterRules.FindProblem(method, layout, body);
	}

	private ManagedType AddStructure(string typeName)
	{
		return Game.Model.GetManagedType(fixture.AddType(typeName, Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout));
	}

	/// <summary>
	/// <c>public void Run1(out T output)</c>
	/// </summary>
	private ManagedMethod CreateRun(ManagedType type)
	{
		ManagedMethod run = fixture.AddMethod($"Run{++count}", null, Game.Model.GetByReferenceType(type));
		run.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "output", ParameterAttributes.Out));
		return run;
	}

	private LiftedMethod Lift(ManagedType type, Action<TermFactory, EffectRecorder, Term> run)
	{
		ManagedMethod method = CreateRun(type);
		return EmissionFixture.Lift(method, (t, r) =>
		{
			run(t, r, t.Argument(1, method.ArgumentTypes[1]));
			return null;
		}, null, new SampleTypeLayout(Game.Model));
	}

	private void Set(TermFactory terms, EffectRecorder recorder, Term pair, Term one, Term two)
	{
		recorder.Store(0, terms.FieldAddress(pair, first), Game.Int32, one);
		recorder.Store(0, terms.FieldAddress(pair, second), Game.Int32, two);
	}
}
