using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Calls whose place the code of the callee has taken.
/// </summary>
internal class InlinedCallTests
{
	private const MethodAttributes Public = MethodAttributes.Public;
	private const MethodAttributes PublicStatic = MethodAttributes.Public | MethodAttributes.Static;
	private const FieldAttributes PrivateStatic = FieldAttributes.Private | FieldAttributes.Static;

	private readonly EmissionFixture fixture = new();
	private readonly ManagedType bank;
	private readonly ManagedField gold;
	private readonly ManagedField silver;

	/// <summary>
	/// <c>public class Bank { private int gold; private int silver; }</c>
	/// </summary>
	public InlinedCallTests()
	{
		TypeDefinition definition = fixture.AddType("Bank", Game.Scripts.CorLibTypeFactory.Object.Type);
		bank = Game.Model.GetManagedType(definition);
		gold = fixture.AddField(definition, "gold", Game.Int32, FieldAttributes.Private);
		silver = fixture.AddField(definition, "silver", Game.Int32, FieldAttributes.Private);
	}

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task AValueOfAPrivateFieldComesFromAMethod()
	{
		DefineGetGold();
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return t.Add(Load(r, t, Bank(t), gold), t.Constant(1, 32));
		});

		await Assert.That(source).IsEqualTo("return P_0.GetGold() + 1;");
	}

	[Test]
	public async Task ACalculationIsRecognizedWithItsArguments()
	{
		fixture.Define(bank, "GetTotal", Public, Game.Int32, [Game.Int32], (t, r) =>
			t.Add(Load(r, t, t.Argument(0, bank), gold), t.Multiply(Load(r, t, t.Argument(0, bank), silver), t.Argument(1, Game.Int32))));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return t.Add(Load(r, t, Bank(t), gold), t.Multiply(Load(r, t, Bank(t), silver), Load(r, t, t.Argument(0, Game.Unit), Game.FindField("Unit", "health"))));
		});

		await Assert.That(source).IsEqualTo("return P_0.GetTotal(health);");
	}

	[Test]
	public async Task AMethodThatWritesTakesThePlaceOfItsStores()
	{
		DefineSpend();
		string source = fixture.Print(fixture.AddMethod("Run", null, bank), (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, Game.Unit), Game.FindField("Unit", "health")), Game.Int32, t.Constant(1, 32));
			r.CheckNotNull(0, Bank(t));
			r.Store(0, t.FieldAddress(Bank(t), gold), Game.Int32, t.Subtract(Load(r, t, Bank(t), gold), t.Constant(5, 32)));
			r.Store(0, t.FieldAddress(Bank(t), silver), Game.Int32, t.Constant(0, 32));
			return null;
		});

		await Assert.That(source).IsEqualTo("health = 1;\nP_0.Spend(5);");
	}

	/// <summary>
	/// <c>bank.Clear(); bank.Open();</c>, where the compiler knows that <c>Clear</c> does not change the field with the bank. So it reads the
	/// field and checks the bank only once.
	/// </summary>
	[Test]
	public async Task AnObjectIsStillCheckedBehindACall()
	{
		ManagedField field = fixture.AddField(Game.Unit.Definition!, "bank", bank);
		fixture.Define(bank, "Clear", Public, null, [], (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, bank), gold), Game.Int32, t.Constant(0, 32));
			return null;
		});
		ManagedMethod open = fixture.AddMethod(bank.Definition!, "Open", Public, null);
		string source = fixture.Print(fixture.AddMethod("Run", null), (t, r) =>
		{
			Term own = Load(r, t, t.Argument(0, Game.Unit), field);
			r.CheckNotNull(0, own);
			r.Store(0, t.FieldAddress(own, gold), Game.Int32, t.Constant(0, 32));
			r.Call(0, open, [own]);
			return null;
		});

		await Assert.That(source).IsEqualTo("bank.Clear();\nbank.Open();");
	}

	/// <summary>
	/// C# computes a value before it looks at the index with which it stores it, but behind the check of an element that comes first.
	/// </summary>
	[Test]
	public async Task AValueForAnElementComesBeforeTheCheckOfTheIndex()
	{
		DefineGetGold();
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		string stored = fixture.Print(fixture.AddMethod("Store", null, bank, numbers), (t, r) =>
		{
			(Term array, Term index) = Check(t, r);
			r.Store(0, t.ElementAddress(array, index, Game.Int32), Game.Int32, Load(r, t, Bank(t), gold));
			return null;
		});
		string added = fixture.Print(fixture.AddMethod("Add", Game.Int32, bank, numbers), (t, r) =>
		{
			(Term array, Term index) = Check(t, r);
			return t.Subtract(r.Load(t.ElementAddress(array, index, Game.Int32), Game.Int32), Load(r, t, Bank(t), gold));
		});

		using (Assert.Multiple())
		{
			await Assert.That(stored).IsEqualTo("P_0.GetGold();\nP_1[1] = P_0.GetGold();");
			await Assert.That(added).IsEqualTo("P_0.GetGold();\nreturn P_1[1] - P_0.GetGold();");
		}

		(Term Array, Term Index) Check(TermFactory t, EffectRecorder r)
		{
			Term array = t.Argument(2, numbers);
			Term index = t.Constant(1, 32);
			r.CheckNotNull(0, Bank(t));
			r.Call(0, Game.Model.GetManagedMethod(bank, bank.Definition!.Methods.Single(m => m.Name == "GetGold"), []), [Bank(t)]);
			r.CheckNotNull(0, array);
			r.CheckIndex(0, array, index);
			return (array, index);
		}
	}

	/// <summary>
	/// A copy of a structure does not name its fields, so nobody has called the constructor that copies them one by one.
	/// </summary>
	[Test]
	public async Task ACopyOfAStructureIsNoCall()
	{
		TypeDefinition definition = fixture.AddType("Purse", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		ManagedType purse = Game.Model.GetManagedType(definition);
		ManagedField[] coins = [fixture.AddField(definition, "large", Game.Int32, FieldAttributes.Private), fixture.AddField(definition, "small", Game.Int32, FieldAttributes.Private)];
		ManagedField own = fixture.AddField(Game.Unit.Definition!, "purse", purse);
		SampleTypeLayout layout = new(Game.Model);
		fixture.Define(purse, ".ctor", Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, null, [purse], (t, r) =>
		{
			Copy(t, r, t.Argument(0, Game.Model.GetByReferenceType(purse)), i => t.Member(t.Argument(1, purse), i, Game.Int32));
			return null;
		});
		ManagedMethod method = fixture.AddMethod("Run", null, purse, Game.Unit);
		LiftedMethod lifted = EmissionFixture.Lift(method, (t, r) =>
		{
			Term self = t.Argument(0, Game.Unit);
			Term other = t.Argument(2, Game.Unit);
			r.CheckNotNull(0, other);
			Copy(t, r, t.FieldAddress(self, own), i => r.Load(t.FieldAddress(t.FieldAddress(other, own), coins[i]), Game.Int32));
			r.Call(0, Game.FindMethod("Unit", "Attack"), [self, other]);
			Copy(t, r, t.FieldAddress(other, own), i => t.Member(t.Argument(1, purse), i, Game.Int32));
			return null;
		}, null, layout);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("purse = P_1.purse;\nAttack(P_1);\nP_1.purse = P_0;");

		void Copy(TermFactory t, EffectRecorder r, Term target, Func<int, Term> read)
		{
			Term[] values = [.. Enumerable.Range(0, coins.Length).Select(read)];
			for (int i = 0; i < coins.Length; i++)
			{
				r.Store(0, t.FieldAddress(target, coins[i]), Game.Int32, values[i]);
			}
		}
	}

	/// <summary>
	/// <c>public struct Purse { public static readonly Purse Empty = ..; private int coins; public void Clear() { coins = 0; } }</c>, where
	/// <c>purse = default;</c> would not run the static constructor.
	/// </summary>
	[Test]
	public async Task AStructureIsClearedByItsMethodIfTheStaticConstructorRuns()
	{
		TypeDefinition definition = fixture.AddType("Purse", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		fixture.AddMethod(definition, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
		ManagedType purse = Game.Model.GetManagedType(definition);
		ManagedField coins = fixture.AddField(definition, "coins", Game.Int32, FieldAttributes.Private);
		ManagedField own = fixture.AddField(Game.Unit.Definition!, "purse", purse);
		SampleTypeLayout layout = new(Game.Model);
		fixture.Define(purse, "Clear", Public, null, [], (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, Game.Model.GetByReferenceType(purse)), coins), Game.Int32, t.Constant(0, 32));
			return null;
		});
		ManagedMethod method = fixture.AddMethod("Run", null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(Lift(true))).IsEqualTo("purse.Clear();");
			await Assert.That(fixture.Print(Lift(false))).IsEqualTo("purse = default;");
		}

		LiftedMethod Lift(bool isInitialized)
		{
			return EmissionFixture.Lift(method, (t, r) =>
			{
				if (isInitialized)
				{
					r.InitializeClass(0, purse);
				}
				r.Store(0, t.FieldAddress(t.FieldAddress(t.Argument(0, Game.Unit), own), coins), Game.Int32, t.Constant(0, 32));
				return null;
			}, null, layout);
		}
	}

	/// <summary>
	/// <c>Spend(GetPurse().GetCoins());</c>, where IL needs a local for the purse to call its method.
	/// </summary>
	[Test]
	public async Task AMethodOfAReturnedStructureIsCalledInsideOfAStatement()
	{
		TypeDefinition definition = fixture.AddType("Purse", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		ManagedType purse = Game.Model.GetManagedType(definition);
		ManagedField coins = fixture.AddField(definition, "coins", Game.Int32, FieldAttributes.Private);
		fixture.AddField(definition, "notes", Game.Int32, FieldAttributes.Private);
		SampleTypeLayout layout = new(Game.Model);
		ManagedMethod getCoins = fixture.AddMethod(definition, "GetCoins", Public, Game.Int32);
		fixture.Meanings[getCoins] = new CalleeMeaning(EmissionFixture.Lift(getCoins, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getCoins.ArgumentTypes[0]), coins), Game.Int32), null, layout));
		ManagedMethod getPurse = fixture.AddMethod("GetPurse", purse);
		ManagedMethod spend = fixture.AddMethod("Spend", null, Game.Int32);
		LiftedMethod lifted = EmissionFixture.Lift(fixture.AddMethod("Run", null), (t, r) =>
		{
			Term self = t.Argument(0, Game.Unit);
			Term own = r.Call(0, getPurse, [self])!;
			r.Call(0, spend, [self, t.Add(t.Member(own, 0, Game.Int32), t.Constant(1, 32))]);
			return null;
		}, null, layout);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("Spend(GetPurse().GetCoins() + 1);");
	}

	/// <summary>
	/// <c>bool IsEmpty() => gold == 0;</c> and <c>bool HasGold() => gold != 0;</c>, of which the source uses the one without a negation.
	/// </summary>
	[Test]
	public async Task AComparisonIsPreferredToItsOpposite()
	{
		fixture.Define(bank, "IsEmpty", Public, Game.Boolean, [], (t, r) => t.ZeroExtend(IsZero(t, r, t.Argument(0, bank)), 8));
		fixture.Define(bank, "HasGold", Public, Game.Boolean, [], (t, r) => t.ZeroExtend(t.Not(IsZero(t, r, t.Argument(0, bank))), 8));
		string isEmpty = Print("RunEmpty", (t, r) => IsZero(t, r, Bank(t)));
		string hasGold = Print("RunFull", (t, r) => t.Not(IsZero(t, r, Bank(t))));

		using (Assert.Multiple())
		{
			await Assert.That(isEmpty).IsEqualTo("return P_0.IsEmpty();");
			await Assert.That(hasGold).IsEqualTo("return P_0.HasGold();");
		}

		string Print(string name, Func<TermFactory, EffectRecorder, Term> compute)
		{
			return fixture.Print(fixture.AddMethod(name, Game.Boolean, bank), (t, r) =>
			{
				r.CheckNotNull(0, Bank(t));
				return t.ZeroExtend(compute(t, r), 8);
			});
		}

		Term IsZero(TermFactory terms, EffectRecorder recorder, Term self)
		{
			return terms.Equal(Load(recorder, terms, self, gold), terms.Constant(0, 32));
		}
	}

	/// <summary>
	/// The result of a call behind the other code has another number, and the fields are read again.
	/// </summary>
	[Test]
	public async Task CodeBehindTheCallStaysTheSame()
	{
		DefineGetGold();
		DefineSpend();
		ManagedMethod getHealth = Game.FindMethod("Unit", "GetHealth");
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			Term self = t.Argument(0, Game.Unit);
			Term before = r.Call(0, getHealth, [self])!;
			r.CheckNotNull(0, Bank(t));
			r.Store(0, t.FieldAddress(Bank(t), gold), Game.Int32, t.Subtract(Load(r, t, Bank(t), gold), before));
			r.Store(0, t.FieldAddress(Bank(t), silver), Game.Int32, t.Constant(0, 32));
			Term after = r.Call(0, getHealth, [self])!;
			return t.Add(after, Load(r, t, Bank(t), gold));
		});

		await Assert.That(source).IsEqualTo("P_0.Spend(GetHealth());\nreturn GetHealth() + P_0.GetGold();");
	}

	/// <summary>
	/// <c>private static int limit; public static int Limit => limit;</c> of a class with a static constructor.
	/// </summary>
	[Test]
	public async Task AStaticPropertyExplainsTheInitializationOfItsClass()
	{
		TypeDefinition registry = Game.Registry.Definition!;
		ManagedField limit = fixture.AddField(registry, "limit", Game.Int32, PrivateStatic);
		fixture.Define(Game.Registry, "GetLimit", PublicStatic, Game.Int32, [], (t, r) => r.Load(t.FieldAddress(null, limit), Game.Int32));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return r.Load(t.FieldAddress(null, limit), Game.Int32);
		});

		await Assert.That(source).IsEqualTo("return Registry.GetLimit();");
	}

	/// <summary>
	/// The machine code checks the object before it reads the value, but C# computes the arguments of a call before it checks the object.
	/// </summary>
	[Test]
	public async Task AnArgumentIsComputedBeforeTheCheckOfTheObject()
	{
		ManagedField limit = fixture.AddField(bank.Definition!, "limit", Game.Int32, PrivateStatic);
		fixture.Define(bank, "GetLimit", PublicStatic, Game.Int32, [], (t, r) => r.Load(t.FieldAddress(null, limit), Game.Int32));
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (t, r) =>
		{
			Term other = t.Argument(1, Game.Unit);
			r.CheckNotNull(0, other);
			r.Call(0, Game.FindMethod("Unit", "SetHealth"), [other, r.Load(t.FieldAddress(null, limit), Game.Int32)]);
			return null;
		});

		await Assert.That(source).IsEqualTo("P_0.SetHealth(Bank.GetLimit());");
	}

	/// <summary>
	/// The static method uses nothing of its class, but calling it runs the static constructor.
	/// </summary>
	[Test]
	public async Task AnInitializationWithoutAReasonComesFromAStaticMethod()
	{
		ManagedField health = Game.FindField("Unit", "health");
		fixture.Define(Game.Registry, "Cure", PublicStatic, null, [Game.Unit], (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(0, Game.Unit));
			r.Store(0, t.FieldAddress(t.Argument(0, Game.Unit), health), Game.Int32, t.Constant(100, 32));
			return null;
		});
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			r.CheckNotNull(0, t.Argument(1, Game.Unit));
			r.Store(0, t.FieldAddress(t.Argument(1, Game.Unit), health), Game.Int32, t.Constant(100, 32));
			return null;
		});

		await Assert.That(source).IsEqualTo("Registry.Cure(P_0);");
	}

	/// <summary>
	/// A static constructor that seems to initialize its own class cannot be explained by a call, and looking for one has to end.
	/// </summary>
	[Test]
	public async Task TheClassOfARunningStaticConstructorIsNotInitializedByACall()
	{
		MethodAttributes special = PublicStatic | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		ManagedMethod staticConstructor = fixture.AddMethod(bank.Definition!, ".cctor", special, null);
		bank.Definition!.IsBeforeFieldInit = true;
		ManagedField total = fixture.AddField(bank.Definition!, "total", Game.Int32, FieldAttributes.Public | FieldAttributes.Static);
		ManagedType owner = staticConstructor.Owner;
		fixture.Define(owner, "Keep", PublicStatic, Game.Int32, [Game.Int32], (t, r) => t.Argument(0, Game.Int32));

		StubReason? reason = fixture.FindReason(staticConstructor, (t, r) =>
		{
			r.InitializeClass(0, owner);
			r.Store(0, t.FieldAddress(null, total), Game.Int32, t.Constant(5, 32));
			return null;
		});

		await Assert.That(reason).IsEqualTo(StubReason.ClassInitializationWithoutSource);
	}

	[Test]
	public async Task ABoolCanBeUsedAsItsOpposite()
	{
		fixture.Define(bank, "IsEmpty", Public, Game.Boolean, [], (t, r) => t.ZeroExtend(t.Equal(Load(r, t, t.Argument(0, bank), gold), t.Constant(0, 32)), 8));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Boolean, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return t.ZeroExtend(t.Not(t.Equal(Load(r, t, Bank(t), gold), t.Constant(0, 32))), 8);
		});

		await Assert.That(source).IsEqualTo("return !P_0.IsEmpty();");
	}

	/// <summary>
	/// Two methods with the same code: nothing tells which one the source has called.
	/// </summary>
	[Test]
	public async Task TwoMethodsThatDoTheSameAreAmbiguous()
	{
		DefineGetGold();
		fixture.Define(bank, "GetMoney", Public, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), gold));

		await Assert.That(FindReasonToReadGold()).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// Two properties that return the same field have the same value, so it does not matter which one is read.
	/// </summary>
	[Test]
	[Arguments("gold", "return P_0.Gold;")]
	[Arguments("silver", "return P_0.Gold;")]
	public async Task TwoPropertiesWithTheSameValueAreAsGoodAsOne(string other, string expected)
	{
		AddProperty("Gold", gold);
		AddProperty("Money", other == "gold" ? gold : silver);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return Load(r, t, Bank(t), gold);
		});

		await Assert.That(source).IsEqualTo(expected);

		void AddProperty(string name, ManagedField field)
		{
			ManagedMethod getter = fixture.Define(bank, $"get_{name}", Public | MethodAttributes.SpecialName, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), field));
			PropertyDefinition property = new(name, PropertyAttributes.None, PropertySignature.CreateInstance(getter.Definition.Signature!.ReturnType));
			property.Semantics.Add(new MethodSemantics(getter.Definition, MethodSemanticsAttributes.Getter));
			bank.Definition!.Properties.Add(property);
		}
	}

	/// <summary>
	/// <c>[Obsolete("Use Gold.", true)] public int Money { set; }</c> is declared first and does the same as <c>Gold</c>. Compilers warn about an
	/// obsolete property, or they refuse it.
	/// </summary>
	[Test]
	public async Task AnObsoletePropertyIsTheLastChoice()
	{
		ManagedMethod money = AddSetter("Money");
		MarkAsObsolete(money, false);
		string alone = PrintStore("RunAlone");
		ManagedMethod gold = AddSetter("Gold");
		string withWarning = PrintStore("RunWithWarning");
		fixture.Meanings.Remove(gold);
		money.Definition.DeclaringType!.Properties[0].CustomAttributes.Clear();
		MarkAsObsolete(money, true);
		StubReason? refused = fixture.FindReason(fixture.AddMethod("Run", null, bank), Store);

		using (Assert.Multiple())
		{
			await Assert.That(alone).IsEqualTo("P_0.Money = 5;");
			await Assert.That(withWarning).IsEqualTo("P_0.Gold = 5;");
			await Assert.That(refused).IsEqualTo(StubReason.InaccessibleMember).Because("the source would not compile");
		}

		string PrintStore(string name)
		{
			return fixture.Print(fixture.AddMethod(name, null, bank), Store);
		}

		Term? Store(TermFactory t, EffectRecorder r)
		{
			r.CheckNotNull(0, Bank(t));
			r.Store(0, t.FieldAddress(Bank(t), this.gold), Game.Int32, t.Constant(5, 32));
			return null;
		}

		ManagedMethod AddSetter(string name)
		{
			ManagedMethod setter = fixture.Define(bank, $"set_{name}", Public | MethodAttributes.SpecialName, null, [Game.Int32], (t, r) =>
			{
				r.Store(0, t.FieldAddress(t.Argument(0, bank), this.gold), Game.Int32, t.Argument(1, Game.Int32));
				return null;
			});
			PropertyDefinition property = new(name, PropertyAttributes.None, PropertySignature.CreateInstance(Game.Int32.Signature));
			property.Semantics.Add(new MethodSemantics(setter.Definition, MethodSemanticsAttributes.Setter));
			bank.Definition!.Properties.Add(property);
			return setter;
		}
	}

	private void MarkAsObsolete(ManagedMethod accessor, bool isError)
	{
		CorLibTypeFactory types = Game.Scripts.CorLibTypeFactory;
		TypeReference attribute = new(Game.Scripts, types.CorLibScope, "System", "ObsoleteAttribute");
		MemberReference constructor = new(attribute, ".ctor", MethodSignature.CreateInstance(types.Void, [types.String, types.Boolean]));
		CustomAttributeSignature arguments = new([new CustomAttributeArgument(types.String, "Use Gold."), new CustomAttributeArgument(types.Boolean, isError)]);
		accessor.Definition.DeclaringType!.Properties.First(p => p.SetMethod == accessor.Definition).CustomAttributes.Add(new CustomAttribute(constructor, arguments));
	}

	[Test]
	public async Task AMethodThatTheSourceCannotNameIsNoSolution()
	{
		fixture.Define(bank, "GetGold", MethodAttributes.Private, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), gold));

		await Assert.That(FindReasonToReadGold()).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// Another type could have another method in its place, and the caller does not look at the type.
	/// </summary>
	[Test]
	public async Task AVirtualMethodIsNoSolution()
	{
		fixture.Define(bank, "GetGold", Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), gold));

		await Assert.That(FindReasonToReadGold()).IsEqualTo(StubReason.InaccessibleMember);
	}

	[Test]
	public async Task AMethodThatDoesMoreIsNoSolution()
	{
		fixture.Define(bank, "TakeGold", Public, Game.Int32, [], (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, bank), gold);
			Term value = r.Load(address, Game.Int32);
			r.Store(0, address, Game.Int32, t.Constant(0, 32));
			return value;
		});

		await Assert.That(FindReasonToReadGold()).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// <c>public bool Weigh(Unit unit) { gold = unit.GetHealth(); return gold == 0; }</c> does what the caller does, but the caller needs
	/// the number.
	/// </summary>
	[Test]
	public async Task AMethodThatKeepsAResultForItselfIsNoSolution()
	{
		ManagedMethod getHealth = Game.FindMethod("Unit", "GetHealth");
		fixture.Define(bank, "Weigh", Public, Game.Boolean, [Game.Unit], (t, r) => t.ZeroExtend(t.Equal(Weigh(t, r, t.Argument(0, bank), t.Argument(1, Game.Unit)), t.Constant(0, 32)), 8));
		StubReason? reason = fixture.FindReason(fixture.AddMethod("Run", Game.Int32, bank, Game.Unit), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return Weigh(t, r, Bank(t), t.Argument(2, Game.Unit));
		});

		await Assert.That(reason).IsEqualTo(StubReason.NullCheckWithoutSource);

		Term Weigh(TermFactory t, EffectRecorder r, Term self, Term unit)
		{
			r.CheckNotNull(0, unit);
			Term health = r.Call(0, getHealth, [unit])!;
			r.Store(0, t.FieldAddress(self, gold), Game.Int32, health);
			return health;
		}
	}

	/// <summary>
	/// The object was not checked, so a call on it could throw where the machine code does not.
	/// </summary>
	[Test]
	public async Task AnObjectThatCouldBeNullIsNoObjectOfACall()
	{
		DefineGetGold();
		StubReason? reason = fixture.FindReason(fixture.AddMethod("Run", Game.Int32, bank), (t, r) => Load(r, t, Bank(t), gold));

		await Assert.That(reason).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// The checker finds out by itself what a method does. The generator can only say where to look.
	/// </summary>
	[Test]
	public async Task AWrongCallIsRefused()
	{
		MethodDefinition get = DefineGetGold().Definition;
		MethodDefinition spend = DefineSpend().Definition;
		MethodDefinition getSilver = fixture.Define(bank, "GetSilver", Public, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), silver)).Definition;
		MethodDefinition waste = fixture.Define(bank, "Waste", Public, null, [Game.Int32], (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, bank), gold);
			r.Store(0, t.FieldAddress(t.Argument(0, bank), silver), Game.Int32, t.Constant(0, 32));
			r.Store(0, address, Game.Int32, t.Subtract(r.Load(address, Game.Int32), t.Argument(1, Game.Int32)));
			return null;
		}).Definition;
		MethodDefinition unknown = fixture.AddMethod(bank.Definition!, "Unknown", Public, null, Game.Int32).Definition;
		MethodDefinition replaced = fixture.Define(bank, "Replaced", Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, null, [Game.Int32], SpendGold).Definition;
		MethodDefinition hidden = fixture.Define(bank, "Hidden", MethodAttributes.Private, null, [Game.Int32], SpendGold).Definition;
		LiftedMethod method = EmissionFixture.Lift(fixture.AddMethod("Run", Game.Int32, bank, Game.Int32), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			Term before = Load(r, t, Bank(t), gold);
			r.Store(0, t.FieldAddress(Bank(t), gold), Game.Int32, t.Subtract(before, t.Argument(2, Game.Int32)));
			r.Store(0, t.FieldAddress(Bank(t), silver), Game.Int32, t.Constant(0, 32));
			return before;
		});

		using (Assert.Multiple())
		{
			await Assert.That(Check([1, 4], get, spend)).IsEqualTo(ProofObligation.None);
			await Assert.That(Check([1], get, spend)).IsEqualTo(ProofObligation.SameEffects).Because("a call that is not claimed stays a call");
			await Assert.That(Check([4], get, spend)).IsEqualTo(ProofObligation.SameEffects).Because("a call that is not claimed stays a call");
			await Assert.That(Check([1, 4], getSilver, spend)).IsNotEqualTo(ProofObligation.None).Because("it returns the other field");
			await Assert.That(Check([1, 4], get, waste)).IsEqualTo(ProofObligation.SameEffects).Because("it writes the fields the other way round");
			await Assert.That(Check([1, 4], get, unknown)).IsEqualTo(ProofObligation.SameEffects).Because("nobody knows what it does");
			await Assert.That(Check([1, 4], get, replaced)).IsEqualTo(ProofObligation.SameEffects).Because("the object can have another method in its place");
			await Assert.That(Check([1, 4], get, hidden)).IsEqualTo(ProofObligation.AccessibleMembers).Because("C# cannot name it here");
			await Assert.That(CheckCode([1, 3], Ldarg1(), new(CilOpCodes.Callvirt, get), Ldarg1(), new(CilOpCodes.Callvirt, get), new(CilOpCodes.Pop), new(CilOpCodes.Ret))).IsNotEqualTo(ProofObligation.None).Because("nothing is written");
			await Assert.That(CheckCode([3, 5], Ldarg1(), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Nop), new(CilOpCodes.Callvirt, spend), Ldarg1(), new(CilOpCodes.Callvirt, get), new(CilOpCodes.Ret))).IsNotEqualTo(ProofObligation.None).Because("the value is read too late");
			await Assert.That(CheckCode([1, 4, 7], Ldarg1(), new(CilOpCodes.Callvirt, get), Ldarg1(), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Callvirt, spend), Ldarg1(), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Callvirt, spend), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("it is called twice");
			await Assert.That(CheckCode([1, 4], Ldarg1(), new(CilOpCodes.Callvirt, get), Ldarg1(), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Callvirt, spend), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("it is another number");
		}

		ProofObligation Check(int[] inlined, MethodDefinition getter, MethodDefinition writer)
		{
			return CheckCode(inlined, Ldarg1(), new(CilOpCodes.Callvirt, getter), Ldarg1(), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Callvirt, writer), new(CilOpCodes.Ret));
		}

		ProofObligation CheckCode(int[] inlined, params CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.Instructions.AddRange(code);
			return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [.. inlined]))).Obligation;
		}

		static CilInstruction Ldarg1()
		{
			return new CilInstruction(CilOpCodes.Ldarg_1);
		}
	}

	/// <summary>
	/// A call of a static method initializes its class, but the code of the method alone does not.
	/// </summary>
	[Test]
	public async Task AMissingInitializationIsNoticed()
	{
		ManagedField limit = fixture.AddField(Game.Registry.Definition!, "limit", Game.Int32, PrivateStatic);
		MethodDefinition get = fixture.Define(Game.Registry, "GetLimit", PublicStatic, Game.Int32, [], (t, r) => r.Load(t.FieldAddress(null, limit), Game.Int32)).Definition;
		CilMethodBody body = new();
		body.Instructions.Add(CilOpCodes.Call, get);
		body.Instructions.Add(CilOpCodes.Ret);
		GeneratedBody generated = new(body, new Witness([new CutPoint(0, 0, [])], [], [], [0]));
		LiftedMethod with = EmissionFixture.Lift(fixture.AddMethod("With", Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return r.Load(t.FieldAddress(null, limit), Game.Int32);
		});
		LiftedMethod without = EmissionFixture.Lift(fixture.AddMethod("Without", Game.Int32), (t, r) => r.Load(t.FieldAddress(null, limit), Game.Int32));

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(with, generated).Obligation).IsEqualTo(ProofObligation.None);
			await Assert.That(fixture.Check(without, generated).Obligation).IsEqualTo(ProofObligation.SameEffects);
		}
	}

	/// <summary>
	/// <c>public Bank(int gold) { this.gold = gold; silver = 3; }</c>
	/// </summary>
	[Test]
	public async Task ANewObjectGetsItsConstructorBack()
	{
		DefineConstructor();
		string source = fixture.Print(fixture.AddMethod("Run", bank), (t, r) =>
		{
			Term created = r.Allocate(0, bank);
			Construct(t, r, created, Load(r, t, t.Argument(0, Game.Unit), Game.FindField("Unit", "health")), true);
			return created;
		});

		await Assert.That(source).IsEqualTo("return new Bank(health);");
	}

	/// <summary>
	/// The native compiler has also removed the call of the constructor of <see cref="object"/>, which does nothing.
	/// </summary>
	[Test]
	public async Task ACallInTheConstructorCanBeCopiedToo()
	{
		DefineConstructor();
		fixture.Meanings[Game.ObjectConstructor] = new CalleeMeaning(EmissionFixture.Lift(Game.ObjectConstructor, (t, r) => null));
		string source = fixture.Print(fixture.AddMethod("Run", bank), (t, r) =>
		{
			Term created = r.Allocate(0, bank);
			Construct(t, r, created, t.Constant(7, 32), false);
			return created;
		});

		await Assert.That(source).IsEqualTo("return new Bank(7);");
	}

	/// <summary>
	/// <c>class Vault : Bank { public Vault(int size) : base(size + 1) { this.size = size; } }</c>
	/// </summary>
	[Test]
	public async Task AConstructorCallsTheOneOfItsBaseTypeAgain()
	{
		DefineConstructor();
		TypeDefinition vault = fixture.AddType("Vault", bank.Definition!);
		ManagedType type = Game.Model.GetManagedType(vault);
		ManagedField size = fixture.AddField(vault, "size", Game.Int32, FieldAttributes.Private);
		ManagedMethod constructor = fixture.AddMethod(vault, ".ctor", Public, null, Game.Int32);
		LiftedMethod method = EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term self = t.Argument(0, type);
			Construct(t, r, self, t.Add(t.Argument(1, Game.Int32), t.Constant(1, 32)), true);
			r.Store(0, t.FieldAddress(self, size), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		});
		GeneratedBody body = fixture.Generate(method);
		CheckResult result = fixture.Check(method, body);
		new GeneratedBodyImporter().Attach(constructor.Definition, body);

		using (Assert.Multiple())
		{
			await Assert.That(result.IsAccepted).IsTrue().Because($"{result.Obligation} {result.Detail}");
			await Assert.That(fixture.PrintType(type)).Contains(": base(P_0 + 1)\n\t{\n\t\tsize = P_0;\n\t}");
		}
	}

	/// <summary>
	/// <c>class Vault : Bank { }</c>, where both constructors have nothing but the call of the one of <c>Entity</c>.
	/// </summary>
	[Test]
	public async Task AConstructorWithTheCodeOfItsBaseTypeCallsThatOne()
	{
		ManagedMethod entity = Game.FindMethod("Entity", ".ctor");
		TypeDefinition middle = fixture.AddType("Middle", entity.Owner.Definition!);
		ManagedType middleType = Game.Model.GetManagedType(middle);
		fixture.Define(middleType, ".ctor", Public, null, [], (t, r) => r.Call(0, entity, [t.Argument(0, middleType)]));
		TypeDefinition last = fixture.AddType("Last", middle);
		ManagedType lastType = Game.Model.GetManagedType(last);
		ManagedMethod constructor = fixture.Define(lastType, ".ctor", Public, null, [], (t, r) => r.Call(0, entity, [t.Argument(0, lastType)]));
		LiftedMethod method = EmissionFixture.Lift(constructor, (t, r) => r.Call(0, entity, [t.Argument(0, lastType)]));
		GeneratedBody body = fixture.Generate(method);

		using (Assert.Multiple())
		{
			await Assert.That(body.Body.Instructions[1].Operand).IsEqualTo(middle.Methods.Single());
			await Assert.That(fixture.Check(method, body).IsAccepted).IsTrue();
		}
	}

	/// <summary>
	/// Without the constructor, the source could not create the object like this.
	/// </summary>
	[Test]
	public async Task AnObjectWithAnotherContentHasNoConstructor()
	{
		DefineConstructor();
		StubReason? reason = fixture.FindReason(fixture.AddMethod("Run", bank), (t, r) =>
		{
			Term created = r.Allocate(0, bank);
			r.Call(0, Game.ObjectConstructor, [created]);
			r.Store(0, t.FieldAddress(created, silver), Game.Int32, t.Constant(4, 32));
			return created;
		});

		await Assert.That(reason).IsEqualTo(StubReason.NotExpressible);
	}

	[Test]
	public async Task AWrongConstructorIsRefused()
	{
		MethodDefinition constructor = DefineConstructor().Definition;
		MethodDefinition other = fixture.Define(bank, ".ctor", Public, null, [Game.Int32, Game.Int32], (t, r) =>
		{
			r.Call(0, Game.ObjectConstructor, [t.Argument(0, bank)]);
			r.Store(0, t.FieldAddress(t.Argument(0, bank), gold), Game.Int32, t.Argument(2, Game.Int32));
			r.Store(0, t.FieldAddress(t.Argument(0, bank), silver), Game.Int32, t.Constant(3, 32));
			return null;
		}).Definition;
		MethodDefinition empty = fixture.Define(bank, ".ctor", Public, null, [], (t, r) =>
		{
			r.Call(0, Game.ObjectConstructor, [t.Argument(0, bank)]);
			return null;
		}).Definition;
		LiftedMethod method = EmissionFixture.Lift(fixture.AddMethod("Run", bank, Game.Int32), (t, r) =>
		{
			Term created = r.Allocate(0, bank);
			Construct(t, r, created, t.Argument(1, Game.Int32), true);
			return created;
		});

		using (Assert.Multiple())
		{
			await Assert.That(Check([1], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.None);
			await Assert.That(Check([2], new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Newobj, other), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.None);
			await Assert.That(Check([2], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Newobj, other), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("the arguments are exchanged");
			await Assert.That(Check([0], new(CilOpCodes.Newobj, empty), new(CilOpCodes.Ret))).IsNotEqualTo(ProofObligation.None).Because("nothing is written to the fields");
			await Assert.That(Check([], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("the machine code has no such call");
			await Assert.That(Check([1, 3], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Pop), new(CilOpCodes.Ret))).IsNotEqualTo(ProofObligation.None).Because("there is only one object");
		}

		ProofObligation Check(int[] inlined, params CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.Instructions.AddRange(code);
			return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [.. inlined]))).Obligation;
		}
	}

	/// <summary>
	/// <c>private static readonly Point origin; public static Point GetOrigin() => origin;</c>, of which the caller uses all or one part.
	/// </summary>
	[Test]
	public async Task APartOfAStructureComesFromTheMethodThatReturnsIt()
	{
		ManagedField origin = fixture.AddField(bank.Definition!, "origin", Game.Point, PrivateStatic);
		ManagedField x = Game.FindField("Point", "X");
		ManagedField y = Game.FindField("Point", "Y");
		ManagedField position = Game.FindField("Unit", "position");
		SampleTypeLayout layout = new(Game.Model);
		ManagedMethod get = fixture.AddMethod(bank.Definition!, "GetOrigin", PublicStatic, Game.Point);
		fixture.Meanings[get] = new CalleeMeaning(EmissionFixture.Lift(get, (t, r) => t.Aggregate(Game.Point, [LoadOrigin(t, r, x), LoadOrigin(t, r, y)]), null, layout));
		string whole = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Reset", null), (t, r) =>
		{
			Term target = t.FieldAddress(t.Argument(0, Game.Unit), position);
			r.Store(0, t.FieldAddress(target, x), Game.Int32, LoadOrigin(t, r, x));
			r.Store(0, t.FieldAddress(target, y), Game.Int32, LoadOrigin(t, r, y));
			return null;
		}, null, layout));
		string part = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("GetHeight", Game.Int32), (t, r) => t.Add(LoadOrigin(t, r, y), t.Constant(2, 32)), null, layout));

		using (Assert.Multiple())
		{
			await Assert.That(whole).IsEqualTo("position = Bank.GetOrigin();");
			await Assert.That(part).IsEqualTo("return Bank.GetOrigin().Y + 2;");
		}

		Term LoadOrigin(TermFactory terms, EffectRecorder recorder, ManagedField field)
		{
			return recorder.Load(terms.FieldAddress(terms.FieldAddress(null, origin), field), field.Type);
		}
	}

	/// <summary>
	/// The constructor of an abstract class is protected as a rule.
	/// </summary>
	[Test]
	public async Task AProtectedConstructorIsCalledForTheOwnObject()
	{
		DefineConstructor().Definition.Attributes = MethodAttributes.Family | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		TypeDefinition vault = fixture.AddType("Vault", bank.Definition!);
		ManagedType type = Game.Model.GetManagedType(vault);
		StubReason? derived = fixture.FindReason(fixture.AddMethod(vault, ".ctor", Public, null), (t, r) =>
		{
			Construct(t, r, t.Argument(0, type), t.Constant(1, 32), true);
			return null;
		});
		StubReason? other = fixture.FindReason(fixture.AddMethod("Run", bank), (t, r) =>
		{
			Term created = r.Allocate(0, bank);
			Construct(t, r, created, t.Constant(1, 32), true);
			return created;
		});

		using (Assert.Multiple())
		{
			await Assert.That(derived).IsNull();
			await Assert.That(other).IsEqualTo(StubReason.NotExpressible).Because("only derived types can use it");
		}
	}

	/// <summary>
	/// <c>private static extern int Weigh(Point point, float scale); public static int Weigh(Point point) => Weigh(point, 2);</c>
	/// </summary>
	[Test]
	public async Task AStructureIsPutTogetherFromItsParts()
	{
		SampleTypeLayout layout = new(Game.Model);
		ManagedField health = Game.FindField("Unit", "health");
		ManagedMethod hidden = fixture.AddMethod(bank.Definition!, "Weigh", MethodAttributes.Private | MethodAttributes.Static, Game.Int32, Game.Point, Game.Int32);
		ManagedMethod weigh = fixture.AddMethod(bank.Definition!, "Weigh", PublicStatic, Game.Int32, Game.Point);
		fixture.Meanings[weigh] = new CalleeMeaning(EmissionFixture.Lift(weigh, (t, r) =>
		{
			Term point = t.Argument(0, Game.Point);
			return r.Call(0, hidden, [t.Aggregate(Game.Point, [t.Add(t.Member(point, 0, Game.Int32), t.Constant(1, 32)), t.Member(point, 1, Game.Int32)]), t.Constant(2, 32)]);
		}, null, layout));
		string source = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Run", Game.Int32, Game.Int32), (t, r) =>
		{
			Term amount = Load(r, t, t.Argument(0, Game.Unit), health);
			return r.Call(0, hidden, [t.Aggregate(Game.Point, [t.Constant(1, 32), amount]), t.Constant(2, 32)]);
		}, null, layout));

		await Assert.That(source).IsEqualTo("return Bank.Weigh(new Point\n{\nY = health\n});");
	}

	/// <summary>
	/// <c>public static int Larger(int a, int b) => a &lt; b ? b : a;</c> of a class with a static constructor.
	/// </summary>
	[Test]
	public async Task ACalculationExplainsAnInitialization()
	{
		fixture.Define(Game.Registry, "Larger", PublicStatic, Game.Int32, [Game.Int32, Game.Int32], (t, r) => Larger(t, t.Argument(0, Game.Int32), t.Argument(1, Game.Int32)));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Int32), (t, r) =>
		{
			Term health = Load(r, t, t.Argument(0, Game.Unit), Game.FindField("Unit", "health"));
			r.InitializeClass(0, Game.Registry);
			return t.Add(Larger(t, t.Argument(1, Game.Int32), health), t.Constant(1, 32));
		});
		StubReason? late = fixture.FindReason(fixture.AddMethod("RunLate", Game.Int32, Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return Larger(t, t.Argument(1, Game.Int32), Load(r, t, t.Argument(0, Game.Unit), Game.FindField("Unit", "health")));
		});

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("return Registry.Larger(P_0, health) + 1;");
			await Assert.That(late).IsEqualTo(StubReason.ClassInitializationWithoutSource).Because("the arguments of a call are computed before the static constructor runs");
		}

		static Term Larger(TermFactory terms, Term a, Term b)
		{
			return terms.IfThenElse(terms.Less(true, a, b), b, a);
		}
	}

	/// <summary>
	/// Any method could have computed a constant, and doing it again and again does not explain the initialization either.
	/// </summary>
	[Test]
	public async Task AConstantDoesNotExplainAnInitialization()
	{
		fixture.Define(Game.Registry, "Negate", PublicStatic, Game.Int32, [Game.Int32], (t, r) => t.Negate(t.Argument(0, Game.Int32)));
		StubReason? constant = fixture.FindReason(fixture.AddMethod("Run", Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return t.Constant(7, 32);
		});
		StubReason? unrelated = fixture.FindReason(fixture.AddMethod("RunBefore", Game.Int32, Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return r.Call(0, Game.FindMethod("Unit", "GetHealth"), [t.Argument(0, Game.Unit)]);
		});

		StubReason? opposite = fixture.FindReason(fixture.AddMethod("RunOpposite", Game.Int32, Game.Int32, Game.Int32), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			return t.Multiply(t.Argument(1, Game.Int32), t.Argument(2, Game.Int32));
		});

		using (Assert.Multiple())
		{
			await Assert.That(constant).IsEqualTo(StubReason.ClassInitializationWithoutSource);
			await Assert.That(opposite).IsEqualTo(StubReason.ClassInitializationWithoutSource).Because("nobody negates a product twice");
			await Assert.That(unrelated).IsEqualTo(StubReason.ClassInitializationWithoutSource);
		}
	}

	/// <summary>
	/// <c>public int GetArea()</c> of a structure that the caller has as an argument or as a result, not in memory.
	/// </summary>
	[Test]
	public async Task AMethodOfAStructureIsCalledOnALocal()
	{
		TypeDefinition definition = fixture.AddType("Size", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType size = Game.Model.GetManagedType(definition);
		ManagedField width = fixture.AddField(definition, "width", Game.Int32, FieldAttributes.Private);
		ManagedField height = fixture.AddField(definition, "height", Game.Int32, FieldAttributes.Private);
		SampleTypeLayout layout = new(Game.Model);
		ManagedMethod getArea = fixture.AddMethod(definition, "GetArea", Public, Game.Int32);
		fixture.Meanings[getArea] = new CalleeMeaning(EmissionFixture.Lift(getArea, (t, r) =>
		{
			Term self = t.Argument(0, getArea.ArgumentTypes[0]);
			return t.Multiply(r.Load(t.FieldAddress(self, width), Game.Int32), r.Load(t.FieldAddress(self, height), Game.Int32));
		}, null, layout));
		ManagedMethod measure = fixture.AddMethod("Measure", size);
		string argument = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("RunArgument", Game.Int32, size), (t, r) => t.Add(GetArea(t, t.Argument(1, size)), t.Constant(1, 32)), null, layout));
		string result = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("RunResult", Game.Int32), (t, r) => GetArea(t, r.Call(0, measure, [t.Argument(0, Game.Unit)])!), null, layout));

		using (Assert.Multiple())
		{
			await Assert.That(argument).IsEqualTo("return P_0.GetArea() + 1;");
			await Assert.That(result).IsEqualTo("return Measure().GetArea();");
		}

		Term GetArea(TermFactory terms, Term value)
		{
			return terms.Multiply(terms.Member(value, 0, Game.Int32), terms.Member(value, 1, Game.Int32));
		}
	}

	/// <summary>
	/// A structure with one field looks like the field, but a copy of it does not name the field.
	/// </summary>
	[Test]
	public async Task ACopyOfASmallStructureStaysACopy()
	{
		TypeDefinition definition = fixture.AddType("Mask", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType mask = Game.Model.GetManagedType(definition);
		ManagedField bits = fixture.AddField(definition, "bits", Game.Int32, FieldAttributes.Private);
		ManagedField own = fixture.AddField(Game.Unit.Definition!, "mask", mask);
		SampleTypeLayout layout = new(Game.Model);
		ManagedMethod getBits = fixture.AddMethod(definition, "GetBits", Public, Game.Int32);
		fixture.Meanings[getBits] = new CalleeMeaning(EmissionFixture.Lift(getBits, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getBits.ArgumentTypes[0]), bits), Game.Int32), null, layout));
		ManagedMethod create = fixture.AddMethod("CreateMask", mask);
		string source = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Run", null), (t, r) =>
		{
			Term self = t.Argument(0, Game.Unit);
			r.Store(0, t.FieldAddress(t.FieldAddress(self, own), bits), Game.Int32, t.Member(r.Call(0, create, [self])!, 0, Game.Int32));
			return null;
		}, null, layout));

		await Assert.That(source).IsEqualTo("mask = CreateMask();");
	}

	/// <summary>
	/// A method that changes the structure changes the local, which the machine code would have to show.
	/// </summary>
	[Test]
	public async Task AMethodThatChangesItsStructureIsFollowed()
	{
		TypeDefinition definition = fixture.AddType("Size", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType size = Game.Model.GetManagedType(definition);
		ManagedField width = fixture.AddField(definition, "width", Game.Int32, FieldAttributes.Private);
		SampleTypeLayout layout = new(Game.Model);
		MethodDefinition grow = Define("Grow", (t, r, address) =>
		{
			Term value = t.Add(r.Load(address, Game.Int32), t.Constant(1, 32));
			r.Store(0, address, Game.Int32, value);
			return value;
		}).Definition;
		MethodDefinition get = Define("GetWidth", (t, r, address) => r.Load(address, Game.Int32)).Definition;
		LiftedMethod once = EmissionFixture.Lift(fixture.AddMethod("Run", Game.Int32, size), (t, r) => t.Add(t.Member(t.Argument(1, size), 0, Game.Int32), t.Constant(1, 32)), null, layout);
		LiftedMethod twice = EmissionFixture.Lift(fixture.AddMethod("RunTwice", Game.Int32, size), (t, r) => t.Add(t.Member(t.Argument(1, size), 0, Game.Int32), t.Constant(2, 32)), null, layout);

		using (Assert.Multiple())
		{
			await Assert.That(Check(once, [2, 5], [grow, get])).IsEqualTo("None");
			await Assert.That(Check(twice, [2, 5], [grow, grow])).IsEqualTo("None");
			await Assert.That(Check(twice, [2, 5], [grow, get])).IsEqualTo("SameResult");
			await Assert.That(Check(once, [2, 5], [get, get])).IsEqualTo("SameResult");
			await Assert.That(Check(once, [2, 5], [grow, grow])).IsEqualTo("SameResult").Because("the second call sees what the first one has done");
			await Assert.That(Check(once, [5], [grow, get])).IsNotEqualTo("None").Because("the first call stays a call");
			await Assert.That(Check(once, [2], [grow, get])).IsNotEqualTo("None").Because("the second call stays a call");
		}

		ManagedMethod Define(string name, Func<TermFactory, EffectRecorder, Term, Term?> lift)
		{
			ManagedMethod method = fixture.AddMethod(definition, name, Public, Game.Int32);
			fixture.Meanings[method] = new CalleeMeaning(EmissionFixture.Lift(method, (t, r) => lift(t, r, t.FieldAddress(t.Argument(0, method.ArgumentTypes[0]), width)), null, layout));
			return method;
		}

		// <c>Size local = P_0; local.First(); return local.Second();</c>
		string Check(LiftedMethod method, int[] inlined, MethodDefinition[] callees)
		{
			CilMethodBody body = new();
			CilLocalVariable local = new(size.Signature);
			body.LocalVariables.Add(local);
			body.Instructions.Add(CilOpCodes.Ldarg_1);
			body.Instructions.Add(CilOpCodes.Stloc, local);
			body.Instructions.Add(CilOpCodes.Ldloca, local);
			body.Instructions.Add(CilOpCodes.Call, callees[0]);
			body.Instructions.Add(CilOpCodes.Pop);
			body.Instructions.Add(CilOpCodes.Ldloca, local);
			body.Instructions.Add(CilOpCodes.Call, callees[1]);
			body.Instructions.Add(CilOpCodes.Ret);
			try
			{
				return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [.. inlined.Select(i => i + 1)]))).Obligation.ToString();
			}
			catch (StubException exception)
			{
				return exception.Reason.ToString();
			}
		}
	}

	/// <summary>
	/// <c>class Vault : Bank { private int size = 9; public Vault() : base(8) { } public Vault(int size) { } }</c>, where the constructor
	/// of <c>Bank</c> is only its code.
	/// </summary>
	[Test]
	public async Task AConstructorWithoutAnyCallFindsTheOneOfItsBaseType()
	{
		fixture.Define(bank, ".ctor", Public, null, [Game.Int32], (t, r) =>
		{
			Construct(t, r, t.Argument(0, bank), t.Argument(1, Game.Int32), false);
			return null;
		});
		TypeDefinition vault = fixture.AddType("Vault", bank.Definition!);
		ManagedType type = Game.Model.GetManagedType(vault);
		LiftedMethod method = EmissionFixture.Lift(fixture.AddMethod(vault, ".ctor", Public, null), (t, r) =>
		{
			Construct(t, r, t.Argument(0, type), t.Constant(8, 32), false);
			return null;
		});
		GeneratedBody body = fixture.Generate(method);
		CheckResult result = fixture.Check(method, body);
		new GeneratedBodyImporter().Attach(method.Method.Definition, body);

		using (Assert.Multiple())
		{
			await Assert.That(result.IsAccepted).IsTrue().Because($"{result.Obligation} {result.Detail}");
			await Assert.That(fixture.PrintType(type)).Contains("public Vault()\n\t\t: base(8)\n\t{\n\t}");
		}
	}

	/// <summary>
	/// <c>if (bank.GetOwner().health != 5) { bank.GetOwner().health = 5; }</c>, where the machine code checks the owner only once because
	/// nothing can have changed the private field behind the method in between.
	/// </summary>
	[Test]
	public async Task ACheckBeforeABranchIsAboutTheNextCallToo()
	{
		ManagedField owner = fixture.AddField(bank.Definition!, "owner", Game.Unit, FieldAttributes.Private);
		ManagedField health = Game.FindField("Unit", "health");
		fixture.Define(bank, "GetOwner", Public, Game.Unit, [], (t, r) => Load(r, t, t.Argument(0, bank), owner));
		ManagedMethod method = fixture.AddMethod("Run", null, bank);
		LiftedMethod lifted = Lift(true, false);
		GeneratedBody body = fixture.Generate(lifted);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(lifted, body).IsAccepted).IsTrue();
			await Assert.That(body.Body.Instructions.Count(i => i.Operand is MethodDefinition { Name.Value: "GetOwner" })).IsEqualTo(2);
			await Assert.That(fixture.FindReason(Lift(false, false))).IsEqualTo(StubReason.NotExpressible).Because("the call would check an object that the machine code does not check");
			await Assert.That(fixture.Check(Lift(false, false), body).IsAccepted).IsFalse().Because("nothing says that the owner is there");
			await Assert.That(fixture.Check(Lift(true, true), body).IsAccepted).IsFalse().Because("the owner has changed since the check");
		}

		LiftedMethod Lift(bool isKnown, bool isChanged)
		{
			TermFactory t = new(EngineLimits.Default);
			Term address = t.FieldAddress(Bank(t), owner);
			Term known = t.Load(t.Memory(1, 0), address, Game.Unit);
			return new LiftedMethod(method, t, [],
			[
				FlowSamples.Block(t, 0, [], [], r =>
				{
					r.CheckNotNull(0, Bank(t));
					Term unit = r.Load(address, Game.Unit);
					r.CheckNotNull(0, unit);
					Term value = Load(r, t, unit, health);
					if (isChanged)
					{
						r.Store(0, address, Game.Unit, t.Constant(0, 64));
					}
					return BlockExit.Branch(t.IsZero(t.Subtract(value, t.Constant(5, 32))), new BlockEdge(2, []), new BlockEdge(1, []));
				}),
				FlowSamples.Block(t, 1, [], isKnown ? [Bank(t), known] : [Bank(t)], r =>
				{
					r.Store(0, t.FieldAddress(r.Load(address, Game.Unit), health), Game.Int32, t.Constant(5, 32));
					return BlockExit.Jump(new BlockEdge(2, []));
				}),
				FlowSamples.Block(t, 2, [], [], r => BlockExit.Return(null)),
			]);
		}
	}

	private ManagedMethod DefineConstructor()
	{
		return fixture.Define(bank, ".ctor", Public, null, [Game.Int32], (t, r) =>
		{
			Construct(t, r, t.Argument(0, bank), t.Argument(1, Game.Int32), true);
			return null;
		});
	}

	private void Construct(TermFactory terms, EffectRecorder recorder, Term created, Term amount, bool callsBase)
	{
		if (callsBase)
		{
			recorder.Call(0, Game.ObjectConstructor, [created]);
		}
		recorder.Store(0, terms.FieldAddress(created, gold), Game.Int32, amount);
		recorder.Store(0, terms.FieldAddress(created, silver), Game.Int32, terms.Constant(3, 32));
	}

	/// <summary>
	/// <c>class Boss : Elite { override void Tick() { base.Tick(); health = 5; } }</c>, where the native compiler has put <c>Elite.Tick</c> into
	/// the caller and only the call of <c>Unit.Tick</c> is left.
	/// </summary>
	[Test]
	public async Task AnInlinedOverrideIsTheBaseMethod()
	{
		ManagedMethod tick = Game.FindMethod("Unit", "Tick");
		ManagedField health = Game.FindField("Unit", "health");
		TypeDefinition elite = fixture.AddType("Elite", Game.Unit.Definition!);
		ManagedType eliteType = Game.Model.GetManagedType(elite);
		ManagedField rank = fixture.AddField(elite, "rank", Game.Int32, FieldAttributes.Private);
		ManagedMethod eliteTick = fixture.Define(eliteType, "Tick", Public | MethodAttributes.Virtual, null, [], (t, r) => TickElite(t, r, t.Argument(0, eliteType), 1));
		TypeDefinition boss = fixture.AddType("Boss", elite);
		ManagedType bossType = Game.Model.GetManagedType(boss);
		ManagedMethod bossTick = fixture.AddMethod(boss, "Tick", Public | MethodAttributes.Virtual, null);
		LiftedMethod method = Lift(1);
		GeneratedBody body = fixture.Generate(method);
		GeneratedBody further = fixture.Generate(method);
		further.Body.Instructions.Single(i => i.Operand == eliteTick.Definition).Operand = tick.Definition;

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(method)).IsEqualTo("base.Tick();\nhealth = 5;");
			await Assert.That(fixture.Check(method, body).IsAccepted).IsTrue();
			await Assert.That(fixture.Check(method, further).IsAccepted).IsFalse().Because("base.Tick() is not Unit.Tick()");
			await Assert.That(fixture.FindReason(Lift(2))).IsNotNull().Because("Elite.Tick() has another rank");
		}

		LiftedMethod Lift(int value)
		{
			return EmissionFixture.Lift(bossTick, (t, r) =>
			{
				Term self = t.Argument(0, bossType);
				TickElite(t, r, self, value);
				r.Store(0, t.FieldAddress(self, health), Game.Int32, t.Constant(5, 32));
				return null;
			});
		}

		Term? TickElite(TermFactory terms, EffectRecorder recorder, Term self, int value)
		{
			recorder.Call(0, tick, [self]);
			recorder.Store(0, terms.FieldAddress(self, rank), Game.Int32, terms.Constant((UInt128)value, 32));
			return null;
		}
	}

	/// <summary>
	/// <c>bank.Rob()</c> has the code of <c>Spend</c> inside, but it does more than that. <c>Spend</c> alone would leave the rest without a name.
	/// </summary>
	[Test]
	public async Task TheLargerCallIsTakenFirst()
	{
		DefineSpend();
		fixture.Define(bank, "Rob", Public, null, [], (t, r) => Rob(t, r, t.Argument(0, bank)));
		string source = fixture.Print(fixture.AddMethod("Run", null, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return Rob(t, r, Bank(t));
		});

		await Assert.That(source).IsEqualTo("P_0.Rob();");

		Term? Rob(TermFactory terms, EffectRecorder recorder, Term reference)
		{
			recorder.Store(0, terms.FieldAddress(reference, gold), Game.Int32, terms.Subtract(Load(recorder, terms, reference, gold), terms.Constant(5, 32)));
			recorder.Store(0, terms.FieldAddress(reference, silver), Game.Int32, terms.Constant(0, 32));
			recorder.Store(0, terms.FieldAddress(reference, gold), Game.Int32, terms.Constant(0, 32));
			return null;
		}
	}

	/// <summary>
	/// <c>class Desk { private Drawer drawer; Drawer Drawer => drawer; }</c>, where the getter returns a structure whose own field is private, too.
	/// The caller only needs a part of that: <c>desk.Drawer.Coins</c>.
	/// </summary>
	[Test]
	public async Task TheOutermostFieldIsReadFirst()
	{
		SampleTypeLayout layout = new(Game.Model);
		TypeDefinition drawer = fixture.AddType("Drawer", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType drawerType = Game.Model.GetManagedType(drawer);
		ManagedField coins = fixture.AddField(drawer, "coins", Game.Int32, FieldAttributes.Private);
		ManagedField notes = fixture.AddField(drawer, "notes", Game.Int32, FieldAttributes.Private);
		ManagedMethod getCoins = fixture.AddMethod(drawer, "GetCoins", Public, Game.Int32);
		fixture.Meanings[getCoins] = new CalleeMeaning(EmissionFixture.Lift(getCoins, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getCoins.ArgumentTypes[0]), coins), Game.Int32), null, layout));
		ManagedField content = fixture.AddField(bank.Definition!, "content", drawerType, FieldAttributes.Private);
		ManagedMethod getContent = fixture.AddMethod(bank.Definition!, "GetContent", Public, drawerType);
		fixture.Meanings[getContent] = new CalleeMeaning(EmissionFixture.Lift(getContent, (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, bank), content);
			return t.Aggregate(drawerType, [r.Load(t.FieldAddress(address, coins), Game.Int32), r.Load(t.FieldAddress(address, notes), Game.Int32)]);
		}, null, layout));
		string source = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return t.Add(r.Load(t.FieldAddress(t.FieldAddress(Bank(t), content), coins), Game.Int32), t.Constant(1, 32));
		}, null, layout));

		await Assert.That(source).IsEqualTo("return P_0.GetContent().GetCoins() + 1;");
	}

	/// <summary>
	/// The getter explains a part of the code, but then nothing is left for the class initialization. <c>Vault.Open</c> explains all of it.
	/// </summary>
	[Test]
	public async Task ACallThatExplainsMoreIsTakenLater()
	{
		DefineGetGold();
		TypeDefinition vault = fixture.AddType("Vault", Game.Scripts.CorLibTypeFactory.Object.Type);
		ManagedType vaultType = Game.Model.GetManagedType(vault);
		fixture.AddMethod(vault, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
		fixture.Define(vaultType, "Open", PublicStatic, Game.Int32, [bank], (t, r) => Open(t, r, t.Argument(0, bank)));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, bank), (t, r) => t.Add(Open(t, r, t.Argument(1, bank)), t.Constant(1, 32)));

		await Assert.That(source).IsEqualTo("return Vault.Open(P_0) + 1;");

		Term Open(TermFactory terms, EffectRecorder recorder, Term reference)
		{
			recorder.InitializeClass(0, vaultType);
			recorder.CheckNotNull(0, reference);
			return Load(recorder, terms, reference, gold);
		}
	}

	/// <summary>
	/// <c>class A { static int Count(Unit u) => B.Number(u); }</c> and <c>class B { static int Number(Unit u) => A.Count(u); }</c>: each one has
	/// exactly the code of the other. Only one of them can be a call.
	/// </summary>
	[Test]
	public async Task TwoMethodsWithTheSameCodeDoNotCallEachOther()
	{
		ManagedMethod first = AddCounter("First");
		ManagedMethod second = AddCounter("Second");
		fixture.Meanings[first] = new CalleeMeaning(EmissionFixture.Lift(first, (t, r) => Count(t, r, second.Owner, t.Argument(0, Game.Unit))));
		fixture.Meanings[second] = new CalleeMeaning(EmissionFixture.Lift(second, (t, r) => Count(t, r, first.Owner, t.Argument(0, Game.Unit))));
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Unit), (t, r) =>
		{
			r.InitializeClass(0, second.Owner);
			return t.Add(Count(t, r, first.Owner, t.Argument(1, Game.Unit)), t.Constant(1, 32));
		});

		using (Assert.Multiple())
		{
			await Assert.That(Check(first, second)).Contains("could call the method again");
			await Assert.That(Check(second, first)).Contains("could call the method again");
			await Assert.That(source).IsEqualTo("return Second.Count(P_0) + 1;");
		}

		ManagedMethod AddCounter(string name)
		{
			TypeDefinition type = fixture.AddType(name, Game.Scripts.CorLibTypeFactory.Object.Type);
			fixture.AddMethod(type, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
			return fixture.AddMethod(type, "Count", PublicStatic, Game.Int32, Game.Unit);
		}

		Term Count(TermFactory terms, EffectRecorder recorder, ManagedType type, Term unit)
		{
			recorder.InitializeClass(0, type);
			recorder.CheckNotNull(0, unit);
			return Load(recorder, terms, unit, Game.FindField("Unit", "health"));
		}

		string Check(ManagedMethod caller, ManagedMethod callee)
		{
			LiftedMethod lifted = EmissionFixture.Lift(caller, (t, r) => Count(t, r, callee.Owner, t.Argument(0, Game.Unit)));
			CilMethodBody body = new();
			body.Instructions.Add(CilOpCodes.Ldarg_0);
			body.Instructions.Add(CilOpCodes.Call, callee.Definition);
			body.Instructions.Add(CilOpCodes.Ret);
			CheckResult result = fixture.Check(lifted, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [1])));
			return result.IsAccepted ? "None" : result.Detail ?? result.Obligation.ToString();
		}
	}

	private ManagedMethod DefineGetGold()
	{
		return fixture.Define(bank, "GetGold", Public, Game.Int32, [], (t, r) => Load(r, t, t.Argument(0, bank), gold));
	}

	private ManagedMethod DefineSpend()
	{
		return fixture.Define(bank, "Spend", Public, null, [Game.Int32], SpendGold);
	}

	/// <summary>
	/// <c>gold -= amount; silver = 0;</c>
	/// </summary>
	private Term? SpendGold(TermFactory terms, EffectRecorder recorder)
	{
		Term address = terms.FieldAddress(terms.Argument(0, bank), gold);
		recorder.Store(0, address, Game.Int32, terms.Subtract(recorder.Load(address, Game.Int32), terms.Argument(1, Game.Int32)));
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, bank), silver), Game.Int32, terms.Constant(0, 32));
		return null;
	}

	/// <summary>
	/// The reason why <c>return bank.gold;</c> cannot be written.
	/// </summary>
	private StubReason? FindReasonToReadGold()
	{
		return fixture.FindReason(fixture.AddMethod("Run", Game.Int32, bank), (t, r) =>
		{
			r.CheckNotNull(0, Bank(t));
			return Load(r, t, Bank(t), gold);
		});
	}

	private Term Bank(TermFactory terms)
	{
		return terms.Argument(1, bank);
	}

	private static Term Load(EffectRecorder recorder, TermFactory terms, Term container, ManagedField field)
	{
		return recorder.Load(terms.FieldAddress(container, field), field.Type);
	}
}
