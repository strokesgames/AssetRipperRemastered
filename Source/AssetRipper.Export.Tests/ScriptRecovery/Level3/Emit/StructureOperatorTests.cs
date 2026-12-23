using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Calculations with whole structures, of which the machine code only has those with the parts.
/// </summary>
internal class StructureOperatorTests
{
	private const MethodAttributes Operator = MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName;

	private readonly EmissionFixture fixture = new();
	private readonly SampleTypeLayout layout;
	private readonly ManagedType arrow;

	/// <summary>
	/// <c>public struct Arrow { public float x; public float y; public float z; }</c> with the operators of <c>Vector3</c>.
	/// </summary>
	public StructureOperatorTests()
	{
		layout = new SampleTypeLayout(Game.Model);
		TypeDefinition definition = fixture.AddType("Arrow", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		arrow = Game.Model.GetManagedType(definition);
		ManagedField[] fields = [.. new[] { "x", "y", "z" }.Select(n => fixture.AddField(definition, n, Game.Single))];
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", MethodAttributes.Public, null, Game.Single, Game.Single, Game.Single);
		fixture.Meanings[constructor] = new CalleeMeaning(EmissionFixture.Lift(constructor, (t, r) =>
		{
			for (int i = 0; i < fields.Length; i++)
			{
				r.Store(0, t.FieldAddress(t.Argument(0, constructor.ArgumentTypes[0]), fields[i]), Game.Single, t.Argument(i + 1, Game.Single));
			}
			return null;
		}, null, layout));
		Define("op_Addition", [arrow, arrow], (t, i) => Compute(t, TermKind.FloatAdd, Part(t, 0, i), Part(t, 1, i)));
		Define("op_Subtraction", [arrow, arrow], (t, i) => Compute(t, TermKind.FloatSubtract, Part(t, 0, i), Part(t, 1, i)));
		Define("op_Multiply", [Game.Single, arrow], (t, i) => Compute(t, TermKind.FloatMultiply, t.Argument(0, Game.Single), Part(t, 1, i)));
		Define("op_Multiply", [arrow, Game.Single], (t, i) => Compute(t, TermKind.FloatMultiply, Part(t, 0, i), t.Argument(1, Game.Single)));
		Define("op_Division", [arrow, Game.Single], (t, i) => Compute(t, TermKind.FloatDivide, Part(t, 0, i), t.Argument(1, Game.Single)));
		Define("op_UnaryNegation", [arrow], (t, i) => t.Xor(Part(t, 0, i), t.Constant(0x80000000, 32)));
	}

	private SampleGame Game => fixture.Game;

	[Test]
	public async Task CalculationsWithAllPartsAreOperators()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatAdd, Part(t, 1, i), Part(t, 2, i)))).IsEqualTo("return P_0 + P_1;");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatSubtract, Part(t, 2, i), Part(t, 1, i)))).IsEqualTo("return P_1 - P_0;");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatMultiply, Number(t), Part(t, 1, i)))).IsEqualTo("return P_0 * P_2;");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatDivide, Part(t, 1, i), Number(t)))).IsEqualTo("return P_0 / P_2;");
			await Assert.That(Print((t, i) => t.Xor(Part(t, 1, i), t.Constant(0x80000000, 32)))).IsEqualTo("return -P_0;");
		}
	}

	/// <summary>
	/// The operands of sums and products have no order in the terms, and every part can have another one.
	/// </summary>
	[Test]
	public async Task OperatorsCanBeInsideOfOthers()
	{
		string source = Print((t, i) =>
		{
			Term step = Compute(t, TermKind.FloatMultiply, Part(t, 2, i), Number(t));
			return i == 1 ? Compute(t, TermKind.FloatAdd, step, Part(t, 1, i)) : Compute(t, TermKind.FloatAdd, Part(t, 1, i), step);
		});

		await Assert.That(source).IsEqualTo("return P_0 + P_1 * P_2;");
	}

	/// <summary>
	/// <c>a - b * 3 - b * 4 - ..</c>: every level tries its operands, but only once.
	/// </summary>
	[Test]
	public async Task ALongSumIsNotTooMuchWork()
	{
		const int Count = 24;
		string source = Print((t, i) =>
		{
			Term sum = Part(t, 1, i);
			for (int n = 0; n < Count; n++)
			{
				sum = Compute(t, TermKind.FloatSubtract, sum, Compute(t, TermKind.FloatMultiply, Part(t, 2, i), Float(t, n + 3)));
			}
			return sum;
		});

		await Assert.That(source).IsEqualTo($"return P_0{string.Concat(Enumerable.Range(3, Count).Select(n => $" - P_1 * {n}f"))};");
	}

	[Test]
	public async Task AConstantCanBeOneOperand()
	{
		string source = Print((t, i) => Compute(t, TermKind.FloatAdd, Part(t, 1, i), Float(t, i + 1)));

		await Assert.That(source).IsEqualTo("return P_0 + new Arrow(1f, 2f, 3f);");
	}

	/// <summary>
	/// Nobody has put structures together only to calculate with them.
	/// </summary>
	[Test]
	public async Task OtherCalculationsStayInTheConstructor()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Print((t, i) => i == 0 ? Compute(t, TermKind.FloatAdd, Part(t, 1, i), Part(t, 2, i)) : Part(t, 1, i))).IsEqualTo("return new Arrow(P_0.x + P_1.x, P_0.y, P_0.z);");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatAdd, Part(t, 1, (i + 1) % 3), Part(t, 2, i)))).IsEqualTo("return new Arrow(P_0.y + P_1.x, P_0.z + P_1.y, P_0.x + P_1.z);").Because("the parts are in another order");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatMultiply, Part(t, 1, i), Part(t, 2, i)))).IsEqualTo("return new Arrow(P_0.x * P_1.x, P_0.y * P_1.y, P_0.z * P_1.z);").Because("there is no such operator");
			await Assert.That(Print((t, i) => Compute(t, TermKind.FloatMultiply, Part(t, 1, i), Part(t, 2, 0)))).IsEqualTo("return P_0 * P_1.x;");
		}
	}

	/// <summary>
	/// The checker computes the operator itself.
	/// </summary>
	[Test]
	public async Task AnotherOperatorIsRefused()
	{
		ManagedMethod run = fixture.AddMethod("Run", arrow, arrow, arrow, Game.Single);
		LiftedMethod method = Lift(run, (t, i) => Compute(t, TermKind.FloatSubtract, Part(t, 1, i), Part(t, 2, i)));
		MethodDefinition[] operators = [.. arrow.Definition!.Methods.Where(m => m.IsSpecialName && m.IsStatic)];
		MethodDefinition subtract = operators.Single(m => m.Name == "op_Subtraction");
		MethodDefinition add = operators.Single(m => m.Name == "op_Addition");
		MethodDefinition scale = operators.First(m => m.Name == "op_Multiply" && m.Signature!.ParameterTypes[0].FullName == arrow.Signature.FullName);

		using (Assert.Multiple())
		{
			await Assert.That(Check([CilOpCodes.Ldarg_1, CilOpCodes.Ldarg_2], subtract, true)).IsEqualTo("None");
			await Assert.That(Check([CilOpCodes.Ldarg_1, CilOpCodes.Ldarg_2], subtract, false)).IsNotEqualTo("None").Because("the machine code has no call");
			await Assert.That(Check([CilOpCodes.Ldarg_2, CilOpCodes.Ldarg_1], subtract, true)).IsNotEqualTo("None").Because("the operands are exchanged");
			await Assert.That(Check([CilOpCodes.Ldarg_1, CilOpCodes.Ldarg_1], subtract, true)).IsNotEqualTo("None").Because("it is the same operand twice");
			await Assert.That(Check([CilOpCodes.Ldarg_1, CilOpCodes.Ldarg_2], add, true)).IsNotEqualTo("None").Because("it is a sum");
			await Assert.That(Check([CilOpCodes.Ldarg_1, CilOpCodes.Ldarg_3], scale, true)).IsNotEqualTo("None").Because("it is a product");
		}

		string Check(CilOpCode[] load, MethodDefinition called, bool isInlined)
		{
			CilMethodBody body = new();
			body.Instructions.AddRange(load.Select(o => new CilInstruction(o)));
			body.Instructions.Add(CilOpCodes.Call, called);
			body.Instructions.Add(CilOpCodes.Ret);
			return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], isInlined ? [load.Length] : []))).Obligation.ToString();
		}
	}

	private static Term Compute(TermFactory terms, TermKind kind, Term a, Term b)
	{
		return terms.FloatOperation(kind, a, b);
	}

	private Term Part(TermFactory terms, int argument, int part)
	{
		return terms.Member(terms.Argument(argument, arrow), part, Game.Single);
	}

	private Term Number(TermFactory terms)
	{
		return terms.Argument(3, Game.Single);
	}

	private static Term Float(TermFactory terms, float value)
	{
		return terms.Constant(BitConverter.SingleToUInt32Bits(value), 32);
	}

	private void Define(string name, ManagedType[] parameters, Func<TermFactory, int, Term> compute)
	{
		ManagedMethod method = fixture.AddMethod(arrow.Definition!, name, Operator, arrow, parameters);
		fixture.Meanings[method] = new CalleeMeaning(Lift(method, compute));
	}

	private string Print(Func<TermFactory, int, Term> compute)
	{
		return fixture.Print(Lift(fixture.AddMethod($"Run{Game.Unit.Definition!.Methods.Count}", arrow, arrow, arrow, Game.Single), compute));
	}

	private LiftedMethod Lift(ManagedMethod method, Func<TermFactory, int, Term> compute)
	{
		return EmissionFixture.Lift(method, (t, r) => t.Aggregate(arrow, [.. Enumerable.Range(0, 3).Select(i => compute(t, i)).ToImmutableArray()]), null, layout);
	}
}
