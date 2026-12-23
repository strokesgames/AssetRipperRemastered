using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Values of fields that need more than one statement, although the source has a single expression where it declares the field.
/// </summary>
internal class FieldInitializerTests
{
	private const MethodAttributes Public = MethodAttributes.Public;

	private readonly EmissionFixture fixture = new();
	private readonly ManagedType tower;
	private readonly ManagedField unit;
	private readonly ManagedField guard;
	private readonly ManagedField position;
	private readonly ManagedField end;
	private readonly ManagedMethod constructor;
	private int step;

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>class Tower : Entity { public Unit unit; public Unit guard; public Point position; public Point end; }</c>
	/// </summary>
	public FieldInitializerTests()
	{
		TypeDefinition definition = fixture.AddType("Tower", Game.FindType("Entity").Definition!);
		tower = Game.Model.GetManagedType(definition);
		unit = fixture.AddField(definition, "unit", Game.Unit);
		guard = fixture.AddField(definition, "guard", Game.Unit);
		position = fixture.AddField(definition, "position", Game.Point);
		end = fixture.AddField(definition, "end", Game.Point);
		constructor = fixture.AddMethod(definition, ".ctor", Public, null, Game.Int32);
	}

	[Test]
	public async Task AnObjectCanGetItsFieldsBetweenBraces()
	{
		string source = Print((t, r) =>
		{
			Term created = Create(r);
			SetHealth(t, r, created, 5);
			SetTarget(t, r, created, t.Null());
			Set(t, r, unit, created);
		});

		await Assert.That(source).Contains("public Unit unit = new Unit { health = 5, target = null };");
	}

	[Test]
	public async Task AnObjectCanBeInsideOfAnotherOne()
	{
		string source = Print((t, r) =>
		{
			Term outer = Create(r);
			SetHealth(t, r, outer, 5);
			Term inner = Create(r);
			SetHealth(t, r, inner, 3);
			SetTarget(t, r, outer, inner);
			Set(t, r, unit, outer);
		});

		await Assert.That(source).Contains("public Unit unit = new Unit { health = 5, target = new Unit { health = 3 } };");
	}

	/// <summary>
	/// <c>private Shelf shelf = new Shelf { { 1, 10 }, { 2, 20 } };</c>
	/// </summary>
	[Test]
	public async Task ACollectionCanGetItsElementsBetweenBraces()
	{
		ModuleDefinition core = Game.ObjectConstructor.Definition.DeclaringModule!;
		TypeDefinition enumerable = new("System.Collections", "IEnumerable", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
		core.TopLevelTypes.Add(enumerable);
		TypeDefinition shelf = fixture.AddType("Shelf", Game.Scripts.CorLibTypeFactory.Object.Type);
		shelf.Interfaces.Add(new InterfaceImplementation(new TypeReference(Game.Scripts, Game.Scripts.CorLibTypeFactory.CorLibScope, "System.Collections", "IEnumerable")));
		ManagedMethod create = fixture.AddMethod(shelf, ".ctor", Public, null);
		ManagedMethod add = fixture.AddMethod(shelf, "Add", Public, null, Game.Int32, Game.Int32);
		ManagedMethod push = fixture.AddMethod(shelf, "Push", Public, null, Game.Int32, Game.Int32);
		ManagedField field = fixture.AddField(tower.Definition!, "shelf", create.Owner);
		string source = Print((t, r) => Fill(t, r, add));

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("public Shelf shelf = new Shelf { { 1, 10 }, { 2, 20 } };");
			await Assert.That(FindReason((t, r) => Fill(t, r, push))).IsEqualTo(StubReason.ConstructorChain).Because("braces only call Add");
		}

		void Fill(TermFactory t, EffectRecorder r, ManagedMethod method)
		{
			Term created = r.Allocate(0, create.Owner);
			r.Call(0, create, [created]);
			r.Call(0, method, [created, t.Constant(1, 32), t.Constant(10, 32)]);
			r.Call(0, method, [created, t.Constant(2, 32), t.Constant(20, 32)]);
			Set(t, r, field, created);
		}
	}

