using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that the proof accepts code with by-references and rejects it with a mistake.
/// </summary>
internal class ByReferenceProofTests
{
	private readonly SampleGame game = new();
	private readonly BodyChecker checker;

	private ManagedField X => game.FindField("Point", "X");

	private ManagedField Y => game.FindField("Point", "Y");

	private ManagedField Health => game.FindField("Unit", "health");

	private ManagedField Position => game.FindField("Unit", "position");

	private ManagedType NumberReference => game.Model.GetByReferenceType(game.Int32);

	public ByReferenceProofTests()
	{
		SampleRules rules = new(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	/// <summary><c>int Point.GetX() { X = Y + 1; return Y; }</c></summary>
	[Test]
	public async Task FieldsOfAStructureAreToldApart()
	{
		ManagedMethod method = game.FindMethod("Point", "GetX");
		await CheckMutants(method, (t, r) =>
			{
				Term self = t.Argument(0, method.ArgumentTypes[0]);
				Term y = r.Load(t.FieldAddress(self, Y), game.Int32);
				r.Store(0, t.FieldAddress(self, X), game.Int32, t.Add(y, t.Int32(1)));
				return y;
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Y.Definition), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stfld, X.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Y.Definition), new(CilOpCodes.Ret),
			],
			"exchange 0");
	}

