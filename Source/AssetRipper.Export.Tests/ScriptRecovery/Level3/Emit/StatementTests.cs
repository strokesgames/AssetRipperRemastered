using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// How effects become statements, seen in the source code that the decompiler prints.
/// </summary>
internal class StatementTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private ManagedField Health => Game.FindField("Unit", "health");

	private ManagedField Target => Game.FindField("Unit", "target");

	[Test]
	public async Task ResultsThatAreUsedOnceStayInTheStatement()
	{
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term other = terms.Argument(1, Game.Unit);
			recorder.CheckNotNull(0, other);
			Term health = recorder.Call(0, Game.FindMethod("Unit", "GetHealth"), [other])!;
			recorder.Call(0, Game.FindMethod("Unit", "SetHealth"), [self, terms.Add(health, terms.Constant(1, 32))]);
			return null;
		});

		await Assert.That(source).IsEqualTo("SetHealth(P_0.GetHealth() + 1);");
	}

	[Test]
	public async Task ALastCallIsReturnedDirectly()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Unit), (terms, recorder) => recorder.Call(0, Game.FindMethod("Unit", "Spawn"), [terms.Argument(0, Game.Unit)]));

		await Assert.That(source).IsEqualTo("return Spawn();");
	}

	[Test]
	public async Task AResultThatIsUsedTwiceGetsALocal()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Unit), (terms, recorder) =>
		{
			Term unit = recorder.Call(0, Game.FindMethod("Unit", "Spawn"), [terms.Argument(0, Game.Unit)])!;
			recorder.Store(0, terms.FieldAddress(terms.Argument(0, Game.Unit), Target), Game.Unit, unit);
			return unit;
		});

		await Assert.That(source).IsEqualTo("return target = Spawn();");
	}

	[Test]
	public async Task VirtualCallsNeedNoCast()
	{
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (terms, recorder) =>
		{
			Term other = terms.Argument(1, Game.Unit);
			recorder.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [terms.Argument(0, Game.Unit)]);
			recorder.CheckNotNull(0, other);
			recorder.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [other]);
			return null;
		});

		await Assert.That(source).IsEqualTo("Tick();\nP_0.Tick();");
	}

	/// <summary>
	/// The second result is needed again, so neither call can be inside the statement that uses both.
	/// </summary>
	/// <summary>
	/// The number of calls that can be inside of each other has a limit, because each of them needs space on the stack.
	/// </summary>
	[Test]
	[Arguments(50, null)]
	[Arguments(5000, StubReason.TermDepthLimit)]
	public async Task ALongChainOfCallsIsRefused(int length, StubReason? expected)
	{
		ManagedMethod next = fixture.AddMethod("Next", Game.Int32, Game.Int32);
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, Game.Int32);

		StubReason? reason = fixture.FindReason(method, (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term value = terms.Argument(1, Game.Int32);
			for (int i = 0; i < length; i++)
			{
				value = recorder.Call(0, next, [self, value])!;
			}
			return value;
		});

		await Assert.That(reason).IsEqualTo(expected);
	}

	[Test]
	public async Task AResultInsideAStatementIsNotLost()
	{
		ManagedMethod add = fixture.AddMethod("Add", Game.Int32, Game.Int32, Game.Int32);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term first = recorder.Call(0, Game.FindMethod("Unit", "GetHealth"), [self])!;
			Term second = recorder.Call(0, Game.FindMethod("Unit", "GetCount"), [])!;
			recorder.Call(0, add, [self, first, second]);
			return second;
		});

		await Assert.That(source).IsEqualTo("int num = GetHealth();\nint num2 = GetCount();\nAdd(num, num2);\nreturn num2;");
	}

	[Test]
	public async Task AnUnusedResultIsDropped()
	{
		string source = fixture.Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			recorder.Call(0, Game.FindMethod("Unit", "Spawn"), [terms.Argument(0, Game.Unit)]);
			Term unit = recorder.Allocate(0, Game.Unit);
			recorder.Call(0, Game.FindMethod("Unit", ".ctor"), [unit]);
			return null;
		});

		await Assert.That(source).IsEqualTo("Spawn();\nnew Unit();");
	}

	/// <summary>
	/// <c>int old = health; health = value; return old;</c>
	/// </summary>
	[Test]
	public async Task AValueIsReadBeforeItsFieldChanges()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Int32), (terms, recorder) =>
		{
			Term address = terms.FieldAddress(terms.Argument(0, Game.Unit), Health);
			Term old = recorder.Load(address, Game.Int32);
			recorder.Store(0, address, Game.Int32, terms.Argument(1, Game.Int32));
			return old;
		});

		await Assert.That(source).IsEqualTo("int result = health;\nhealth = P_0;\nreturn result;");
	}

	[Test]
	public async Task AValueIsReadBeforeACallThatCouldChangeIt()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term old = recorder.Load(terms.FieldAddress(self, Health), Game.Int32);
			Term now = recorder.Call(0, Game.FindMethod("Unit", "GetHealth"), [self])!;
			return terms.Subtract(now, old);
		});

		await Assert.That(source).IsEqualTo("int num = health;\nreturn GetHealth() - num;");
	}

	[Test]
	public async Task AFieldThatDoesNotChangeIsReadWhereItIsUsed()
	{
		string source = fixture.Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			Term target = recorder.Load(terms.FieldAddress(terms.Argument(0, Game.Unit), Target), Game.Unit);
			recorder.CheckNotNull(0, target);
			recorder.Store(0, terms.FieldAddress(target, Health), Game.Int32, terms.Constant(1, 32));
			recorder.Store(0, terms.FieldAddress(target, Game.FindField("Unit", "alive")), Game.Boolean, terms.Constant(1, 8));
			return null;
		});

		await Assert.That(source).IsEqualTo("target.health = 1;\ntarget.alive = true;");
	}

	/// <summary>
	/// The checks for null are in the order in which the source reads the objects.
	/// </summary>
	[Test]
	[Arguments(false, "return P_0.health + P_1.health;")]
	[Arguments(true, "return P_1.health + P_0.health;")]
	public async Task OperandsAreComputedInTheOrderOfTheirChecks(bool isSecondFirst, string expected)
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Unit, Game.Unit), (terms, recorder) =>
		{
			Term first = terms.Argument(1, Game.Unit);
			Term second = terms.Argument(2, Game.Unit);
			recorder.CheckNotNull(0, isSecondFirst ? second : first);
			recorder.CheckNotNull(0, isSecondFirst ? first : second);
			return terms.Add(recorder.Load(terms.FieldAddress(first, Health), Game.Int32), recorder.Load(terms.FieldAddress(second, Health), Game.Int32));
		});

		await Assert.That(source).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>int num = b.health; a.health = 1; return num;</c>, where the check of <c>b</c> comes first.
	/// </summary>
	[Test]
	public async Task ACheckComesWithTheFieldThatIsReadBehindIt()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Unit, Game.Unit), (terms, recorder) =>
		{
			Term first = terms.Argument(1, Game.Unit);
			Term second = terms.Argument(2, Game.Unit);
			recorder.CheckNotNull(0, second);
			Term value = recorder.Load(terms.FieldAddress(second, Health), Game.Int32);
			recorder.CheckNotNull(0, first);
			recorder.Store(0, terms.FieldAddress(first, Health), Game.Int32, terms.Constant(1, 32));
			return value;
		});

		await Assert.That(source).IsEqualTo("int result = P_1.health;\nP_0.health = 1;\nreturn result;");
	}

	/// <summary>
	/// Reading the static field initializes its class, which could change <c>health</c>. So <c>health</c> has to be read first.
	/// </summary>
	[Test]
	public async Task ALoadComesBeforeTheInitializationThatEndsIt()
	{
		ManagedField size = Game.FindField("Registry", "size");
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (terms, recorder) =>
		{
			Term health = recorder.Load(terms.FieldAddress(terms.Argument(0, Game.Unit), Health), Game.Int32);
			recorder.InitializeClass(0, Game.Registry);
			return terms.Add(recorder.Load(terms.FieldAddress(null, size), Game.Int32), health);
		});

		await Assert.That(source).IsEqualTo("return health + Registry.size;");
	}

	[Test]
	public async Task AComputedValueThatIsUsedTwiceGetsALocal()
	{
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, Game.Int32), (terms, recorder) =>
		{
			Term sum = terms.Add(terms.Argument(1, Game.Int32), terms.Constant(3, 32));
			return terms.Multiply(sum, sum);
		});

		await Assert.That(source).IsEqualTo("int num = P_0 + 3;\nreturn num * num;");
	}

	[Test]
	public async Task AnArgumentOfAConstructorCanBeACall()
	{
		TypeDefinition badge = fixture.AddType("Badge", Game.Model.ObjectType.Definition!);
		ManagedMethod constructor = fixture.AddMethod(badge, ".ctor", MethodAttributes.Public, null, Game.Int32);
		string source = fixture.Print(fixture.AddMethod("Run", constructor.Owner), (terms, recorder) =>
		{
			Term health = recorder.Call(0, Game.FindMethod("Unit", "GetHealth"), [terms.Argument(0, Game.Unit)])!;
			Term result = recorder.Allocate(0, constructor.Owner);
			recorder.Call(0, constructor, [result, health]);
			return result;
		});

		await Assert.That(source).IsEqualTo("return new Badge(GetHealth());");
	}

	[Test]
	public async Task FieldsOfAStructureInAnObjectAreReachable()
	{
		ManagedField position = Game.FindField("Unit", "position");
		ManagedField x = Game.FindField("Point", "X");
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (terms, recorder) =>
		{
			Term other = terms.Argument(1, Game.Unit);
			recorder.CheckNotNull(0, other);
			Term value = recorder.Load(terms.FieldAddress(terms.FieldAddress(other, position), x), Game.Int32);
			recorder.Store(0, terms.FieldAddress(terms.FieldAddress(terms.Argument(0, Game.Unit), position), x), Game.Int32, value);
			return null;
		});

		await Assert.That(source).IsEqualTo("position.X = P_0.position.X;");
	}

	[Test]
	public async Task GenericMembersKeepTheirArguments()
	{
		ManagedType box = Game.Model.GetManagedType(Game.FindType("Box`1").Definition!.MakeGenericInstanceType(false, [Game.Unit.Signature]));
		ManagedField value = Game.Model.GetManagedField(box, box.Definition!.Fields[0]);
		ManagedMethod convert = Game.Model.GetManagedMethod(box, box.Definition.Methods.Single(m => m.Name == "Convert"), [Game.Model.StringType]);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Model.StringType, box), (terms, recorder) =>
		{
			Term argument = terms.Argument(1, box);
			recorder.CheckNotNull(0, argument);
			return recorder.Call(0, convert, [argument, recorder.Load(terms.FieldAddress(argument, value), Game.Unit)]);
		});

		await Assert.That(source).IsEqualTo("return P_0.Convert<string>(P_0.value);");
	}

	[Test]
	public async Task ADelegateNamesItsMethod()
	{
		ManagedMethod constructor = AddHandler();
		string source = fixture.Print(fixture.AddMethod("Run", constructor.Owner), (terms, recorder) => Create(terms, recorder, constructor));

		await Assert.That(source).IsEqualTo("return Enlist;");
	}

	/// <summary>
	/// <c>new Handler(Enlist);</c> is no statement in C#. Somebody wanted the delegate, and nobody knows who.
	/// </summary>
	[Test]
	public async Task ADelegateThatNobodyUsesIsNoStatement()
	{
		ManagedMethod constructor = AddHandler();

		await Assert.That(fixture.FindReason(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			Create(terms, recorder, constructor);
			return null;
		})).IsEqualTo(StubReason.NotExpressible);
	}

	private Term Create(TermFactory terms, EffectRecorder recorder, ManagedMethod constructor)
	{
		Term result = recorder.Allocate(0, constructor.Owner);
		recorder.Call(0, constructor, [result, terms.Argument(0, Game.Unit), terms.MethodHandle(Game.FindMethod("Unit", "Enlist"))]);
		return result;
	}

	/// <summary>
	/// <c>public delegate void Handler();</c>
	/// </summary>
	/// <returns>The constructor.</returns>
	private ManagedMethod AddHandler()
	{
		TypeDefinition multicast = new("System", "MulticastDelegate", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		Game.Model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.Add(multicast);
		TypeDefinition handler = fixture.AddType("Handler", multicast, TypeAttributes.Public | TypeAttributes.Sealed);
		ManagedType pointer = Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.IntPtr);
		ManagedMethod constructor = fixture.AddMethod(handler, ".ctor", MethodAttributes.Public, null, Game.Model.ObjectType, pointer);
		constructor.Definition.ImplAttributes = MethodImplAttributes.Runtime;
		ManagedMethod invoke = fixture.AddMethod(handler, "Invoke", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, null);
		invoke.Definition.ImplAttributes = MethodImplAttributes.Runtime;
		return constructor;
	}
}