	[Test]
	public async Task AStructureCanGetItsFieldsBetweenBraces()
	{
		string source = Print((t, r) =>
		{
			SetPoint(t, r, position, t.Constant(1, 32), t.Constant(2, 32));
			Set(t, r, unit, t.Null());
		});

		await Assert.That(source).Contains("public Point position = new Point { X = 1, Y = 2 };");
	}

	/// <summary>
	/// The machine code reads the value once for both fields.
	/// </summary>
	[Test]
	public async Task EachFieldHasItsOwnCall()
	{
		ManagedField origin = fixture.AddField(Game.Point.Definition!, "origin", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		TypeDefinition point = Game.Point.Definition!;
		fixture.Define(Game.Point, "GetOrigin", Public | MethodAttributes.Static, Game.Int32, [], (t, r) => r.Load(t.FieldAddress(null, origin), Game.Int32));
		ManagedField first = fixture.AddField(tower.Definition!, "first", Game.Int32);
		ManagedField second = fixture.AddField(tower.Definition!, "second", Game.Int32);
		string source = Print((t, r) =>
		{
			Term value = r.Load(t.FieldAddress(null, origin), Game.Int32);
			r.Store(0, t.FieldAddress(Self(t), first), Game.Int32, value);
			r.Store(0, t.FieldAddress(Self(t), second), Game.Int32, value);
		});

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("public int first = Point.GetOrigin();");
			await Assert.That(source).Contains("public int second = Point.GetOrigin();");
			await Assert.That(point.Fields).Contains(origin.Definition);
		}
	}

	/// <summary>
	/// The machine code clears both fields in the same way, but each of them needs its own value. A structure with a single field is the same as
	/// that field to the machine.
	/// </summary>
	[Test]
	public async Task EachFieldHasItsOwnStructure()
	{
		TypeDefinition options = fixture.AddType("Options", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		ManagedField size = fixture.AddField(options, "size", Game.Int32);
		ManagedField small = fixture.AddField(tower.Definition!, "small", size.Owner);
		ManagedField large = fixture.AddField(tower.Definition!, "large", size.Owner);
		string source = Print((t, r) =>
		{
			SetPoint(t, r, position, t.Constant(0, 32), t.Constant(0, 32));
			SetPoint(t, r, end, t.Constant(0, 32), t.Constant(0, 32));
			r.Store(0, t.FieldAddress(t.FieldAddress(Self(t), small), size), Game.Int32, t.Constant(0, 32));
			r.Store(0, t.FieldAddress(t.FieldAddress(Self(t), large), size), Game.Int32, t.Constant(5, 32));
		});

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("public Point position = default;");
			await Assert.That(source).Contains("public Point end = default;");
			await Assert.That(source).Contains("public Options small = default;");
			await Assert.That(source).Contains("public Options large = new Options { size = 5 };");
			await Assert.That(source).DoesNotContain("_002Ector");
		}
	}

	/// <summary>
	/// <c>position.X = 5;</c> is a statement. It can only be in the constructor, behind the call of the one of the base type. If nobody knows
	/// that this one does nothing, the call cannot move.
	/// </summary>
	[Test]
	public async Task APartOfAFieldIsAStatement()
	{
		StubReason? part = FindReason(SetPart);
		fixture.EmptyMethods.Add(Game.FindMethod("Entity", ".ctor"));
		string withPart = Print(SetPart);

		using (Assert.Multiple())
		{
			await Assert.That(part).IsEqualTo(StubReason.ConstructorChain);
			await Assert.That(withPart).Contains("public Tower(int P_0) { position.X = 5; }");
		}

		void SetPart(TermFactory t, EffectRecorder r)
		{
			r.Store(0, t.FieldAddress(t.FieldAddress(Self(t), position), Game.FindField("Point", "X")), Game.Int32, t.Constant(5, 32));
		}
	}

