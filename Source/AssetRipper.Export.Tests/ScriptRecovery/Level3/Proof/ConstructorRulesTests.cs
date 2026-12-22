using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Constructors of Unit whose machine code and IL always agree, so only the rule about the base call can reject them.
/// </summary>
internal class ConstructorRulesTests
{
	private readonly SampleGame game = new();
	private readonly BodyChecker checker;
	private readonly ManagedMethod constructor;
	private readonly ManagedMethod baseConstructor;
	private readonly ManagedField health;

	public ConstructorRulesTests()
	{
		SampleRules rules = new(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		constructor = game.FindMethod("Unit", ".ctor");
		baseConstructor = game.FindMethod("Entity", ".ctor");
		health = game.FindField("Unit", "health");
	}

	private CilInstruction[] BaseCall => [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, baseConstructor.Definition)];

	private CilInstruction[] StoreHealth => [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, health.Definition)];

	[Test]
	public async Task OneCallOfTheBaseConstructorIsAccepted()
	{
		CheckResult result = Check((t, r) => CallBase(t, r), [.. BaseCall, new(CilOpCodes.Ret)]);

		await Assert.That(result.IsAccepted).IsTrue().Because(result.Detail ?? "");
	}

	[Test]
	public async Task AFieldInitializerMayComeFirst()
	{
		CheckResult result = Check((t, r) =>
			{
				Store(t, r);
				CallBase(t, r);
			},
			[.. StoreHealth, .. BaseCall, new(CilOpCodes.Ret)]);

		await Assert.That(result.IsAccepted).IsTrue().Because(result.Detail ?? "");
	}

	[Test]
	public async Task AMissingOrRepeatedCallIsRejected()
	{
		CheckResult missing = Check((t, r) => Store(t, r), [.. StoreHealth, new(CilOpCodes.Ret)]);
		CheckResult repeated = Check((t, r) =>
			{
				CallBase(t, r);
				CallBase(t, r);
			},
			[.. BaseCall, .. BaseCall, new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(missing.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
			await Assert.That(repeated.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
		}
	}

	[Test]
	public async Task ACallOfAConstructorFartherUpIsRejected()
	{
		CheckResult result = Check((t, r) => r.Call(0, game.ObjectConstructor, [t.Argument(0, game.Unit)]),
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, game.ObjectConstructor.Definition), new(CilOpCodes.Ret)]);

		await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	[Test]
	public async Task ACallOfItselfIsRejected()
	{
		CheckResult result = Check((t, r) => r.Call(0, constructor, [t.Argument(0, game.Unit)]),
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, constructor.Definition), new(CilOpCodes.Ret)]);

		await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	[Test]
	public async Task ACallAfterABranchIsRejected()
	{
		CheckResult result = Check((t, r) => CallBase(t, r), [new(CilOpCodes.Br_S, 1), .. BaseCall, new(CilOpCodes.Ret)]);

		await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	[Test]
	public async Task AStatementThatIsNoInitializerCannotComeFirst()
	{
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		CheckResult result = Check((t, r) =>
			{
				r.Call(0, setHealth, [t.Argument(0, game.Unit), t.Constant(5, 32)]);
				CallBase(t, r);
			},
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Call, setHealth.Definition), .. BaseCall, new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
			await Assert.That(result.Detail).Contains("comes before the constructor call");
		}
	}

	[Test]
	public async Task ArgumentsOfTheCallAreEvaluatedFirst()
	{
		// Unit(Unit other) : this(other.health) { }
		(ManagedMethod copy, ManagedMethod withHealth) = AddConstructors();
		Term Other(TermFactory terms) => terms.Argument(1, game.Unit);
		ProofSample sample = ProofSamples.OneBlock(copy, (t, r) =>
			{
				r.CheckNotNull(0, Other(t));
				return r.Call(0, withHealth, [t.Argument(0, game.Unit), r.Load(t.FieldAddress(Other(t), health), game.Int32)]);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Call, withHealth.Definition), new(CilOpCodes.Ret));

		CheckResult result = Check(sample);

		await Assert.That(result.IsAccepted).IsTrue().Because(result.Detail ?? "");
	}

	[Test]
	public async Task AFieldInitializerDoesNotSeeTheArguments()
	{
		// Unit(int health) { this.health = health; base(); } is no C#.
		(_, ManagedMethod withHealth) = AddConstructors();
		ProofSample sample = ProofSamples.OneBlock(withHealth, (t, r) =>
			{
				r.Store(0, t.FieldAddress(t.Argument(0, game.Unit), health), game.Int32, t.Argument(1, game.Int32));
				return CallBase(t, r);
			},
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, health.Definition), .. BaseCall, new(CilOpCodes.Ret)]);

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	/// <summary>
	/// If the other constructor stays a stub, the decompiler prints the stores and then <c>base._002Ector();</c>, which is no C#.
	/// </summary>
	[Test]
	public async Task AFieldInitializerNeedsTheOnlyConstructor()
	{
		(ManagedMethod copy, _) = AddConstructors();
		CilInstruction[] code = [.. StoreHealth, .. BaseCall, new(CilOpCodes.Ret)];
		ProofSample sample = ProofSamples.OneBlock(copy, StoreAndCallBase, [.. code]);
		CheckResult result = Check((t, r) => StoreAndCallBase(t, r), [.. code]);
		CheckResult withoutInitializer = Check((t, r) => CallBase(t, r), [.. BaseCall, new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Obligation).IsEqualTo(ProofObligation.ConstructorChain);
			await Assert.That(result.Detail).Contains("has other constructors");
			await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.ConstructorChain);
			await Assert.That(withoutInitializer.IsAccepted).IsTrue();
		}

		Term? StoreAndCallBase(TermFactory terms, EffectRecorder recorder)
		{
			Store(terms, recorder);
			return CallBase(terms, recorder);
		}
	}

	/// <summary>
	/// The initializers are in the constructor that <c>this(...)</c> calls, so nothing can come before it.
	/// </summary>
	[Test]
	public async Task AConstructorThatCallsASiblingHasNoInitializers()
	{
		(ManagedMethod copy, ManagedMethod withHealth) = AddConstructors();
		ProofSample sample = ProofSamples.OneBlock(copy, (t, r) =>
			{
				Store(t, r);
				return r.Call(0, withHealth, [t.Argument(0, game.Unit), t.Constant(1, 32)]);
			},
			[.. StoreHealth, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Call, withHealth.Definition), new(CilOpCodes.Ret)]);

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	/// <summary>
	/// <c>public Unit target = new Unit { health = 5 };</c> and the same with a property.
	/// </summary>
	[Test]
	public async Task AnObjectInitializerIsAnExpression()
	{
		ManagedField target = game.FindField("Unit", "target");
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		CheckResult result = Check((t, r) =>
			{
				Term created = r.Allocate(0, game.Unit);
				r.Call(0, constructor, [created]);
				r.Store(0, t.FieldAddress(created, health), game.Int32, t.Constant(5, 32));
				r.Call(0, setHealth, [created, t.Constant(6, 32)]);
				r.Store(0, t.FieldAddress(t.Argument(0, game.Unit), target), game.Unit, created);
				CallBase(t, r);
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newobj, constructor.Definition),
				new(CilOpCodes.Dup), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, health.Definition),
				new(CilOpCodes.Dup), new(CilOpCodes.Ldc_I4_6), new(CilOpCodes.Callvirt, setHealth.Definition),
				new(CilOpCodes.Stfld, target.Definition), .. BaseCall, new(CilOpCodes.Ret),
			]);

		await Assert.That(result.IsAccepted).IsTrue().Because(result.Detail ?? "");
	}

	[Test]
	public async Task OtherStatementsCannotComeFirst()
	{
		ManagedField count = game.FindField("Unit", "count");
		ManagedMethod register = game.FindMethod("Registry", "Register");
		CheckResult store = Check((t, r) =>
			{
				r.Store(0, t.FieldAddress(null, count), game.Int32, t.Constant(5, 32));
				CallBase(t, r);
			},
			[new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stsfld, count.Definition), .. BaseCall, new(CilOpCodes.Ret)]);
		CheckResult call = Check((t, r) =>
			{
				r.InitializeClass(0, game.Registry);
				r.Call(0, register, [t.Constant(0, 64)]);
				CallBase(t, r);
			},
			[new(CilOpCodes.Ldnull), new(CilOpCodes.Call, register.Definition), .. BaseCall, new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(store.Obligation).IsEqualTo(ProofObligation.ConstructorChain).Because(store.Detail ?? "");
			await Assert.That(call.Obligation).IsEqualTo(ProofObligation.ConstructorChain).Because(call.Detail ?? "");
		}
	}

	[Test]
	public async Task OtherMethodsCallNoConstructorOnAnExistingObject()
	{
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		ProofSample sample = ProofSamples.OneBlock(tick, (t, r) => r.Call(0, constructor, [t.Argument(0, game.Unit)]),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, constructor.Definition), new(CilOpCodes.Ret));

		await Assert.That(Check(sample).Obligation).IsEqualTo(ProofObligation.ConstructorChain);
	}

	/// <summary>
	/// Adds the constructors Unit(Unit) and Unit(int).
	/// </summary>
	private (ManagedMethod Copy, ManagedMethod WithHealth) AddConstructors()
	{
		return (Add(game.Unit), Add(game.Int32));

		ManagedMethod Add(ManagedType parameter)
		{
			MethodSignature signature = MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void, [parameter.Signature]);
			MethodDefinition method = new(".ctor", constructor.Definition.Attributes, signature);
			game.Unit.Definition!.Methods.Add(method);
			return game.Model.GetManagedMethod(method);
		}
	}

	private Term? CallBase(TermFactory terms, EffectRecorder recorder)
	{
		return recorder.Call(0, baseConstructor, [terms.Argument(0, game.Unit)]);
	}

	private void Store(TermFactory terms, EffectRecorder recorder)
	{
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, game.Unit), health), game.Int32, terms.Constant(5, 32));
	}

	private CheckResult Check(Action<TermFactory, EffectRecorder> lift, ImmutableArray<CilInstruction> code)
	{
		return Check(ProofSamples.OneBlock(constructor, (t, r) =>
			{
				lift(t, r);
				return null;
			}, code));
	}

	private CheckResult Check(ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		return checker.Check(sample.Lift(terms), sample.Generate(terms));
	}
}
