using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The source code of arrays, casts, boxes and exceptions.
/// </summary>
internal class ObjectStatementTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private ManagedType ObjectType => Game.Model.ObjectType;

	private ManagedType Numbers => Game.Model.GetArrayType(Game.Int32);

	private ManagedType Units => Game.Model.GetArrayType(Game.Unit);

	[Test]
	public async Task ElementsAreReadAndWritten()
	{
		string source = Print(null, [Numbers, Game.Int32], (t, r) =>
		{
			Term array = t.Argument(1, Numbers);
			Term index = t.Argument(2, Game.Int32);
			Term address = t.ElementAddress(array, index, Game.Int32);
			r.CheckNotNull(0, array);
			r.CheckIndex(0, array, index);
			r.Store(0, address, Game.Int32, t.Add(r.Load(address, Game.Int32), t.Constant(2, 32)));
			return null;
		});

		await Assert.That(source).IsEqualTo("P_0[P_1] += 2;");
	}

	/// <summary>
	/// The array is checked before the call and not after it, so its length is read before, too.
	/// </summary>
	[Test]
	public async Task ALengthIsReadWhereTheArrayIsChecked()
	{
		string source = Print(Game.Int32, [Units], (t, r) =>
		{
			Term array = t.Argument(1, Units);
			r.CheckNotNull(0, array);
			r.Call(0, Game.FindMethod("Unit", "Enlist"), [t.Argument(0, Game.Unit)]);
			return t.ArrayLength(array);
		});

		await Assert.That(source).IsEqualTo("int result = P_0.Length;\nEnlist();\nreturn result;");
	}

	[Test]
	public async Task AnElementIsReadBeforeItCanChange()
	{
		string source = Print(Game.Unit, [Units], (t, r) =>
		{
			Term array = t.Argument(1, Units);
			r.CheckNotNull(0, array);
			r.CheckIndex(0, array, t.Constant(0, 32));
			Term unit = r.Load(t.ElementAddress(array, t.Constant(0, 32), Game.Unit), Game.Unit);
			r.CheckElement(0, array, Game.Unit, t.Argument(0, Game.Unit));
			r.Store(0, t.ElementAddress(array, t.Constant(0, 32), Game.Unit), Game.Unit, t.Argument(0, Game.Unit));
			return unit;
		});

		await Assert.That(source).IsEqualTo("Unit result = P_0[0];\nP_0[0] = this;\nreturn result;");
	}

	[Test]
	public async Task ANewArrayHasItsValuesBetweenBraces()
	{
		string source = Print(Numbers, [], (t, r) =>
		{
			Term array = r.AllocateArray(0, Numbers, t.Constant(3, 32));
			for (int i = 0; i < 3; i++)
			{
				r.CheckIndex(0, array, t.Constant((UInt128)i, 32));
				r.Store(0, t.ElementAddress(array, t.Constant((UInt128)i, 32), Game.Int32), Game.Int32, t.Constant((UInt128)(10 * i + 5), 32));
			}
			return array;
		});

		await Assert.That(source).IsEqualTo("return new int[3] { 5, 15, 25 };");
	}

	/// <summary>
	/// <c>Use(health, new int[] { 1, 2, 3 });</c>, where the compiler reads the field after it has created the array. The decompiler only finds
	/// the values between the braces if nothing is between the array and the call that fills it.
	/// </summary>
	[Test]
	public async Task AnArrayAndItsValuesStayTogether()
	{
		ModuleDefinition core = ObjectType.Definition!.DeclaringModule!;
		TypeDefinition helpers = new("System.Runtime.CompilerServices", "RuntimeHelpers", TypeAttributes.Public, ObjectType.Definition);
		TypeDefinition handle = new("System", "RuntimeFieldHandle", TypeAttributes.Public | TypeAttributes.Sealed, Game.Point.Definition!.BaseType);
		core.TopLevelTypes.Add(helpers);
		core.TopLevelTypes.Add(handle);
		ManagedType handleType = Game.Model.GetManagedType(handle);
		fixture.AddField(handle, "value", Game.Model.GetManagedType(core.CorLibTypeFactory.IntPtr), FieldAttributes.Private);
		ManagedMethod initialize = fixture.AddMethod(helpers, "InitializeArray", MethodAttributes.Public | MethodAttributes.Static, null, ObjectType, handleType);
		ManagedField data = fixture.AddField(fixture.AddType("Data", ObjectType.Definition!), "values", Game.Int64, FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.HasFieldRva);
		data.Definition.FieldRva = new DataSegment([1, 0, 0, 0, 2, 0, 0, 0]);
		ManagedMethod use = fixture.AddMethod("Use", null, Game.Int32, Numbers);
		ManagedMethod run = fixture.AddMethod("Run", null);
		GeneratedBody body = fixture.Generate(EmissionFixture.Lift(run, (t, r) =>
		{
			Term self = t.Argument(0, Game.Unit);
			Term array = r.AllocateArray(0, Numbers, t.Constant(2, 32));
			Term health = r.Load(t.FieldAddress(self, Game.FindField("Unit", "health")), Game.Int32);
			r.Call(0, initialize, [array, t.Aggregate(handleType, [t.FieldHandle(data)])]);
			r.Call(0, use, [self, health, array]);
			return null;
		}, null, new SampleTypeLayout(Game.Model)));
		CilOpCode[] code = [.. body.Body.Instructions.Select(i => i.OpCode)];
		int start = code.IndexOf(CilOpCodes.Newarr);

		await Assert.That(code[(start + 1)..(start + 5)]).IsEquivalentTo([CilOpCodes.Stloc_1, CilOpCodes.Ldloc_1, CilOpCodes.Ldtoken, CilOpCodes.Call]);
	}

	[Test]
	public async Task FieldsOfStructuresInArraysAreReachable()
	{
		ManagedType points = Game.Model.GetArrayType(Game.Point);
		string source = Print(null, [points], (t, r) =>
		{
			Term array = t.Argument(1, points);
			r.CheckNotNull(0, array);
			r.CheckIndex(0, array, t.Constant(1, 32));
			Term element = t.ElementAddress(array, t.Constant(1, 32), Game.Point);
			r.Store(0, t.FieldAddress(element, Game.FindField("Point", "X")), Game.Int32, r.Load(t.FieldAddress(element, Game.FindField("Point", "Y")), Game.Int32));
			return null;
		});

		await Assert.That(source).IsEqualTo("P_0[1].X = P_0[1].Y;");
	}

	[Test]
	public async Task AnObjectIsCastWhereItsTypeIsNeeded()
	{
		string source = Print(Game.Int32, [ObjectType], (t, r) =>
		{
			Term value = t.Argument(1, ObjectType);
			r.CheckCast(0, value, Game.Unit);
			r.CheckNotNull(0, value);
			return r.Load(t.FieldAddress(value, Game.FindField("Unit", "health")), Game.Int32);
		});

		await Assert.That(source).IsEqualTo("return ((Unit)P_0).health;");
	}

	[Test]
	public async Task ACastObjectThatIsUsedAgainGetsALocal()
	{
		string source = Print(null, [ObjectType], (t, r) =>
		{
			Term value = t.Argument(1, ObjectType);
			r.CheckCast(0, value, Game.Unit);
			r.CheckNotNull(0, value);
			r.Store(0, t.FieldAddress(value, Game.FindField("Unit", "health")), Game.Int32, t.Constant(1, 32));
			r.Call(0, Game.FindMethod("Unit", "Attack"), [t.Argument(0, Game.Unit), value]);
			return null;
		});

		await Assert.That(source).IsEqualTo("Unit unit = (Unit)P_0;\nunit.health = 1;\nAttack(unit);");
	}

	[Test]
	public async Task TypeTestsAreIsAndAs()
	{
		string isUnit = Print(Game.Boolean, [ObjectType], (t, r) => t.ZeroExtend(t.IsInstance(t.Argument(1, ObjectType), Game.Unit), 8));
		string isNumber = Print(Game.Boolean, [ObjectType], (t, r) => t.ZeroExtend(t.Not(t.IsInstance(t.Argument(1, ObjectType), Game.Int32)), 8));
		string asUnit = Print(Game.Unit, [ObjectType], (t, r) => t.IfThenElse(t.IsInstance(t.Argument(1, ObjectType), Game.Unit), t.Argument(1, ObjectType), t.Null()));

		using (Assert.Multiple())
		{
			await Assert.That(isUnit).IsEqualTo("return P_0 is Unit;");
			await Assert.That(isNumber).IsEqualTo("return !(P_0 is int);");
			await Assert.That(asUnit).IsEqualTo("return P_0 as Unit;");
		}
	}

	[Test]
	public async Task ValuesGoIntoBoxesAndComeOutOfThem()
	{
		ManagedMethod show = fixture.AddMethod("Show", null, ObjectType);
		string box = Print(null, [Game.Int32], (t, r) => r.Call(0, show, [t.Argument(0, Game.Unit), r.Box(0, Game.Int32, t.Argument(1, Game.Int32), ObjectType)]));
		string unbox = Print(Game.Int32, [ObjectType], (t, r) =>
		{
			Term value = t.Argument(1, ObjectType);
			r.CheckNotNull(0, value);
			r.ThrowIf(0, t.Not(t.IsBoxed(value, Game.Int32)), RuntimeException.InvalidCast);
			return t.Add(r.Load(t.BoxedValueAddress(value, Game.Int32), Game.Int32), t.Constant(1, 32));
		});
		string field = Print(Game.Int32, [ObjectType], (t, r) =>
		{
			Term value = t.Argument(1, ObjectType);
			r.CheckNotNull(0, value);
			r.ThrowIf(0, t.Not(t.IsBoxed(value, Game.Point)), RuntimeException.InvalidCast);
			return r.Load(t.FieldAddress(t.BoxedValueAddress(value, Game.Point), Game.FindField("Point", "Y")), Game.Int32);
		});

		using (Assert.Multiple())
		{
			await Assert.That(box).IsEqualTo("Show(P_0);");
			await Assert.That(unbox).IsEqualTo("return (int)P_0 + 1;");
			await Assert.That(field).IsEqualTo("return ((Point)P_0).Y;");
		}
	}

	[Test]
	public async Task AnExceptionIsThrown()
	{
		TypeDefinition exception = fixture.AddType("Failure", ObjectType.Definition!);
		ManagedMethod constructor = fixture.AddMethod(exception, ".ctor", MethodAttributes.Public, null, Game.Int32);
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms), []);
		Term result = recorder.Allocate(0, constructor.Owner);
		recorder.Call(0, constructor, [result, terms.Constant(3, 32)]);
		LiftedMethod lifted = new(method, terms, [], [new LiftedBlock(0, 0, [], EntryFacts.GetNonNull(method, terms), [], [.. recorder.Effects], BlockExit.Throw(result))]);

		await Assert.That(Print(lifted)).IsEqualTo("throw new Failure(3);");
	}

	/// <summary>
	/// Nothing in C# checks an index without using the element.
	/// </summary>
	[Test]
	public async Task AMethodOfAnEnumIsCalledOnTheValue()
	{
		ManagedType mode = Game.FindType("Mode");
		ManagedMethod toString = Game.AddTextMethods().OfEnum;
		string source = Print(Game.Model.StringType, [mode], (t, r) =>
		{
			Term box = r.Box(0, mode, t.Argument(1, mode), ObjectType);
			return r.Call(0, toString, [box]);
		});

		await Assert.That(source).IsEqualTo("return P_0.ToString();");
	}

	[Test]
	public async Task ACastWhoseResultNobodyUsesIsAStatement()
	{
		ManagedMethod find = fixture.AddMethod("Find", ObjectType);
		string source = Print(null, [], (t, r) =>
		{
			Term found = r.Call(0, find, [t.Argument(0, Game.Unit)])!;
			r.CheckCast(0, found, Game.Unit);
			return null;
		});

		await Assert.That(source).IsEqualTo("object obj = Find();\nUnit unit = (Unit)obj;");
	}

	/// <summary>
	/// The machine code goes on with the object itself, because it knows the type.
	/// </summary>
	[Test]
	public async Task AFailedTestCanBeTheNullReference()
	{
		string source = Print(Game.Int32, [ObjectType], (t, r) =>
		{
			Term value = t.Argument(1, ObjectType);
			r.CheckNotNull(0, t.IfThenElse(t.IsInstance(value, Game.Unit), value, t.Null()));
			return r.Load(t.FieldAddress(value, Game.FindField("Unit", "health")), Game.Int32);
		});

		await Assert.That(source).IsEqualTo("return (P_0 as Unit).health;");
	}

	/// <summary>
	/// <c>target = (Unit)x;</c>: the machine code has the code behind the cast twice, once for null.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ACastWithAWayOfItsOwnForNullIsOneStatement(bool isSame)
	{
		ManagedMethod method = fixture.AddMethod("Run", null, ObjectType);
		TermFactory t = new(EngineLimits.Default);
		Term self = t.Argument(0, Game.Unit);
		Term value = t.Argument(1, ObjectType);
		Term target = t.FieldAddress(self, Game.FindField("Unit", "target"));
		EffectRecorder whenNull = new(t, 1, [self], []);
		whenNull.Store(0, target, Game.Unit, isSame ? t.Null() : self);
		EffectRecorder whenSet = new(t, 2, [self, value], []);
		whenSet.CheckCast(0, value, Game.Unit);
		whenSet.Store(0, target, Game.Unit, value);
		EffectRecorder last = new(t, 3, [self], []);
		last.Call(0, Game.FindMethod("Unit", "Enlist"), [self]);
		string source = Print(new LiftedMethod(method, t, [],
		[
			new LiftedBlock(0, 0, [], [self], [], [], BlockExit.Branch(t.IsZero(value), new BlockEdge(1, []), new BlockEdge(2, []))),
			new LiftedBlock(1, 1, [], [self], [], [.. whenNull.Effects], BlockExit.Jump(new BlockEdge(3, []))),
			new LiftedBlock(2, 2, [], [self, value], [], [.. whenSet.Effects], BlockExit.Jump(new BlockEdge(3, []))),
			new LiftedBlock(3, 3, [], [self], [], [.. last.Effects], BlockExit.Return(null)),
		]));

		await Assert.That(source).IsEqualTo(isSame
			? "target = (Unit)P_0;\nEnlist();"
			: "if (P_0 == null)\n{\ntarget = this;\n}\nelse\n{\ntarget = (Unit)P_0;\n}\nEnlist();");
	}

	/// <summary>
	/// <c>return x;</c>, where null goes through a block of its own to the same place.
	/// </summary>
	[Test]
	public async Task AWayForNullCanMeetTheOtherOneAtItsTarget()
	{
		ManagedMethod method = fixture.AddMethod("Run", ObjectType, ObjectType);
		TermFactory t = new(EngineLimits.Default);
		Term self = t.Argument(0, Game.Unit);
		Term value = t.Argument(1, ObjectType);
		Term result = t.Symbol(2, 0, 64, ObjectType);
		EffectRecorder last = new(t, 2, [self], []);
		last.Call(0, Game.FindMethod("Unit", "Enlist"), [self]);
		string source = Print(new LiftedMethod(method, t, [],
		[
			new LiftedBlock(0, 0, [], [self], [], [], BlockExit.Branch(t.IsZero(value), new BlockEdge(1, []), new BlockEdge(2, [value]))),
			new LiftedBlock(1, 1, [], [self], [], [], BlockExit.Jump(new BlockEdge(2, [t.Null()]))),
			new LiftedBlock(2, 2, [result], [self], [], [.. last.Effects], BlockExit.Return(result)),
		]));

		await Assert.That(source).IsEqualTo("Enlist();\nreturn P_0;");
	}

	/// <summary>
	/// <c>for (int i = 0; i &lt; numbers.Length; i++) { Enlist(); }</c>: the machine code checks the array once, before the loop.
	/// </summary>
	[Test]
	public async Task ACheckBeforeALoopIsDoneWhereTheObjectIsUsed()
	{
		LiftedMethod lifted = CountRounds(true);
		string source = Print(lifted);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("P_0.Length").And.Contains("Enlist();");
			await Assert.That(fixture.FindReason(CountRounds(false))).IsEqualTo(StubReason.NullCheckWithoutSource).Because("nothing uses the array");
		}
	}

	private LiftedMethod CountRounds(bool usesArray)
	{
		ManagedMethod method = fixture.AddMethod("Run", null, Numbers, Game.Int32);
		TermFactory t = new(EngineLimits.Default);
		Term self = t.Argument(0, Game.Unit);
		Term array = t.Argument(1, Numbers);
		Term limit = usesArray ? t.ZeroExtend(t.ArrayLength(array), 32) : t.Argument(2, Game.Int32);
		EffectRecorder first = new(t, 0, [self], []);
		first.CheckNotNull(0, array);
		EffectRecorder body = new(t, 2, [self, array], []);
		body.Call(0, Game.FindMethod("Unit", "Enlist"), [self]);
		Term counter = t.Symbol(1, 0, 32, Game.Int32);
		Term inside = t.Symbol(2, 0, 32, Game.Int32);
		return new LiftedMethod(method, t, [],
		[
			new LiftedBlock(0, 0, [], [self], [], [.. first.Effects], BlockExit.Jump(new BlockEdge(1, [t.Constant(0, 32)]))),
			new LiftedBlock(1, 1, [counter], [self, array], [], [], BlockExit.Branch(t.Less(true, counter, limit), new BlockEdge(2, [counter]), new BlockEdge(3, []))),
			new LiftedBlock(2, 2, [inside], [self, array], [], [.. body.Effects], BlockExit.Jump(new BlockEdge(1, [t.Add(inside, t.Constant(1, 32))]))),
			new LiftedBlock(3, 3, [], [self, array], [], [], BlockExit.Return(null)),
		]);
	}

	[Test]
	public async Task ChecksNeedAnAccess()
	{
		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(fixture.AddMethod("Run", null, Numbers), (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(1, Numbers));
				r.CheckIndex(0, t.Argument(1, Numbers), t.Constant(0, 32));
				return null;
			})).IsNotNull();
			await Assert.That(fixture.FindReason(fixture.AddMethod("Run", Game.Int32, Numbers), (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(1, Numbers));
				return r.Load(t.ElementAddress(t.Argument(1, Numbers), t.Constant(0, 32), Game.Int32), Game.Int32);
			})).IsEqualTo(StubReason.NotExpressible).Because("the instruction checks the index and the machine code does not");
			await Assert.That(fixture.FindReason(fixture.AddMethod("Run", Game.Unit, ObjectType), (t, r) => t.Argument(1, ObjectType))).IsEqualTo(StubReason.NotExpressible).Because("there is no cast");
		}
	}

	private string Print(ManagedType? returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return Print(EmissionFixture.Lift(fixture.AddMethod("Run", returnType, parameters), lift));
	}

	private string Print(LiftedMethod lifted)
	{
		SampleRules rules = new(Game);
		GeneratedBody body = fixture.Generate(lifted);
		CheckResult result = new BodyChecker(Game.Model, new SampleTypeLayout(Game.Model), rules, rules).Check(lifted, body);
		if (!result.IsAccepted)
		{
			throw new InvalidOperationException($"{result.Obligation}: {result.Detail}");
		}
		MethodDefinition method = lifted.Method.Definition;
		new GeneratedBodyImporter().Attach(method, body);
		string source = fixture.PrintType(lifted.Method.Owner, method.Name);
		method.DeclaringType!.Methods.Remove(method);
		return source;
	}
}
