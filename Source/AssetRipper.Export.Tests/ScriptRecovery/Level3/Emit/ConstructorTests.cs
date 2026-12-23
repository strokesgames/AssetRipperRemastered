using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The call of another constructor that every constructor has to make.
/// </summary>
internal class ConstructorTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TypeDefinition tower;
	private readonly ManagedType towerType;
	private readonly ManagedField height;
	private readonly ManagedField unit;
	private readonly ManagedMethod entityConstructor;

	private SampleGame Game => fixture.Game;

	public ConstructorTests()
	{
		// class Tower : Entity { public int height; public Unit unit; }
		tower = fixture.AddType("Tower", Game.FindType("Entity").Definition!);
		towerType = Game.Model.GetManagedType(tower);
		height = fixture.AddField(tower, "height", Game.Int32);
		unit = fixture.AddField(tower, "unit", Game.Unit);
		entityConstructor = Game.FindMethod("Entity", ".ctor");
	}

	[Test]
	public async Task ACallThatIsMissingIsAddedIfTheBaseConstructorIsEmpty()
	{
		ManagedMethod constructor = AddConstructor(Game.Int32);
		LiftedMethod method = EmissionFixture.Lift(constructor, (terms, recorder) => SetHeight(terms, recorder, terms.Argument(1, Game.Int32)));

		StubReason? unknown = fixture.FindReason(method);
		fixture.EmptyMethods.Add(entityConstructor);
		GeneratedBody body = fixture.Generate(method);

		using (Assert.Multiple())
		{
			await Assert.That(unknown).IsEqualTo(StubReason.ConstructorChain).Because("nothing says that the constructor of Entity does nothing");
			await Assert.That(body.Witness.EmptyCalls.Length).IsEqualTo(1);
			await Assert.That(body.Witness.EmptyCalls[0]).IsEqualTo(1);
			await Assert.That(body.Body.Instructions[1].Operand).IsSameReferenceAs(entityConstructor.Definition);
		}
	}

	/// <summary>
	/// The code of the base constructor is in the one that calls it. If that has none at all, both do nothing.
	/// </summary>
	[Test]
	public async Task AConstructorThatDoesNothingHasABaseConstructorThatDoesNothing()
	{
		ManagedMethod constructor = AddConstructor(Game.Int32);
		LiftedMethod nothing = EmissionFixture.Lift(constructor, (terms, recorder) => null);
		LiftedMethod store = EmissionFixture.Lift(constructor, (terms, recorder) => SetHeight(terms, recorder, terms.Argument(1, Game.Int32)));
		LiftedMethod other = EmissionFixture.Lift(constructor, (terms, recorder) => recorder.Call(0, Game.ObjectConstructor, [terms.Argument(0, towerType)]));
		GeneratedBody body = fixture.Generate(nothing);
		StubReason? unknown = fixture.FindReason(other);
		CheckResult wrong = fixture.Check(store, body);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(nothing, body).IsAccepted).IsTrue();
			await Assert.That(body.Witness.EmptyCalls.Length).IsEqualTo(1);
			await Assert.That(fixture.FindReason(store)).IsEqualTo(StubReason.ConstructorChain).Because("the store could belong to the other constructor");
			await Assert.That(wrong.IsAccepted).IsFalse();
			await Assert.That(unknown).IsEqualTo(StubReason.ConstructorChain).Because("nobody knows what it calls");
		}
	}

	/// <summary>
	/// <c>class Entity { public Entity() { count++; } public Entity(int id) { } }</c>, where the source has called the second constructor.
	/// </summary>
	[Test]
	public async Task ABaseTypeWithTwoConstructorsIsNotEmpty()
	{
		fixture.AddMethod(Game.FindType("Entity").Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32);

		await Assert.That(fixture.FindReason(AddConstructor(Game.Int32), (terms, recorder) => null)).IsEqualTo(StubReason.ConstructorChain);
	}

	/// <summary>
	/// Calling the constructor of a type runs its static constructor, which the machine code would have to show.
	/// </summary>
	[Test]
	public async Task ABaseTypeWithAStaticConstructorIsNotEmpty()
	{
		fixture.AddMethod(Game.FindType("Entity").Definition!, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);

		await Assert.That(fixture.FindReason(AddConstructor(Game.Int32), (terms, recorder) => null)).IsEqualTo(StubReason.ConstructorChain);
	}

	[Test]
	public async Task ABaseConstructorWithParametersCannotBeAdded()
	{
		TypeDefinition spire = fixture.AddType("Spire", tower);
		fixture.EmptyMethods.Add(AddConstructor(Game.Int32));
		ManagedMethod constructor = fixture.AddMethod(spire, ".ctor", MethodAttributes.Public, null);

		await Assert.That(fixture.FindReason(constructor, (terms, recorder) => null)).IsEqualTo(StubReason.ConstructorChain);
	}

	[Test]
	public async Task APrivateBaseConstructorCannotBeAdded()
	{
		TypeDefinition spire = fixture.AddType("Spire", tower);
		ManagedMethod hidden = fixture.AddMethod(tower, ".ctor", MethodAttributes.Private, null);
		fixture.EmptyMethods.Add(hidden);
		ManagedMethod constructor = fixture.AddMethod(spire, ".ctor", MethodAttributes.Public, null);

		await Assert.That(fixture.FindReason(constructor, (terms, recorder) => null)).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// <c>public int height = 5; public Unit unit = new Unit();</c>
	/// </summary>
	[Test]
	public async Task StoresBeforeTheCallAreInitializers()
	{
		ManagedMethod constructor = AddConstructor();
		fixture.Print(fixture.AddMethod("Run", null), (terms, recorder) => null);
		LiftedMethod method = EmissionFixture.Lift(constructor, (terms, recorder) =>
		{
			SetHeight(terms, recorder, terms.Constant(5, 32));
			Term created = recorder.Allocate(0, Game.Unit);
			recorder.Call(0, Game.FindMethod("Unit", ".ctor"), [created]);
			recorder.Store(0, terms.FieldAddress(terms.Argument(0, towerType), unit), Game.Unit, created);
			recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
			return null;
		});
		new GeneratedBodyImporter().Attach(constructor.Definition, fixture.Generate(method));

		string source = fixture.PrintType(towerType);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("public int height = 5;");
			await Assert.That(source).Contains("public Unit unit = new Unit();");
			await Assert.That(source).DoesNotContain("Tower()").Because("nothing is left in the constructor");
		}
	}

	[Test]
	public async Task OtherCodeBeforeTheCallIsNotCSharp()
	{
		ManagedMethod constructor = AddConstructor(Game.Int32);
		Term? CallBase(TermFactory terms, EffectRecorder recorder)
		{
			return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
		}

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				SetHeight(terms, recorder, terms.Argument(1, Game.Int32));
				return CallBase(terms, recorder);
			})).IsEqualTo(StubReason.ConstructorChain).Because("an initializer does not see the parameters");
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				recorder.Call(0, Game.FindMethod("Unit", "GetCount"), []);
				return CallBase(terms, recorder);
			})).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				CallBase(terms, recorder);
				return SetHeight(terms, recorder, terms.Argument(1, Game.Int32));
			})).IsNull();
		}
	}

	/// <summary>
	/// <c>private int[] numbers = new int[6];</c>
	/// </summary>
	[Test]
	public async Task AnArrayWithoutValuesIsAnInitializer()
	{
		ManagedType array = Game.Model.GetArrayType(Game.Int32);
		ManagedField numbers = fixture.AddField(towerType.Definition!, "numbers", array);
		ManagedMethod constructor = AddConstructor();

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(0)).IsNull();
			await Assert.That(FindReason(1)).IsNotNull().Because("a part of the values is no expression");
		}

		StubReason? FindReason(int count)
		{
			return fixture.FindReason(EmissionFixture.Lift(constructor, (terms, recorder) =>
			{
				Term created = recorder.AllocateArray(0, array, terms.Constant(6, 32));
				for (int i = 0; i < count; i++)
				{
					recorder.Store(0, terms.ElementAddress(created, terms.Constant((UInt128)i, 32), Game.Int32), Game.Int32, terms.Constant(3, 32));
				}
				recorder.Store(0, terms.FieldAddress(terms.Argument(0, towerType), numbers), array, created);
				return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
			}));
		}
	}

	[Test]
	public async Task InitializersNeedASingleConstructor()
	{
		ManagedMethod constructor = AddConstructor();
		LiftedMethod method = EmissionFixture.Lift(constructor, (terms, recorder) =>
		{
			SetHeight(terms, recorder, terms.Constant(5, 32));
			return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
		});

		StubReason? alone = fixture.FindReason(method);
		AddConstructor(Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(alone).IsNull();
			await Assert.That(fixture.FindReason(method)).IsEqualTo(StubReason.ConstructorChain).Because("the decompiler moves only what all constructors have");
		}
	}

	/// <summary>
	/// Nobody notices when a constructor runs that does nothing. So its call can come first, and the fields get their values in the body.
	/// </summary>
	[Test]
	public async Task AnEmptyBaseConstructorCanBeCalledEarlier()
	{
		ManagedMethod constructor = AddConstructor();
		AddConstructor(Game.Int32);
		LiftedMethod method = EmissionFixture.Lift(constructor, (terms, recorder) =>
		{
			SetHeight(terms, recorder, terms.Constant(5, 32));
			return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
		});
		StubReason? unknown = fixture.FindReason(method);
		fixture.EmptyMethods.Add(entityConstructor);
		GeneratedBody body = fixture.Generate(method);
		CheckResult early = fixture.Check(method, body);
		fixture.EmptyMethods.Clear();
		CheckResult late = fixture.Check(method, body);
		LiftedMethod other = EmissionFixture.Lift(constructor, (terms, recorder) =>
		{
			SetHeight(terms, recorder, terms.Constant(6, 32));
			return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
		});
		fixture.EmptyMethods.Add(entityConstructor);

		using (Assert.Multiple())
		{
			await Assert.That(unknown).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(body.Body.Instructions[1].OpCode.Code).IsEqualTo(CilCode.Call);
			await Assert.That(early.IsAccepted).IsTrue().Because($"{early.Obligation} {early.Detail}");
			await Assert.That(late.IsAccepted).IsFalse().Because("the constructor could do something");
			await Assert.That(fixture.Check(other, body).Obligation).IsEqualTo(ProofObligation.SameEffects);
		}
	}

	[Test]
	public async Task AConstructorCallsExactlyOneOther()
	{
		ManagedMethod first = AddConstructor();
		ManagedMethod second = AddConstructor(Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(second, (terms, recorder) =>
			{
				recorder.Call(0, first, [terms.Argument(0, towerType)]);
				return recorder.Call(0, entityConstructor, [terms.Argument(0, towerType)]);
			})).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(second, (terms, recorder) => recorder.Call(0, second, [terms.Argument(0, towerType), terms.Argument(1, Game.Int32)]))).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(second, (terms, recorder) => recorder.Call(0, Game.ObjectConstructor, [terms.Argument(0, towerType)]))).IsEqualTo(StubReason.ConstructorChain).Because("the constructor of Entity was left out");
			await Assert.That(fixture.FindReason(second, (terms, recorder) => recorder.Call(0, first, [terms.Argument(0, towerType)]))).IsNull();
			await Assert.That(fixture.FindReason(fixture.AddMethod("Reset", null), (terms, recorder) => recorder.Call(0, Game.FindMethod("Unit", ".ctor"), [terms.Argument(0, Game.Unit)]))).IsEqualTo(StubReason.ConstructorChain).Because("only a constructor calls one without creating an object");
		}
	}

	[Test]
	public async Task TheObjectIsNotAnArgumentOfItsConstructor()
	{
		TypeDefinition spire = fixture.AddType("Spire", tower);
		ManagedMethod baseConstructor = AddConstructor(Game.Int32);
		ManagedMethod constructor = fixture.AddMethod(spire, ".ctor", MethodAttributes.Public, null, Game.Int32);
		ManagedType spireType = constructor.Owner;

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				Term self = terms.Argument(0, spireType);
				return recorder.Call(0, baseConstructor, [self, recorder.Load(terms.FieldAddress(self, height), Game.Int32)]);
			})).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) => recorder.Call(0, baseConstructor, [terms.Argument(0, spireType), terms.Argument(1, Game.Int32)]))).IsNull();
		}
	}

	[Test]
	public async Task AStructureGetsAllItsValues()
	{
		ManagedMethod constructor = fixture.AddMethod(Game.Point.Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32);
		string source = fixture.Print(constructor, "Point", (terms, recorder) =>
		{
			StoreCoordinate(terms, recorder, "Y");
			StoreCoordinate(terms, recorder, "X");
			return null;
		});

		await Assert.That(source).IsEqualTo("X = P_0;\nY = P_0;").Because("the stores to one structure are written in the order of its fields");
	}

	[Test]
	public async Task AStructureNeedsAllItsValues()
	{
		ManagedMethod constructor = fixture.AddMethod(Game.Point.Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32);
		ManagedType self = constructor.ArgumentTypes[0];
		ManagedMethod getX = Game.FindMethod("Point", "GetX");

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) => null)).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				StoreCoordinate(terms, recorder, "X");
				return null;
			})).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				StoreCoordinate(terms, recorder, "X");
				recorder.Call(0, getX, [terms.Argument(0, self)]);
				StoreCoordinate(terms, recorder, "Y");
				return null;
			})).IsEqualTo(StubReason.ConstructorChain).Because("the structure is used before Y has a value");
			await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			{
				StoreCoordinate(terms, recorder, "X");
				StoreCoordinate(terms, recorder, "Y");
				recorder.Call(0, getX, [terms.Argument(0, self)]);
				return null;
			})).IsNull();
		}
	}

	[Test]
	public async Task AnotherConstructorCanGiveAStructureItsValues()
	{
		ManagedMethod other = fixture.AddMethod(Game.Point.Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32, Game.Int32);
		ManagedMethod constructor = fixture.AddMethod(Game.Point.Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32);

		await Assert.That(fixture.FindReason(constructor, (terms, recorder) =>
			recorder.Call(0, other, [terms.Argument(0, constructor.ArgumentTypes[0]), terms.Argument(1, Game.Int32), terms.Int32(0)]))).IsNull();
	}

	private void StoreCoordinate(TermFactory terms, EffectRecorder recorder, string name)
	{
		Term self = terms.Argument(0, Game.Model.GetByReferenceType(Game.Point));
		recorder.Store(0, terms.FieldAddress(self, Game.FindField("Point", name)), Game.Int32, terms.Argument(1, Game.Int32));
	}

	private ManagedMethod AddConstructor(params ManagedType[] parameters)
	{
		return fixture.AddMethod(tower, ".ctor", MethodAttributes.Public, null, parameters);
	}

	private Term? SetHeight(TermFactory terms, EffectRecorder recorder, Term value)
	{
		recorder.Store(0, terms.FieldAddress(terms.Argument(0, towerType), height), Game.Int32, value);
		return null;
	}
}