	/// <summary><c>void Unit.AddTo(ref int total) { int old = health; total = 5; health = old + health; }</c></summary>
	[Test]
	public async Task AStoreThroughAByReferenceStaysWhereItIs()
	{
		ManagedMethod method = game.FindMethod("Unit", "AddTo");
		await CheckMutants(method, (t, r) =>
			{
				Term health = t.FieldAddress(t.Argument(0, game.Unit), Health);
				Term total = t.Argument(1, NumberReference);
				Term old = r.Load(health, game.Int32);
				r.Store(0, total, game.Int32, t.Int32(5));
				r.Store(0, health, game.Int32, t.Add(old, r.Load(health, game.Int32)));
				return null;
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stind_I4),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health.Definition), new(CilOpCodes.Add), new(CilOpCodes.Stfld, Health.Definition), new(CilOpCodes.Ret),
			]);
	}

	/// <summary><c>void Unit.SetHealth(int value) { AddTo(ref health); position.GetX(); AddTo(ref position.Y); }</c></summary>
	[Test]
	public async Task AddressesOfFieldsAreToldApart()
	{
		ManagedMethod method = game.FindMethod("Unit", "SetHealth");
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		ManagedMethod getX = game.FindMethod("Point", "GetX");
		await CheckMutants(method, (t, r) =>
			{
				Term self = t.Argument(0, game.Unit);
				r.Call(0, addTo, [self, t.FieldAddress(self, Health)]);
				r.Call(0, getX, [t.FieldAddress(self, Position)]);
				r.Call(0, addTo, [self, t.FieldAddress(t.FieldAddress(self, Position), Y)]);
				return null;
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, Health.Definition), new(CilOpCodes.Call, addTo.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, Position.Definition), new(CilOpCodes.Call, getX.Definition), new(CilOpCodes.Pop),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, Position.Definition), new(CilOpCodes.Ldflda, Y.Definition), new(CilOpCodes.Call, addTo.Definition), new(CilOpCodes.Ret),
			],
			"exchange 0", "exchange 8", "3 call Unit.AddTo -> callvirt Unit.AddTo", "12 call Unit.AddTo -> callvirt Unit.AddTo");
	}

	/// <summary><c>int first = 5; int second = 6; AddTo(ref first); AddTo(ref second); second = first - 1; AddTo(ref second); return second;</c></summary>
	[Test]
	public async Task VariablesAreToldApart()
	{
		ManagedMethod method = game.FindMethod("Unit", "GetHealth");
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		await CheckVariableMutants(method, [game.Int32, game.Int32], (t, r) =>
			{
				Term first = t.VariableAddress(0, game.Int32);
				Term second = t.VariableAddress(1, game.Int32);
				Term self = t.Argument(0, game.Unit);
				r.Store(0, first, game.Int32, t.Int32(5));
				r.Store(0, second, game.Int32, t.Int32(6));
				r.Call(0, addTo, [self, first]);
				r.Call(0, addTo, [self, second]);
				r.Store(0, second, game.Int32, t.Add(r.Load(first, game.Int32), t.Int32(-1)));
				r.Call(0, addTo, [self, second]);
				return r.Load(second, game.Int32);
			},
			[
				new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldc_I4_6), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Call, addTo.Definition),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)1), new(CilOpCodes.Call, addTo.Definition),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Sub), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)1), new(CilOpCodes.Call, addTo.Definition),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ret),
			],
			"6 call Unit.AddTo -> callvirt Unit.AddTo", "9 call Unit.AddTo -> callvirt Unit.AddTo", "16 call Unit.AddTo -> callvirt Unit.AddTo");
	}

	/// <summary><c>Point point = new Point(1, 2); point.GetX(); point = new Point(3, 4); return point.GetX();</c></summary>
	[Test]
	public async Task ConstructorsOfStructuresAreToldApart()
	{
		ManagedMethod method = game.FindMethod("Unit", "GetHealth");
		ManagedMethod getX = game.FindMethod("Point", "GetX");
		ManagedMethod constructor = AddConstructor(game.Int32, game.Int32);
		await CheckVariableMutants(method, [game.Point, game.Point], (t, r) =>
			{
				Term point = t.VariableAddress(0, game.Point);
				r.Call(0, constructor, [point, t.Int32(1), t.Int32(2)]);
				r.Call(0, getX, [point]);
				r.Call(0, constructor, [point, t.Int32(3), t.Int32(4)]);
				return r.Call(0, getX, [point]);
			},
			[
				new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Call, getX.Definition), new(CilOpCodes.Pop),
				new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Ldc_I4_4), new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Call, getX.Definition), new(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>newobj</c> only means the same as the call of the constructor on a variable if nobody can see the difference between that variable
	/// and a new one.
	/// </summary>
	[Test]
	public async Task ANewStructureHasToGoToItsVariable()
	{
		ManagedMethod method = game.FindMethod("Unit", "GetHealth");
		ManagedMethod getX = game.FindMethod("Point", "GetX");
		ManagedMethod copy = AddConstructor(game.Model.GetByReferenceType(game.Point));
		ManagedMethod create = AddConstructor(game.Int32, game.Int32);
		CilInstruction[] numbers = [new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Ldc_I4_2)];
		CilInstruction[] end = [new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Call, getX.Definition), new(CilOpCodes.Ret)];
		Func<TermFactory, EffectRecorder, Term?> creates = (t, r) =>
		{
			Term point = t.VariableAddress(0, game.Point);
			r.Call(0, create, [point, t.Int32(1), t.Int32(2)]);
			return r.Call(0, getX, [point]);
		};
		Func<TermFactory, EffectRecorder, Term?> copiesOther = (t, r) =>
		{
			r.Call(0, copy, [t.VariableAddress(0, game.Point), t.VariableAddress(1, game.Point)]);
			return r.Call(0, getX, [t.VariableAddress(0, game.Point)]);
		};
		Func<TermFactory, EffectRecorder, Term?> copiesItself = (t, r) =>
		{
			r.Call(0, copy, [t.VariableAddress(0, game.Point), t.VariableAddress(0, game.Point)]);
			return r.Call(0, getX, [t.VariableAddress(0, game.Point)]);
		};

		using (Assert.Multiple())
		{
			await Assert.That(Accepts(creates, [.. numbers, new(CilOpCodes.Newobj, create.Definition), new(CilOpCodes.Stloc_0), .. end])).IsTrue();
			await Assert.That(Accepts(creates, [.. numbers, new(CilOpCodes.Newobj, create.Definition), new(CilOpCodes.Stloc_1), .. end])).IsFalse().Because("it goes to the other variable");
			await Assert.That(Accepts(creates, [.. numbers, new(CilOpCodes.Newobj, create.Definition), new(CilOpCodes.Pop), .. end])).IsFalse().Because("it is lost");
			await Assert.That(Accepts(creates, [.. numbers, new(CilOpCodes.Newobj, create.Definition), new(CilOpCodes.Nop), new(CilOpCodes.Stloc_0), .. end])).IsFalse().Because("it does not go to the variable at once");
			await Assert.That(Accepts(copiesOther, [new(CilOpCodes.Ldloca_S, (byte)1), new(CilOpCodes.Newobj, copy.Definition), new(CilOpCodes.Stloc_0), .. end])).IsTrue();
			await Assert.That(Accepts(copiesItself, [new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Newobj, copy.Definition), new(CilOpCodes.Stloc_0), .. end])).IsFalse().Because("the constructor reads the fields that it has just written");
			await Assert.That(Accepts(copiesItself, [new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Call, copy.Definition), .. end])).IsTrue();
		}

		bool Accepts(Func<TermFactory, EffectRecorder, Term?> lift, CilInstruction[] code)
		{
			return IsAccepted(CreateSample(method, [game.Point, game.Point], lift, code));
		}
	}

	private ManagedMethod AddConstructor(params ManagedType[] parameters)
	{
		MethodSignature signature = MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void, parameters.Select(p => p.Signature));
		MethodDefinition definition = new(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, signature);
		game.Point.Definition!.Methods.Add(definition);
		return game.Model.GetManagedMethod(game.Point, definition, []);
	}

	/// <summary>
	/// Checks that the IL is accepted, and that every small change is refused except for some that change nothing.
	/// </summary>
	private Task CheckMutants(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift, CilInstruction[] code, params string[] harmless)
	{
		return CheckVariableMutants(method, [], lift, code, harmless);
	}

	/// <inheritdoc cref="CheckMutants"/>
	/// <param name="variables">The types of the variables of the machine code, which are the first locals.</param>
	private async Task CheckVariableMutants(ManagedMethod method, ManagedType[] variables, Func<TermFactory, EffectRecorder, Term?> lift, CilInstruction[] code, params string[] harmless)
	{
		ProofSample sample = CreateSample(method, variables, lift, code);
		List<string> accepted = [];
		int count = 0;
		foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample))
		{
			count++;
			if (IsAccepted(mutant))
			{
				accepted.Add(description);
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(IsAccepted(sample)).IsTrue();
			await Assert.That(accepted.Order(StringComparer.Ordinal)).IsEquivalentTo(harmless);
			await Assert.That(count).IsGreaterThan(50);
		}
	}

	private ProofSample CreateSample(ManagedMethod method, ManagedType[] variables, Func<TermFactory, EffectRecorder, Term?> lift, CilInstruction[] code)
	{
		return new ProofSample(method, Lift, [.. code], variables.Length == 0 ? [game.Int32, game.Int32] : [.. variables, game.Int32], _ => [new CutPoint(0, 0, [])], [])
		{
			Variables = [.. variables.Select((_, i) => new VariableBinding(i, i))],
		};

		LiftedMethod Lift(TermFactory terms)
		{
			EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
			Term? result = lift(terms, recorder);
			return new LiftedMethod(method, terms, [.. variables.Select((v, i) => new FrameVariable(i, v))], [new LiftedBlock(0, 0, [], EntryFacts.GetNonNull(method, terms), [], [.. recorder.Effects], BlockExit.Return(result))]);
		}
	}

	private bool IsAccepted(ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		try
		{
			return checker.Check(sample.Lift(terms), sample.Generate(terms)).IsAccepted;
		}
		catch (StubException)
		{
			return false;
		}
	}
}
