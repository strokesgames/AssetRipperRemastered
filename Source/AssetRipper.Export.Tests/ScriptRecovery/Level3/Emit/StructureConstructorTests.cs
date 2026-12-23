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
/// Structures whose parts the machine code computes one by one, although the source calls a constructor.
/// </summary>
internal class StructureConstructorTests
{
	private readonly EmissionFixture fixture = new();
	private readonly SampleTypeLayout layout;
	private readonly ManagedType cell;
	private readonly ManagedField row;
	private readonly ManagedField column;

	/// <summary>
	/// <c>public struct Cell { private int row; private int column; }</c>
	/// </summary>
	public StructureConstructorTests()
	{
		layout = new SampleTypeLayout(Game.Model);
		TypeDefinition definition = fixture.AddType("Cell", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		cell = Game.Model.GetManagedType(definition);
		row = fixture.AddField(definition, "row", Game.Int32, FieldAttributes.Private);
		column = fixture.AddField(definition, "column", Game.Int32, FieldAttributes.Private);
	}

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task PartsBecomeArguments()
	{
		DefineConstructor((t, r, a) => t.Subtract(a[1], t.Constant(1, 32)), (t, r, a) => a[0], Game.Int32, Game.Int32);
		string source = Print(cell, [Game.Int32], (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]));

		await Assert.That(source).IsEqualTo("return new Cell(4, P_0 + 1);");
	}