	[Test]
	public async Task OtherUsesOfAnObjectAreNoInitializer()
	{
		using (Assert.Multiple())
		{
			await Refuse("two fields have the object", (t, r) =>
			{
				Term created = Create(r);
				SetHealth(t, r, created, 5);
				Set(t, r, unit, created);
				Set(t, r, guard, created);
			});
			await Refuse("it changes after it was used", (t, r) =>
			{
				Term created = Create(r);
				Set(t, r, unit, created);
				SetHealth(t, r, created, 5);
			});
			await Refuse("it gets an argument of the constructor", (t, r) =>
			{
				Term created = Create(r);
				r.Store(0, t.FieldAddress(created, Game.FindField("Unit", "health")), Game.Int32, t.Argument(1, Game.Int32));
				Set(t, r, unit, created);
			});
			await Refuse("it calls a method", (t, r) =>
			{
				Term created = Create(r);
				r.Call(0, Game.FindMethod("Unit", "SetHealth"), [created, t.Constant(5, 32)]);
				Set(t, r, unit, created);
			});
			await Refuse("two objects refer to each other", (t, r) =>
			{
				Term first = Create(r);
				Term second = Create(r);
				SetTarget(t, r, first, second);
				SetTarget(t, r, second, first);
				Set(t, r, unit, first);
			});
			await Refuse("the first object is finished first", (t, r) =>
			{
				Term first = Create(r);
				Term second = Create(r);
				SetHealth(t, r, first, 1);
				SetHealth(t, r, second, 2);
				Set(t, r, unit, first);
				Set(t, r, guard, second);
			});
			await Refuse("another field comes in between", (t, r) =>
			{
				Term created = Create(r);
				Set(t, r, guard, t.Null());
				SetHealth(t, r, created, 5);
				Set(t, r, unit, created);
			});
		}

		async Task Refuse(string mistake, Action<TermFactory, EffectRecorder> initialize)
		{
			await Assert.That(FindReason(initialize)).IsEqualTo(StubReason.ConstructorChain).Because(mistake);
		}
	}

	private Term Self(TermFactory terms)
	{
		return terms.Argument(0, tower);
	}

	private Term Create(EffectRecorder recorder)
	{
		Term created = recorder.Allocate(step++, Game.Unit);
		recorder.Call(step++, Game.FindMethod("Unit", ".ctor"), [created]);
		return created;
	}

	private void Set(TermFactory terms, EffectRecorder recorder, ManagedField field, Term value)
	{
		recorder.Store(0, terms.FieldAddress(Self(terms), field), field.Type, value);
	}

	private void SetPoint(TermFactory terms, EffectRecorder recorder, ManagedField field, Term x, Term y)
	{
		recorder.Store(0, terms.FieldAddress(terms.FieldAddress(Self(terms), field), Game.FindField("Point", "X")), Game.Int32, x);
		recorder.Store(0, terms.FieldAddress(terms.FieldAddress(Self(terms), field), Game.FindField("Point", "Y")), Game.Int32, y);
	}

	private void SetHealth(TermFactory terms, EffectRecorder recorder, Term target, int value)
	{
		recorder.Store(0, terms.FieldAddress(target, Game.FindField("Unit", "health")), Game.Int32, terms.Constant((UInt128)value, 32));
	}

	private void SetTarget(TermFactory terms, EffectRecorder recorder, Term target, Term value)
	{
		recorder.Store(0, terms.FieldAddress(target, Game.FindField("Unit", "target")), Game.Unit, value);
	}

	/// <summary>
	/// A constructor that does something and then calls that of the base type.
	/// </summary>
	private LiftedMethod Lift(Action<TermFactory, EffectRecorder> initialize)
	{
		return EmissionFixture.Lift(constructor, (terms, recorder) =>
		{
			initialize(terms, recorder);
			recorder.Call(0, Game.FindMethod("Entity", ".ctor"), [Self(terms)]);
			return null;
		}, types: new SampleTypeLayout(Game.Model));
	}

	private StubReason? FindReason(Action<TermFactory, EffectRecorder> initialize)
	{
		return fixture.FindReason(Lift(initialize));
	}

	/// <summary>
	/// The source of the class on lines without breaks between braces.
	/// </summary>
	private string Print(Action<TermFactory, EffectRecorder> initialize)
	{
		LiftedMethod method = Lift(initialize);
		GeneratedBody body = fixture.Generate(method);
		CheckResult result = fixture.Check(method, body);
		if (!result.IsAccepted)
		{
			throw new InvalidOperationException($"{result.Obligation} {result.Detail}");
		}
		new GeneratedBodyImporter().Attach(constructor.Definition, body);
		return string.Join(' ', fixture.PrintType(tower).Split(['\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
	}
}
