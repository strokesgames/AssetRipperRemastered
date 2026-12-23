using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// By-references in the source code that the decompiler prints.
/// </summary>
internal class ByReferenceTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private ManagedField Health => Game.FindField("Unit", "health");

	private ManagedField Position => Game.FindField("Unit", "position");

	private ManagedField X => Game.FindField("Point", "X");

	private ManagedField Y => Game.FindField("Point", "Y");

	[Test]
	public async Task AMethodOfAStructureUsesItsFields()
	{
		ManagedMethod method = fixture.AddMethod(Game.Point.Definition!, "Grow", MethodAttributes.Public, null, Game.Int32);
		string source = fixture.Print(method, (terms, recorder) =>
		{
			Term self = terms.Argument(0, method.ArgumentTypes[0]);
			recorder.Store(0, terms.FieldAddress(self, X), Game.Int32, terms.Add(recorder.Load(terms.FieldAddress(self, Y), Game.Int32), terms.Argument(1, Game.Int32)));
			return null;
		});

		await Assert.That(source).IsEqualTo("X = Y + P_0;");
	}

	[Test]
	[Arguments("Int32", "P_0 += 1;")]
	[Arguments("Byte", "P_0 += 1;")]
	[Arguments("Int16", "P_0 += 1;")]
	[Arguments("UInt16", "P_0 += 1;")]
	[Arguments("UInt32", "P_0 += 1u;")]
	[Arguments("Int64", "P_0 += 1L;")]
	public async Task AParameterIsReadAndWritten(string type, string expected)
	{
		ManagedType number = Game.Model.GetManagedType(Game.ObjectConstructor.Definition.DeclaringModule!.TopLevelTypes.Single(t => t.Name == type));
		ManagedType reference = Game.Model.GetByReferenceType(number);
		string source = fixture.Print(fixture.AddMethod("Run", null, reference), (terms, recorder) =>
		{
			Term parameter = terms.Argument(1, reference);
			recorder.Store(0, parameter, number, terms.Add(recorder.Load(parameter, number), terms.Constant(1, number.Width)));
			return null;
		});

		await Assert.That(Simplify(source)).IsEqualTo(Simplify(expected));

		// The compiler needs a cast for the small types, and the decompiler has several ways to print it.
		string Simplify(string text)
		{
			return text.Replace("P_0 = (byte)(P_0 + 1)", "P_0 += 1", StringComparison.Ordinal)
				.Replace("P_0 = (short)(P_0 + 1)", "P_0 += 1", StringComparison.Ordinal)
				.Replace("P_0 = (ushort)(P_0 + 1)", "P_0 += 1", StringComparison.Ordinal)
				.Replace("P_0++", "P_0 += 1", StringComparison.Ordinal)
				.Replace("1u", "1", StringComparison.Ordinal)
				.Replace("1L", "1", StringComparison.Ordinal);
		}
	}

	[Test]
	public async Task AReferenceIsReadAndWritten()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Unit);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Unit, reference), (terms, recorder) =>
		{
			Term parameter = terms.Argument(1, reference);
			Term old = recorder.Load(parameter, Game.Unit);
			recorder.Store(0, parameter, Game.Unit, terms.Argument(0, Game.Unit));
			return old;
		});

		await Assert.That(source).IsEqualTo("Unit result = P_0;\nP_0 = this;\nreturn result;");
	}

	/// <summary>
	/// The parameter can lead to the field, so the field has to be read first.
	/// </summary>
	[Test]
	public async Task AStoreThroughAParameterCanChangeAField()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32, reference), (terms, recorder) =>
		{
			Term old = recorder.Load(terms.FieldAddress(terms.Argument(0, Game.Unit), Health), Game.Int32);
			recorder.Store(0, terms.Argument(1, reference), Game.Int32, terms.Int32(5));
			return old;
		});

		await Assert.That(source).IsEqualTo("int result = health;\nP_0 = 5;\nreturn result;");
	}

	[Test]
	public async Task FieldsArePassedByReference()
	{
		ManagedMethod addTo = Game.FindMethod("Unit", "AddTo");
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term other = terms.Argument(1, Game.Unit);
			recorder.CheckNotNull(0, other);
			recorder.Call(0, addTo, [self, terms.FieldAddress(other, Health)]);
			recorder.Call(0, addTo, [self, terms.FieldAddress(terms.FieldAddress(self, Position), Y)]);
			recorder.Call(0, addTo, [self, terms.FieldAddress(null, Game.FindField("Unit", "count"))]);
			return null;
		});

		await Assert.That(source).IsEqualTo("AddTo(ref P_0.health);\nAddTo(ref position.Y);\nAddTo(ref count);");
	}

	[Test]
	public async Task AnArrayElementIsPassedByReference()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		ManagedType points = Game.Model.GetArrayType(Game.Point);
		string source = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Run", null, numbers, points, Game.Int32), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term index = terms.Argument(3, Game.Int32);
			recorder.Call(0, Game.FindMethod("Unit", "AddTo"), [self, GetElement(terms, recorder, terms.Argument(1, numbers), index, Game.Int32)]);
			recorder.Call(0, Game.FindMethod("Point", "GetX"), [GetElement(terms, recorder, terms.Argument(2, points), index, Game.Point)]);
			return null;
		}));

		await Assert.That(source).IsEqualTo("AddTo(ref P_0[P_2]);\nP_1[P_2].GetX();");

		static Term GetElement(TermFactory terms, EffectRecorder recorder, Term array, Term index, ManagedType type)
		{
			recorder.CheckNotNull(0, array);
			recorder.ThrowIf(0, terms.IsOutOfRange(array, index), RuntimeException.IndexOutOfRange);
			return terms.ElementAddress(array, index, type);
		}
	}

	/// <summary><c>if (TryFind(out int result)) { result += 1; AddTo(ref result); } return result;</c></summary>
	[Test]
	public async Task AVariableGoesOnBehindABranch()
	{
		ManagedMethod find = fixture.AddMethod("TryFind", Game.Boolean, Game.Model.GetByReferenceType(Game.Int32));
		find.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "result", ParameterAttributes.Out));
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, Game.Unit);
		Term number = terms.VariableAddress(0, Game.Int32);
		EffectRecorder first = new(terms, 0, [self], []);
		Term isFound = first.Call(0, find, [self, number])!;
		EffectRecorder second = new(terms, 1, [self], []);
		second.Store(0, number, Game.Int32, terms.Add(second.Load(number, Game.Int32), terms.Int32(1)));
		second.Call(0, Game.FindMethod("Unit", "AddTo"), [self, number]);
		EffectRecorder third = new(terms, 2, [self], []);
		LiftedMethod lifted = new(method, terms, [new FrameVariable(0, Game.Int32)],
		[
			new LiftedBlock(0, 0, [], [self], [], [.. first.Effects], BlockExit.Branch(terms.Not(terms.IsZero(isFound)), new BlockEdge(1, []), new BlockEdge(2, []))),
			new LiftedBlock(1, 1, [], [self], [], [.. second.Effects], BlockExit.Jump(new BlockEdge(2, []))),
			new LiftedBlock(2, 2, [], [self], [], [], BlockExit.Return(third.Load(number, Game.Int32))),
		]);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("if (TryFind(out var result))\n{\nresult++;\nAddTo(ref result);\n}\nreturn result;");
	}

	[Test]
	public async Task AByReferenceIsChosen()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		ManagedMethod choose = fixture.AddMethod("Choose", reference, reference, Game.Boolean);
		string returned = fixture.Print(EmissionFixture.Lift(choose, (terms, recorder) => terms.IfThenElse(IsTrue(terms, 2), terms.Argument(1, reference), terms.FieldAddress(terms.Argument(0, Game.Unit), Health))));
		string passed = fixture.Print(EmissionFixture.Lift(fixture.AddMethod("Run", null, reference, Game.Boolean), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			recorder.Call(0, Game.FindMethod("Unit", "AddTo"), [self, terms.IfThenElse(IsTrue(terms, 2), terms.Argument(1, reference), terms.FieldAddress(self, Health))]);
			return null;
		}));

		using (Assert.Multiple())
		{
			await Assert.That(returned).IsEqualTo("return ref !P_1 ? ref health : ref P_0;");
			await Assert.That(passed).IsEqualTo("AddTo(ref !P_1 ? ref health : ref P_0);");
		}

		Term IsTrue(TermFactory terms, int argument) => terms.Not(terms.IsZero(terms.Argument(argument, Game.Boolean)));
	}

	/// <summary>
	/// <c>Meter meter = new Meter(1); return meter.Read();</c> of a structure with a static constructor. Only the IL shows whether that runs
	/// before the constructor: <c>newobj</c> does not run it, and <c>call</c> does.
	/// </summary>
	[Test]
	[Arguments(false, nameof(CilOpCodes.Newobj))]
	[Arguments(true, nameof(CilOpCodes.Call))]
	public async Task AStructureIsConstructedInAVariable(bool isInitialized, string expected)
	{
		TypeDefinition definition = fixture.AddType("Meter", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		MethodAttributes special = MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		fixture.AddMethod(definition, ".cctor", special | MethodAttributes.Static, null);
		fixture.AddField(definition, "value", Game.Int32);
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", special, null, Game.Int32);
		ManagedMethod read = fixture.AddMethod(definition, "Read", MethodAttributes.Public, Game.Int32);
		ManagedType meter = constructor.Owner;
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32);
		LiftedMethod lifted = EmissionFixture.Lift(method, (terms, recorder) =>
		{
			Term variable = terms.VariableAddress(0, meter);
			if (isInitialized)
			{
				recorder.InitializeClass(0, meter);
			}
			recorder.Call(0, constructor, [variable, terms.Int32(1)]);
			recorder.InitializeClass(0, meter);
			return recorder.Call(0, read, [variable]);
		}, null, new SampleTypeLayout(Game.Model));
		lifted = new LiftedMethod(method, lifted.Terms, [new FrameVariable(0, meter)], lifted.Blocks, lifted.Types);
		CilInstruction construction = fixture.Generate(lifted).Body.Instructions.First(i => i.Operand is IMethodDescriptor { Name.Value: ".ctor" });

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(lifted)).IsEqualTo("return new Meter(1).Read();");
			await Assert.That(construction.OpCode.Code.ToString()).IsEqualTo(expected);
		}
	}

	/// <summary><c>int old = health; return Interlocked.CompareExchange(ref health, old + 1, old) == old;</c></summary>
	[Test]
	[Arguments("System.Threading", "int num = health;\nreturn num == Exchange(ref health, num + 1, num);")]
	[Arguments("System", "return health == Exchange(ref health, health + 1, health);")]
	public async Task AValueIsReadOnceIfOtherThreadsCanChangeIt(string name, string expected)
	{
		TypeDefinition interlocked = fixture.AddType("Interlocked", Game.Model.ObjectType.Definition!);
		interlocked.Namespace = name;
		ManagedMethod exchange = fixture.AddMethod(interlocked, "Exchange", MethodAttributes.Public | MethodAttributes.Static, Game.Int32, Game.Model.GetByReferenceType(Game.Int32), Game.Int32, Game.Int32);
		string source = fixture.Print(fixture.AddMethod("Run", Game.Boolean), (terms, recorder) =>
		{
			Term address = terms.FieldAddress(terms.Argument(0, Game.Unit), Health);
			Term old = recorder.Load(address, Game.Int32);
			Term found = recorder.Call(0, exchange, [address, terms.Add(old, terms.Int32(1)), old])!;
			return terms.ZeroExtend(terms.Equal(found, old), 8);
		});

		await Assert.That(source.Replace("Interlocked.", "", StringComparison.Ordinal)).IsEqualTo(expected);
	}

	[Test]
	public async Task AMethodIsCalledOnAStructureInAField()
	{
		ManagedMethod getX = Game.FindMethod("Point", "GetX");
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (terms, recorder) => recorder.Call(0, getX, [terms.FieldAddress(terms.Argument(0, Game.Unit), Position)]));

		await Assert.That(source).IsEqualTo("return position.GetX();");
	}

	[Test]
	public async Task AByReferenceIsReturnedAndUsed()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		ManagedMethod find = fixture.AddMethod("Find", reference);
		string returning = fixture.Print(find, (terms, recorder) => terms.FieldAddress(terms.Argument(0, Game.Unit), Health));
		string calling = fixture.Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			Term found = recorder.Call(0, find, [terms.Argument(0, Game.Unit)])!;
			recorder.Store(0, found, Game.Int32, terms.Int32(7));
			return null;
		});

		using (Assert.Multiple())
		{
			await Assert.That(returning).IsEqualTo("return ref health;");
			await Assert.That(calling).IsEqualTo("Find() = 7;");
		}
	}

	[Test]
	public async Task OnlyAConstructorPassesAReadonlyFieldByReference()
	{
		TypeDefinition tower = fixture.AddType("Tower", Game.Unit.Definition!.BaseType!);
		ManagedType towerType = Game.Model.GetManagedType(tower);
		ManagedField height = fixture.AddField(tower, "height", Game.Int32, FieldAttributes.Public | FieldAttributes.InitOnly);
		ManagedField corner = fixture.AddField(tower, "corner", Game.Point, FieldAttributes.Public | FieldAttributes.InitOnly);
		ManagedMethod method = fixture.AddMethod(tower, "Run", MethodAttributes.Public, null, Game.Unit);
		ManagedMethod addTo = Game.FindMethod("Unit", "AddTo");
		ManagedMethod getX = Game.FindMethod("Point", "GetX");

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(addTo, t => [t.Argument(1, Game.Unit), t.FieldAddress(t.Argument(0, towerType), height)])).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(FindReason(getX, t => [t.FieldAddress(t.Argument(0, towerType), corner)])).IsEqualTo(StubReason.InaccessibleMember).Because("C# would call the method on a copy");
			MarkReadOnly(getX.Definition);
			await Assert.That(FindReason(getX, t => [t.FieldAddress(t.Argument(0, towerType), corner)])).IsNull();
		}

		StubReason? FindReason(ManagedMethod callee, Func<TermFactory, Term[]> getArguments)
		{
			return fixture.FindReason(method, (terms, recorder) =>
			{
				recorder.CheckNotNull(0, terms.Argument(1, Game.Unit));
				recorder.Call(0, callee, [.. getArguments(terms)]);
				recorder.Call(0, Game.FindMethod("Unit", "Enlist"), [terms.Argument(1, Game.Unit)]);
				return null;
			}) is { } reason && reason is not StubReason.NullCheckWithoutSource ? reason : null;
		}
	}

	[Test]
	public async Task AVariableIsPassedByReference()
	{
		string source = PrintWithVariables(fixture.AddMethod("Run", Game.Int32), [Game.Int32], (terms, recorder) =>
		{
			Term number = terms.VariableAddress(0, Game.Int32);
			recorder.Store(0, number, Game.Int32, terms.Int32(5));
			recorder.Call(0, Game.FindMethod("Unit", "AddTo"), [terms.Argument(0, Game.Unit), number]);
			return terms.Add(recorder.Load(number, Game.Int32), terms.Int32(1));
		});

		await Assert.That(source).IsEqualTo("int num = 5;\nAddTo(ref num);\nreturn num + 1;");
	}

	[Test]
	public async Task AVariableCanBeAnOutArgument()
	{
		ManagedMethod find = fixture.AddMethod("TryFind", Game.Boolean, Game.Model.GetByReferenceType(Game.Int32));
		find.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "result", ParameterAttributes.Out));
		string source = PrintWithVariables(fixture.AddMethod("Run", Game.Int32), [Game.Int32], (terms, recorder) =>
		{
			Term number = terms.VariableAddress(0, Game.Int32);
			recorder.Call(0, find, [terms.Argument(0, Game.Unit), number]);
			return recorder.Load(number, Game.Int32);
		});

		await Assert.That(source).IsEqualTo("TryFind(out var result);\nreturn result;");
	}

	[Test]
	public async Task AStructureVariableIsFilledAndUsed()
	{
		string source = PrintWithVariables(fixture.AddMethod("Run", Game.Int32), [Game.Point], (terms, recorder) =>
		{
			Term point = terms.VariableAddress(0, Game.Point);
			recorder.Store(0, terms.FieldAddress(point, X), Game.Int32, terms.Int32(1));
			recorder.Store(0, terms.FieldAddress(point, Y), Game.Int32, terms.Int32(2));
			recorder.Call(0, Game.FindMethod("Point", "GetX"), [point]);
			return recorder.Load(terms.FieldAddress(point, Y), Game.Int32);
		});

		await Assert.That(source).IsEqualTo("Point point = default;\npoint.X = 1;\npoint.Y = 2;\npoint.GetX();\nreturn point.Y;");
	}

	private string PrintWithVariables(ManagedMethod method, ManagedType[] variables, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		LiftedMethod lifted = EmissionFixture.Lift(method, lift);
		lifted = new LiftedMethod(method, lifted.Terms, [.. variables.Select((t, i) => new FrameVariable(i, t))], lifted.Blocks);
		GeneratedBody body = fixture.Generate(lifted);
		SampleRules rules = new(Game);
		CheckResult result = new BodyChecker(Game.Model, new SampleTypeLayout(Game.Model), rules, rules).Check(lifted, body);
		if (!result.IsAccepted)
		{
			throw new InvalidOperationException($"{result.Obligation}: {result.Detail}");
		}
		new GeneratedBodyImporter().Attach(method.Definition, body);
		return fixture.PrintType(method.Owner, method.Name);
	}

	private void MarkReadOnly(MethodDefinition method)
	{
		ModuleDefinition core = Game.ObjectConstructor.Definition.DeclaringModule!;
		TypeDefinition attribute = new("System.Runtime.CompilerServices", "IsReadOnlyAttribute", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		MethodDefinition constructor = new(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(core.CorLibTypeFactory.Void));
		attribute.Methods.Add(constructor);
		core.TopLevelTypes.Add(attribute);
		method.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature()));
	}
}