	/// <summary>
	/// A constructor that copies a structure would need the structure that it makes.
	/// </summary>
	[Test]
	public async Task ACopyIsNotMadeOfItself()
	{
		DefineConstructor((t, r, a) => t.Member(a[0], 0, Game.Int32), (t, r, a) => t.Member(a[0], 1, Game.Int32), cell);
		StubReason? reason = fixture.FindReason(EmissionFixture.Lift(fixture.AddMethod("Run", cell, Game.Int32), (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]), null, layout));
		DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32);
		string source = Print(cell, [Game.Int32], (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]));

		using (Assert.Multiple())
		{
			await Assert.That(reason).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(source).IsEqualTo("return new Cell(P_0, 4);");
		}
	}

	/// <summary>
	/// All of them give the same structure.
	/// </summary>
	[Test]
	public async Task TheConstructorWithTheMostParametersSaysTheMost()
	{
		DefineConstructor((t, r, a) => a[0], (t, r, a) => t.Constant(0, 32), Game.Int32);
		DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32);
		string source = Print(cell, [Game.Int32], (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(0, 32)]));
		string zero = Print(cell, [], (t, r) => t.Aggregate(cell, [t.Constant(0, 32), t.Constant(0, 32)]));

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("return new Cell(P_0, 0);");
			await Assert.That(zero).IsEqualTo("return default;");
		}
	}

	/// <summary>
	/// <c>public struct Area { public Cell start; public Area(Cell start) { ... } }</c>
	/// </summary>
	[Test]
	public async Task AStructureInsideOfAnotherIsConstructedToo()
	{
		DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32);
		TypeDefinition definition = fixture.AddType("Area", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType area = Game.Model.GetManagedType(definition);
		ManagedField start = fixture.AddField(definition, "start", cell, FieldAttributes.Private);
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", MethodAttributes.Public, null, cell);
		fixture.Meanings[constructor] = new CalleeMeaning(EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, constructor.ArgumentTypes[0]), start);
			r.Store(0, t.FieldAddress(address, row), Game.Int32, t.Member(t.Argument(1, cell), 0, Game.Int32));
			r.Store(0, t.FieldAddress(address, column), Game.Int32, t.Member(t.Argument(1, cell), 1, Game.Int32));
			return null;
		}, null, layout));
		string source = Print(area, [Game.Int32], (t, r) => t.Aggregate(area, [t.Constant(1, 32), t.Argument(1, Game.Int32)]));

		await Assert.That(source).IsEqualTo("return new Area(new Cell(1, P_0));");
	}

	/// <summary>
	/// <c>public struct Area { private Cell start; public Area(in Cell start) { ... } }</c>. The method has the structure, but no variable for
	/// it, so there is no address for the constructor.
	/// </summary>
	[Test]
	public async Task AConstructorThatNeedsAnAddressIsNoWayToWriteIt()
	{
		TypeDefinition definition = fixture.AddType("Area", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType area = Game.Model.GetManagedType(definition);
		ManagedField start = fixture.AddField(definition, "start", cell, FieldAttributes.Private);
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", MethodAttributes.Public, null, Game.Model.GetByReferenceType(cell));
		fixture.Meanings[constructor] = new CalleeMeaning(EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, constructor.ArgumentTypes[0]), start);
			Term source = t.Argument(1, constructor.ArgumentTypes[1]);
			Term[] values = [r.Load(t.FieldAddress(source, row), Game.Int32), r.Load(t.FieldAddress(source, column), Game.Int32)];
			r.Store(0, t.FieldAddress(address, row), Game.Int32, values[0]);
			r.Store(0, t.FieldAddress(address, column), Game.Int32, values[1]);
			return null;
		}, null, layout));
		StubReason? reason = fixture.FindReason(EmissionFixture.Lift(fixture.AddMethod("Run", area, cell),
			(t, r) => t.Aggregate(area, [t.Member(t.Argument(1, cell), 0, Game.Int32), t.Member(t.Argument(1, cell), 1, Game.Int32)]), null, layout));

		await Assert.That(reason).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// A constructor that is private, calls something or can give other parts than these is no way to write it.
	/// </summary>
	[Test]
	public async Task OtherConstructorsAreNoSolution()
	{
		DefineConstructor((t, r, a) => a[0], (t, r, a) => t.Constant(9, 32), Game.Int32);
		DefineConstructor((t, r, a) => a[0], (t, r, a) => r.Call(0, Game.FindMethod("Unit", "GetHealth"), [a[1]])!, Game.Int32, Game.Unit);
		DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32).Definition.Attributes = MethodAttributes.Private | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		StubReason? reason = fixture.FindReason(EmissionFixture.Lift(fixture.AddMethod("Run", cell, Game.Int32), (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]), null, layout));

		await Assert.That(reason).IsEqualTo(StubReason.InaccessibleMember);
	}

	/// <summary>
	/// <c>new Cell(row, other.Column)</c> could also be <c>new Cell(row, other.Column) + new Cell(0, 0)</c>, over and over again.
	/// </summary>
	[Test]
	public async Task AnOperatorThatChangesNothingIsNotUsed()
	{
		DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32);
		ManagedMethod add = fixture.AddMethod(cell.Definition!, "op_Addition", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, cell, cell, cell);
		fixture.Meanings[add] = new CalleeMeaning(EmissionFixture.Lift(add, (t, r) => t.Aggregate(cell, [.. Enumerable.Range(0, 2).Select(i => t.Add(t.Member(t.Argument(0, cell), i, Game.Int32), t.Member(t.Argument(1, cell), i, Game.Int32)))]), null, layout));
		ManagedMethod getter = fixture.AddMethod(cell.Definition!, "GetColumn", MethodAttributes.Public, Game.Int32);
		fixture.Meanings[getter] = new CalleeMeaning(EmissionFixture.Lift(getter, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getter.ArgumentTypes[0]), column), Game.Int32), null, layout));
		string source = Print(cell, [Game.Int32, cell], (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Member(t.Argument(2, cell), 1, Game.Int32)]));
		string sum = Print(cell, [cell, cell], (t, r) => t.Aggregate(cell, [.. Enumerable.Range(0, 2).Select(i => t.Add(t.Member(t.Argument(1, cell), i, Game.Int32), t.Member(t.Argument(2, cell), i, Game.Int32)))]));

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("return new Cell(P_0, P_1.GetColumn());");
			await Assert.That(sum).IsEqualTo("return P_0 + P_1;");
		}
	}

	/// <summary>
	/// <c>public struct Order { public int Amount { get; set; } public int Price { get; } public Order(int price) { ... } }</c>
	/// </summary>
	[Test]
	public async Task PropertiesOfStructuresAreUsedLikeInTheSource()
	{
		TypeDefinition definition = fixture.AddType("Order", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType order = Game.Model.GetManagedType(definition);
		ManagedField amount = fixture.AddProperty(definition, "Amount", Game.Int32);
		ManagedField price = fixture.AddProperty(definition, "Price", Game.Int32, hasSetter: false);
		foreach ((string name, ManagedField field) in new[] { ("get_Amount", amount), ("get_Price", price) })
		{
			ManagedMethod getter = Game.Model.GetManagedMethod(definition.Methods.Single(m => m.Name == name));
			fixture.Meanings[getter] = new CalleeMeaning(EmissionFixture.Lift(getter, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getter.ArgumentTypes[0]), field), Game.Int32), null, layout));
		}
		ManagedMethod setter = Game.Model.GetManagedMethod(definition.Methods.Single(m => m.Name == "set_Amount"));
		fixture.Meanings[setter] = new CalleeMeaning(EmissionFixture.Lift(setter, (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, setter.ArgumentTypes[0]), amount), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		}, null, layout));
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", MethodAttributes.Public, null, Game.Int32);
		string filled = Print(order, [Game.Int32], (t, r) => t.Aggregate(order, [t.Argument(1, Game.Int32), t.Constant(0, 32)]));
		string read = Print(Game.Int32, [order], (t, r) => t.Multiply(t.Member(t.Argument(1, order), 0, Game.Int32), t.Member(t.Argument(1, order), 1, Game.Int32)));
		StubReason? impossible = fixture.FindReason(EmissionFixture.Lift(fixture.AddMethod("Run", order, Game.Int32), (t, r) => t.Aggregate(order, [t.Constant(0, 32), t.Argument(1, Game.Int32)]), null, layout));
		LiftedMethod construct = EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term self = t.Argument(0, constructor.ArgumentTypes[0]);
			r.Store(0, t.FieldAddress(self, amount), Game.Int32, t.Constant(1, 32));
			r.Store(0, t.FieldAddress(self, price), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		}, null, layout);
		GeneratedBody body = fixture.Generate(construct);
		CheckResult result = fixture.Check(construct, body);

		using (Assert.Multiple())
		{
			await Assert.That(filled).IsEqualTo("return new Order\n{\nAmount = P_0\n};");
			await Assert.That(read).IsEqualTo("return P_0.Amount * P_0.Price;");
			await Assert.That(impossible).IsEqualTo(StubReason.CompilerGeneratedMember).Because("nobody can change the price outside of the constructor");
			await Assert.That(result.IsAccepted).IsTrue().Because($"{result.Obligation} {result.Detail}");
			await Assert.That(body.Body.LocalVariables.Count).IsEqualTo(0).Because("a constructor gives its fields their values one by one");
		}
	}

	/// <summary>
	/// <c>public Cell(Cell other)</c> would need the structure itself, and that again the same constructor.
	/// </summary>
	[Test]
	public async Task AConstructorThatCopiesIsNoSolution()
	{
		DefineConstructor((t, r, a) => t.Member(a[0], 0, Game.Int32), (t, r, a) => t.Member(a[0], 1, Game.Int32), cell);
		StubReason? reason = fixture.FindReason(EmissionFixture.Lift(fixture.AddMethod("Run", cell, Game.Int32), (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]), null, layout));

		await Assert.That(reason).IsEqualTo(StubReason.InaccessibleMember);
	}

	[Test]
	public async Task AWrongConstructorIsRefused()
	{
		MethodDefinition both = DefineConstructor((t, r, a) => a[0], (t, r, a) => a[1], Game.Int32, Game.Int32).Definition;
		MethodDefinition turned = DefineConstructor((t, r, a) => t.Truncate(a[1], 32), (t, r, a) => a[0], Game.Int32, Game.Int64).Definition;
		MethodDefinition half = DefineConstructor((t, r, a) => a[0], null, Game.Int32).Definition;
		MethodDefinition calling = DefineConstructor((t, r, a) => a[0], (t, r, a) =>
		{
			r.Call(0, Game.FindMethod("Unit", "Tick"), [t.Argument(0, Game.Unit)]);
			return a[1];
		}, Game.Int32, Game.Int32, Game.Int32).Definition;
		MethodDefinition unknown = fixture.AddMethod(cell.Definition!, ".ctor", MethodAttributes.Public, null, Game.Int32, Game.Int32, Game.Int64).Definition;
		LiftedMethod method = EmissionFixture.Lift(fixture.AddMethod("Run", cell, Game.Int32), (t, r) => t.Aggregate(cell, [t.Argument(1, Game.Int32), t.Constant(4, 32)]), null, layout);
		CilInstruction argument = new(CilOpCodes.Ldarg_1);
		CilInstruction number = new(CilOpCodes.Ldc_I4_4);

		using (Assert.Multiple())
		{
			await Assert.That(Check([2], argument, number, new(CilOpCodes.Newobj, both), new(CilOpCodes.Ret))).IsEqualTo("None");
			await Assert.That(Check([3], number, argument, new(CilOpCodes.Conv_I8), new(CilOpCodes.Newobj, turned), new(CilOpCodes.Ret))).IsEqualTo("None");
			await Assert.That(Check([2], number, argument, new(CilOpCodes.Newobj, both), new(CilOpCodes.Ret))).IsEqualTo("SameResult").Because("the arguments are exchanged");
			await Assert.That(Check([3], argument, number, new(CilOpCodes.Conv_I8), new(CilOpCodes.Newobj, turned), new(CilOpCodes.Ret))).IsEqualTo("SameResult").Because("it has its parameters the other way round");
			await Assert.That(Check([1], argument, new(CilOpCodes.Newobj, half), new(CilOpCodes.Ret))).IsEqualTo("SameResult").Because("the other part is zero");
			await Assert.That(Check([], argument, number, new(CilOpCodes.Newobj, both), new(CilOpCodes.Ret))).IsNotEqualTo("None").Because("nothing says that the constructor is only its code");
			await Assert.That(Check([3], argument, number, number, new(CilOpCodes.Newobj, calling), new(CilOpCodes.Ret))).IsNotEqualTo("None").Because("it calls something");
			await Assert.That(Check([4], argument, number, number, new(CilOpCodes.Conv_I8), new(CilOpCodes.Newobj, unknown), new(CilOpCodes.Ret))).IsNotEqualTo("None").Because("nobody knows what it does");
			await Assert.That(Check([2, 5], argument, number, new(CilOpCodes.Newobj, both), number, number, new(CilOpCodes.Newobj, both), new(CilOpCodes.Ret))).IsNotEqualTo("None").Because("it returns the other one");
		}

		string Check(int[] inlined, params CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.Instructions.AddRange(code.Select(i => new CilInstruction(i.OpCode, i.Operand)));
			try
			{
				return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [.. inlined]))).Obligation.ToString();
			}
			catch (StubException exception)
			{
				return exception.Reason.ToString();
			}
		}
	}

	/// <summary>
	/// Adds a constructor that gives the two fields a value.
	/// </summary>
	private ManagedMethod DefineConstructor(Func<TermFactory, EffectRecorder, ImmutableArray<Term>, Term> getRow, Func<TermFactory, EffectRecorder, ImmutableArray<Term>, Term>? getColumn, params ManagedType[] parameters)
	{
		ManagedMethod constructor = fixture.AddMethod(cell.Definition!, ".ctor", MethodAttributes.Public, null, parameters);
		fixture.Meanings[constructor] = new CalleeMeaning(EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term self = t.Argument(0, constructor.ArgumentTypes[0]);
			ImmutableArray<Term> arguments = [.. parameters.Select((p, i) => t.Argument(i + 1, p))];
			r.Store(0, t.FieldAddress(self, row), Game.Int32, getRow(t, r, arguments));
			if (getColumn is not null)
			{
				r.Store(0, t.FieldAddress(self, column), Game.Int32, getColumn(t, r, arguments));
			}
			return null;
		}, null, layout));
		return constructor;
	}

	private string Print(ManagedType returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return fixture.Print(EmissionFixture.Lift(fixture.AddMethod($"Run{Game.Unit.Definition!.Methods.Count}", returnType, parameters), lift, null, layout));
	}
}
