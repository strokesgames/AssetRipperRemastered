using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Calls whose place the code of the callee has taken, together with the variables that it needs in memory. Most methods of the engine that
/// return a structure look like that.
/// </summary>
internal class InlinedFrameTests
{
	private const MethodAttributes Public = MethodAttributes.Public;
	private const MethodAttributes Private = MethodAttributes.Private;

	private readonly EmissionFixture fixture = new();
	private readonly SampleTypeLayout layout;
	private readonly ManagedType mover;
	private readonly ManagedField x;
	private readonly ManagedField y;
	private readonly ManagedMethod readPlace;
	private readonly ManagedMethod writePlace;
	private readonly ManagedMethod getPlace;
	private readonly ManagedMethod setPlace;

	/// <summary>
	/// <code>
	/// public class Mover
	/// {
	///     public Point GetPlace() { ReadPlace(out Point result); return result; }
	///     public void SetPlace(Point value) { WritePlace(ref value); }
	///     private extern void ReadPlace(out Point result);
	///     private extern void WritePlace(ref Point value);
	/// }
	/// </code>
	/// </summary>
	public InlinedFrameTests()
	{
		layout = new SampleTypeLayout(Game.Model);
		TypeDefinition definition = fixture.AddType("Mover", Game.Scripts.CorLibTypeFactory.Object.Type);
		mover = Game.Model.GetManagedType(definition);
		x = Game.FindField("Point", "X");
		y = Game.FindField("Point", "Y");
		ManagedType reference = Game.Model.GetByReferenceType(Game.Point);
		readPlace = fixture.AddMethod(definition, "ReadPlace", Private, null, reference);
		readPlace.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "result", ParameterAttributes.Out));
		writePlace = fixture.AddMethod(definition, "WritePlace", Private, null, reference);
		getPlace = Define(fixture.AddMethod(definition, "GetPlace", Public, Game.Point), 1, (t, r) => Read(t, r, t.Argument(0, mover), 0));
		setPlace = Define(fixture.AddMethod(definition, "SetPlace", Public, null, Game.Point), 1, (t, r) =>
		{
			Term value = t.Argument(1, Game.Point);
			Write(t, r, t.Argument(0, mover), 0, t.Member(value, 0, Game.Int32), t.Member(value, 1, Game.Int32));
			return null;
		});
	}

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task AStructureThatComesThroughAVariableIsAReturnValue()
	{
		string source = Print(CreateReader(1, 0));

		await Assert.That(source).IsEqualTo("return P_0.GetPlace().X + 1;");
	}

	[Test]
	public async Task AStructureThatGoesThroughAVariableIsAnArgument()
	{
		string source = Print(Lift(fixture.AddMethod("Run", null, mover, Game.Point), 1, (t, r) =>
		{
			Term value = t.Argument(2, Game.Point);
			r.CheckNotNull(0, t.Argument(1, mover));
			Write(t, r, t.Argument(1, mover), 0, t.Member(value, 0, Game.Int32), t.Member(value, 1, Game.Int32));
			return null;
		}));

		await Assert.That(source).IsEqualTo("P_0.SetPlace(P_1);");
	}

	/// <summary>
	/// Compilers give the variables of several calls the same place if they are not needed at the same time.
	/// </summary>
	[Test]
	[Arguments(1)]
	[Arguments(2)]
	public async Task EveryCallHasVariablesOfItsOwn(int count)
	{
		string source = Print(Lift(fixture.AddMethod("Run", Game.Int32, mover, mover), count, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			Term first = t.Member(Read(t, r, t.Argument(1, mover), 0), 0, Game.Int32);
			r.CheckNotNull(0, t.Argument(2, mover));
			Term second = t.Member(Read(t, r, t.Argument(2, mover), count - 1), 1, Game.Int32);
			return t.Add(first, second);
		}));

		await Assert.That(source).IsEqualTo("return P_0.GetPlace().X + P_1.GetPlace().Y;");
	}

	/// <summary>
	/// <c>public int Measure() { return GetPlace().X; }</c>, where the code of <c>GetPlace</c> is in <c>Measure</c>, and that in the caller.
	/// </summary>
	[Test]
	public async Task ACalleeCanHaveTheVariablesOfItsOwnCallee()
	{
		ManagedField count = fixture.AddField(mover.Definition!, "count", Game.Int32, FieldAttributes.Private);
		Define(fixture.AddMethod(mover.Definition!, "Measure", Public, Game.Int32), 0, (t, r) =>
		{
			Term place = r.Call(0, getPlace, [t.Argument(0, mover)])!;
			return Finish(t, r, t.Argument(0, mover), t.Member(place, 0, Game.Int32));
		});
		string source = Print(Lift(fixture.AddMethod("Run", Game.Int32, mover), 1, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			return Finish(t, r, t.Argument(1, mover), t.Member(Read(t, r, t.Argument(1, mover), 0), 0, Game.Int32));
		}));

		await Assert.That(source).IsEqualTo("return P_0.Measure();");

		Term Finish(TermFactory terms, EffectRecorder recorder, Term self, Term value)
		{
			Term sum = terms.Add(value, recorder.Load(terms.FieldAddress(self, count), Game.Int32));
			recorder.Store(0, terms.FieldAddress(self, count), Game.Int32, sum);
			return sum;
		}
	}

	/// <summary>
	/// <c>public static Point Turn(float angle) { TurnBy(angle * 0.017453292f, out Point result); return result; }</c>, with a constant for the
	/// angle. The compiler has computed the product.
	/// </summary>
	[Test]
	[Arguments(90f, "90f")]
	[Arguments(-90f, "-90f")]
	[Arguments(12.5f, "12.5f")]
	[Arguments(0f, "0f")]
	[Arguments(33.3f, "33.3f")]
	public async Task AConstantArgumentIsFoundBehindTheProduct(float angle, string expected)
	{
		const float Factor = 0.017453292f;
		ManagedMethod turnBy = fixture.AddMethod(mover.Definition!, "TurnBy", Private | MethodAttributes.Static, null, Game.Single, Game.Model.GetByReferenceType(Game.Point));
		Define(fixture.AddMethod(mover.Definition!, "Turn", Public | MethodAttributes.Static, Game.Point, Game.Single), 1, (t, r) =>
			Turn(t, r, t.FloatOperation(TermKind.FloatMultiply, t.Argument(0, Game.Single), Number(t, Factor))));
		string source = Print(Lift(fixture.AddMethod("Run", Game.Int32), 1, (t, r) => t.Member(Turn(t, r, Number(t, angle * Factor)), 1, Game.Int32)));

		await Assert.That(source).IsEqualTo($"return Mover.Turn({expected}).Y;");

		Term Turn(TermFactory terms, EffectRecorder recorder, Term value)
		{
			recorder.Call(0, turnBy, [value, terms.VariableAddress(0, Game.Point)]);
			return Load(terms, recorder, 0);
		}

		static Term Number(TermFactory terms, float value)
		{
			return terms.Constant(BitConverter.SingleToUInt32Bits(value), 32);
		}
	}

	/// <summary>
	/// The code of the engine clears its variable at the start. If the place was used before, the machine code still does that, but nobody
	/// needs it, because <c>ReadPlace</c> gives it a value.
	/// </summary>
	[Test]
	public async Task ClearingAVariableForAnOutParameterIsNothing()
	{
		ManagedMethod caller = fixture.AddMethod("Run", Game.Int32, mover, mover);
		string source = Print(Lift(caller, 1, (t, r) => Run(t, r, readPlace)));
		StubReason? reason = fixture.FindReason(Lift(caller, 1, (t, r) => Run(t, r, writePlace)));

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("return P_0.GetPlace().X + P_1.GetPlace().Y;");
			await Assert.That(reason).IsNotNull();
		}

		Term Run(TermFactory terms, EffectRecorder recorder, ManagedMethod last)
		{
			Term address = terms.VariableAddress(0, Game.Point);
			recorder.CheckNotNull(0, terms.Argument(1, mover));
			Term first = terms.Member(Read(terms, recorder, terms.Argument(1, mover), 0), 0, Game.Int32);
			recorder.CheckNotNull(0, terms.Argument(2, mover));
			recorder.Store(0, terms.FieldAddress(address, x), Game.Int32, terms.Constant(0, 32));
			recorder.Store(0, terms.FieldAddress(address, y), Game.Int32, terms.Constant(0, 32));
			recorder.Call(0, last, [terms.Argument(2, mover), address]);
			return terms.Add(first, terms.Member(Load(terms, recorder, 0), 1, Game.Int32));
		}
	}

	/// <summary>
	/// <c>second.SetPlace(first.GetPlace());</c>, where the same variable gets the value and gives it away.
	/// </summary>
	[Test]
	public async Task OneVariableCanLeadFromACalleeToTheNext()
	{
		string source = Print(Lift(fixture.AddMethod("Run", null, mover, mover), 1, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(2, mover));
			Read(t, r, t.Argument(2, mover), 0);
			r.CheckNotNull(0, t.Argument(1, mover));
			r.Call(0, writePlace, [t.Argument(1, mover), t.VariableAddress(0, Game.Point)]);
			return null;
		}));

		await Assert.That(source).IsEqualTo("P_0.SetPlace(P_1.GetPlace());");
	}

	/// <summary>
	/// The caller hands the variable to somebody else, so it is one of its own.
	/// </summary>
	[Test]
	public async Task AVariableThatTheCallerNeedsIsNoVariableOfACallee()
	{
		StubReason? reason = fixture.FindReason(Lift(fixture.AddMethod("Run", Game.Int32, mover), 1, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			Term place = Read(t, r, t.Argument(1, mover), 0);
			r.Call(0, Game.FindMethod("Point", "GetX"), [t.VariableAddress(0, Game.Point)]);
			return t.Member(place, 0, Game.Int32);
		}));

		await Assert.That(reason).IsNotNull();
	}

	/// <summary>
	/// Whatever the witness says about the variables of a callee, the checker compares them with the machine code.
	/// </summary>
	[Test]
	public async Task WrongVariablesAreRefused()
	{
		// The machine code uses variable 1, and variable 2 is a number.
		LiftedMethod method = CreateReader(2, 1);
		method = new LiftedMethod(method.Method, method.Terms, method.Variables.Add(new FrameVariable(2, Game.Int32)), method.Blocks, method.Types);
		GeneratedBody body = fixture.Generate(method);
		int call = body.Witness.InlinedCalls.Single();

		using (Assert.Multiple())
		{
			await Assert.That(body.Witness.Frames.Single().Frames.Single().Variables.Single()).IsEqualTo(1);
			await Assert.That(Check(Frame(1))).IsEqualTo("None");
			await Assert.That(Check()).IsNotEqualTo("None").Because("nobody says which variable it is");
			await Assert.That(Check(Frame(0))).IsNotEqualTo("None").Because("the machine code uses the other one");
			await Assert.That(Check(Frame(2))).IsNotEqualTo("None").Because("it has another type");
			await Assert.That(Check(Frame(3))).IsNotEqualTo("None").Because("there is no such variable");
			await Assert.That(Check(Frame(-1))).IsNotEqualTo("None").Because("there is no such variable");
			await Assert.That(Check(Frame(1, 1))).IsNotEqualTo("None").Because("the callee has only one");
			await Assert.That(Check(Frame())).IsNotEqualTo("None").Because("the callee has one");
			await Assert.That(Check(new InlinedFrames(call, [new CalleeFrame(setPlace, [1])]))).IsNotEqualTo("None").Because("that is another method");
			await Assert.That(Check(new InlinedFrames(call + 1, [new CalleeFrame(getPlace, [1])]))).IsNotEqualTo("None").Because("that is no call");
			await Assert.That(Check(Frame(1), Frame(1))).IsNotEqualTo("None").Because("the call has two claims");
		}

		InlinedFrames Frame(params int[] variables)
		{
			return new InlinedFrames(call, [new CalleeFrame(getPlace, [.. variables])]);
		}

		string Check(params InlinedFrames[] frames)
		{
			Witness witness = new(body.Witness.CutPoints, body.Witness.Variables, [], body.Witness.InlinedCalls, [.. frames]);
			return fixture.Check(method, new GeneratedBody(body.Body, witness)).Obligation.ToString();
		}
	}

	/// <summary>
	/// <code>
	/// Point point = new Point { X = 7 };
	/// int result = mover.GetPlace().X;
	/// return point.X;
	/// </code>
	/// In the machine code, <c>GetPlace</c> writes to the variable from which the result comes. An IL local for the same variable would hide that
	/// the source returns something else.
	/// </summary>
	[Test]
	public async Task AVariableIsNotForALocalAndACalleeAtTheSameTime()
	{
		ManagedMethod caller = fixture.AddMethod("Run", Game.Int32, mover);
		LiftedMethod method = Lift(caller, 1, (t, r) =>
		{
			Term address = t.VariableAddress(0, Game.Point);
			r.CheckNotNull(0, t.Argument(1, mover));
			r.Store(0, t.FieldAddress(address, x), Game.Int32, t.Constant(7, 32));
			r.Store(0, t.FieldAddress(address, y), Game.Int32, t.Constant(0, 32));
			return t.Member(Read(t, r, t.Argument(1, mover), 0), 0, Game.Int32);
		});
		CilMethodBody code = new();
		CilLocalVariable local = new(Game.Point.Definition!.ToTypeSignature(true));
		code.LocalVariables.Add(local);
		code.InitializeLocals = true;
		code.Instructions.Add(CilOpCodes.Ldloca, local);
		code.Instructions.Add(CilOpCodes.Ldc_I4_7);
		code.Instructions.Add(CilOpCodes.Stfld, x.Definition);
		code.Instructions.Add(CilOpCodes.Ldloca, local);
		code.Instructions.Add(CilOpCodes.Ldc_I4_0);
		code.Instructions.Add(CilOpCodes.Stfld, y.Definition);
		code.Instructions.Add(CilOpCodes.Ldarg_1);
		code.Instructions.Add(CilOpCodes.Callvirt, getPlace.Definition);
		code.Instructions.Add(CilOpCodes.Pop);
		code.Instructions.Add(CilOpCodes.Ldloc_0);
		code.Instructions.Add(CilOpCodes.Ldfld, x.Definition);
		code.Instructions.Add(CilOpCodes.Ret);
		Witness witness = new([new CutPoint(0, 0, [])], [new VariableBinding(0, 0)], [], [7], [new InlinedFrames(7, [new CalleeFrame(getPlace, [0])])]);
		CheckResult result = fixture.Check(method, new GeneratedBody(code, witness));

		using (Assert.Multiple())
		{
			await Assert.That(result.IsAccepted).IsFalse();
			await Assert.That(result.Detail!).Contains("cannot have such variables");
		}
	}

	/// <summary>
	/// <c>ReadPlace(out Point point); Rest(); return mode == 0 ? point.X : 0;</c>, where the variable is read in another block, behind a call
	/// that cannot have changed it.
	/// </summary>
	[Test]
	public async Task AVariableKeepsItsValueInTheNextBlocks()
	{
		ManagedMethod rest = fixture.AddMethod(mover.Definition!, "Rest", Public, null);
		ManagedMethod report = fixture.AddMethod(mover.Definition!, "Report", Public, Game.Int32, Game.Int32);
		fixture.Meanings[report] = new CalleeMeaning(Create(report, 0, false, x));
		ManagedMethod run = fixture.AddMethod("Run", Game.Int32, mover, Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Print(Create(run, 1, true, x))).IsEqualTo("return P_0.Report(P_1);");
			await Assert.That(fixture.FindReason(Create(run, 1, true, y))).IsNotNull().Because("it returns another part");
		}

		LiftedMethod Create(ManagedMethod method, int self, bool isChecked, ManagedField part)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term address = terms.VariableAddress(0, Game.Point);
			ImmutableArray<Term> nonNull = EntryFacts.GetNonNull(method, terms);
			EffectRecorder start = new(terms, 0, nonNull, []);
			if (isChecked)
			{
				start.CheckNotNull(0, terms.Argument(self, mover));
			}
			start.Call(0, readPlace, [terms.Argument(self, mover), address]);
			start.Call(0, rest, [terms.Argument(self, mover)]);
			EffectRecorder next = new(terms, 1, nonNull, []);
			return new LiftedMethod(method, terms, [new FrameVariable(0, Game.Point)],
			[
				new LiftedBlock(0, 0, [], nonNull, [], [.. start.Effects], BlockExit.Branch(terms.IsZero(terms.Argument(self + 1, Game.Int32)), new BlockEdge(1, []), new BlockEdge(2, []))),
				new LiftedBlock(1, 1, [], nonNull, [], [], BlockExit.Return(next.Load(terms.FieldAddress(address, part), Game.Int32))),
				new LiftedBlock(2, 2, [], nonNull, [], [], BlockExit.Return(terms.Constant(0, 32))),
			], layout);
		}
	}

	/// <summary>
	/// While a method runs, a method that it calls cannot have the same variable.
	/// </summary>
	[Test]
	public async Task AMethodDoesNotShareItsVariablesWithItsCallees()
	{
		ManagedMethod twice = Define(fixture.AddMethod(mover.Definition!, "Twice", Public, Game.Point), 1, (t, r) =>
		{
			Read(t, r, t.Argument(0, mover), 0);
			r.Call(0, getPlace, [t.Argument(0, mover)]);
			return Load(t, r, 0);
		});
		LiftedMethod method = Lift(fixture.AddMethod("Run", Game.Point, mover), 2, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			Read(t, r, t.Argument(1, mover), 0);
			return Read(t, r, t.Argument(1, mover), 0);
		});
		LiftedMethod right = Lift(method.Method, 2, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			Term first = Read(t, r, t.Argument(1, mover), 0);
			Read(t, r, t.Argument(1, mover), 1);
			return first;
		});

		using (Assert.Multiple())
		{
			await Assert.That(Check(right, 0, 1)).IsEqualTo("None");
			await Assert.That(Check(method, 0, 0)).IsNotEqualTo("None").Because("the first value is lost there");
			await Assert.That(Check(method, 0, 1)).IsNotEqualTo("None");
		}

		string Check(LiftedMethod lifted, int own, int inner)
		{
			CilMethodBody code = new();
			code.Instructions.Add(CilOpCodes.Ldarg_1);
			code.Instructions.Add(CilOpCodes.Callvirt, twice.Definition);
			code.Instructions.Add(CilOpCodes.Ret);
			Witness witness = new([new CutPoint(0, 0, [])], [], [], [1], [new InlinedFrames(1, [new CalleeFrame(twice, [own]), new CalleeFrame(getPlace, [inner])])]);
			return fixture.Check(lifted, new GeneratedBody(code, witness)).Obligation.ToString();
		}
	}

	/// <summary>
	/// <c>return mover.GetPlace().X + 1;</c> with the code of <c>GetPlace</c>.
	/// </summary>
	private LiftedMethod CreateReader(int count, int variable)
	{
		return Lift(fixture.AddMethod("Run", Game.Int32, mover), count, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, mover));
			return t.Add(t.Member(Read(t, r, t.Argument(1, mover), variable), 0, Game.Int32), t.Constant(1, 32));
		});
	}

	private Term Read(TermFactory terms, EffectRecorder recorder, Term self, int variable)
	{
		recorder.Call(0, readPlace, [self, terms.VariableAddress(variable, Game.Point)]);
		return Load(terms, recorder, variable);
	}

	private Term Load(TermFactory terms, EffectRecorder recorder, int variable)
	{
		Term address = terms.VariableAddress(variable, Game.Point);
		return terms.Aggregate(Game.Point, [recorder.Load(terms.FieldAddress(address, x), Game.Int32), recorder.Load(terms.FieldAddress(address, y), Game.Int32)]);
	}

	private void Write(TermFactory terms, EffectRecorder recorder, Term self, int variable, Term valueX, Term valueY)
	{
		Term address = terms.VariableAddress(variable, Game.Point);
		recorder.Store(0, terms.FieldAddress(address, x), Game.Int32, valueX);
		recorder.Store(0, terms.FieldAddress(address, y), Game.Int32, valueY);
		recorder.Call(0, writePlace, [self, address]);
	}

	private ManagedMethod Define(ManagedMethod method, int count, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		fixture.Meanings[method] = new CalleeMeaning(Lift(method, count, lift));
		return method;
	}

	private LiftedMethod Lift(ManagedMethod method, int count, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		LiftedMethod lifted = EmissionFixture.Lift(method, lift, null, layout);
		return new LiftedMethod(method, lifted.Terms, [.. Enumerable.Range(0, count).Select(i => new FrameVariable(i, Game.Point))], lifted.Blocks, lifted.Types);
	}

	private string Print(LiftedMethod method)
	{
		return fixture.Print(method);
	}
}
