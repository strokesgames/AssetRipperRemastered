using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The object for the variables of lambda expressions in an iterator, which has it in a field.
/// </summary>
internal class HoistedClosureTests
{
	private readonly SampleIterator iterator = new();
	private readonly ManagedField hoisted;
	private readonly ManagedField amount;
	private readonly ManagedMethod constructor;
	private readonly CilLocalVariable local;

	public HoistedClosureTests()
	{
		TypeDefinition closure = iterator.Fixture.AddType("<>c__DisplayClass5_0", iterator.Game.Scripts.CorLibTypeFactory.Object.Type, TypeAttributes.NestedPrivate | TypeAttributes.Sealed, iterator.Game.Unit.Definition);
		ManagedType type = iterator.Game.Model.GetManagedType(closure);
		amount = iterator.Fixture.AddField(closure, "amount", iterator.Game.Int32);
		constructor = iterator.Fixture.AddMethod(closure, ".ctor", MethodAttributes.Public, null);
		hoisted = iterator.Fixture.AddField(iterator.States.Definition!, "<>8__1", type, FieldAttributes.Private);
		local = new CilLocalVariable(type.Signature);
	}

	/// <summary>
	/// <c>local = new Closure(); this.field = local; local.amount = 3;</c> becomes <c>this.field = new Closure(); this.field.amount = 3;</c>.
	/// </summary>
	[Test]
	public async Task EveryUseGoesThroughTheField()
	{
		CilInstruction create = new InlinedCall(CilOpCodes.Newobj, constructor.Definition);
		CilInstruction use = new(CilOpCodes.Ldloc, local);
		CilInstruction call = new InlinedCall(CilOpCodes.Call, iterator.MoveNext.Definition);
		CilInstruction[] code =
		[
			new(CilOpCodes.Br, new CilInstructionLabel(create)), create, new(CilOpCodes.Stloc, local),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc, local), new(CilOpCodes.Stfld, hoisted.Definition),
			new(CilOpCodes.Br, new CilInstructionLabel(use)), use, new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stfld, amount.Definition),
			call, new(CilOpCodes.Ret),
		];
		GeneratedBody body = Create(code, [new CutPoint(0, 0, []), new CutPoint(1, 1, []), new CutPoint(2, 7, [new LocalBinding(0, null!), new LocalBinding(1, null!)])], [1, 10]);

		GeneratedBody result = HoistedClosures.Apply(body);

		using (Assert.Multiple())
		{
			await Assert.That(result.Body.Instructions.Select(i => i.OpCode.Mnemonic)).IsEquivalentTo(
				["br", "ldarg.0", "newobj", "stfld", "br", "ldarg.0", "ldfld", "ldc.i4.3", "stfld", "call", "ret"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(((CilInstructionLabel)result.Body.Instructions[0].Operand!).Instruction).IsSameReferenceAs(result.Body.Instructions[1]);
			await Assert.That(((CilInstructionLabel)result.Body.Instructions[4].Operand!).Instruction).IsSameReferenceAs(result.Body.Instructions[5]);
			await Assert.That(result.Witness.InlinedCalls.ToArray()).IsEquivalentTo([2, 9], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(result.Witness.CutPoints.Select(c => c.Instruction)).IsEquivalentTo([0, 1, 5], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(result.Witness.CutPoints[2].Locals.Select(l => l.Local)).IsEquivalentTo([1]).Because("nothing is in the old local any more");
			await Assert.That(ClosureRules.FindProblem(result.Body)).IsNull();
		}
	}

	/// <summary>
	/// A local that can have another object stays, and the rules for closures refuse it.
	/// </summary>
	[Test]
	public async Task ALocalWithTwoObjectsStays()
	{
		CilInstruction[] start = [new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stloc, local), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc, local), new(CilOpCodes.Stfld, hoisted.Definition)];
		GeneratedBody twice = Create([.. start, new(CilOpCodes.Ldnull), new(CilOpCodes.Stloc, local), new(CilOpCodes.Ret)], [], []);
		GeneratedBody address = Create([.. start.Select(i => new CilInstruction(i.OpCode, i.Operand)), new(CilOpCodes.Ldloca, local), new(CilOpCodes.Pop), new(CilOpCodes.Ret)], [], []);

		using (Assert.Multiple())
		{
			await Assert.That(HoistedClosures.Apply(twice)).IsSameReferenceAs(twice);
			await Assert.That(HoistedClosures.Apply(address)).IsSameReferenceAs(address);
			await Assert.That(ClosureRules.FindProblem(twice.Body)).IsNotNull();
			await Assert.That(ClosureRules.FindProblem(address.Body)).IsNotNull();
		}
	}

	/// <summary>
	/// The decompiler makes a variable of the field, which only works if the source could have written every use.
	/// </summary>
	[Test]
	public async Task OtherUsesOfTheFieldAreRefused()
	{
		CilInstruction[] create = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stfld, hoisted.Definition)];
		CilInstruction[] load = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, hoisted.Definition)];
		CilInstruction end = new(CilOpCodes.Ret);

		using (Assert.Multiple())
		{
			await Assert.That(FindProblem([.. create, .. load, new(CilOpCodes.Ldfld, amount.Definition), new(CilOpCodes.Pop), end])).IsNull();
			await Assert.That(FindProblem([.. create, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Stfld, hoisted.Definition), end])).IsNull().Because("compilers forget the object at the end");
			await Assert.That(FindProblem([.. create, .. load, end])).IsNotNull().Because("it is returned");
			await Assert.That(FindProblem([.. create, .. load, new(CilOpCodes.Stloc, local), end])).IsNotNull().Because("it is in a local, too");
			await Assert.That(FindProblem([.. create, .. load, new(CilOpCodes.Ldnull), new(CilOpCodes.Ceq), end])).IsNotNull().Because("it is compared");
			await Assert.That(FindProblem([.. create, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, hoisted.Definition), new(CilOpCodes.Pop), end])).IsNotNull().Because("its address is used");
			await Assert.That(FindProblem([.. create, new(CilOpCodes.Ldarg_0), .. load, new(CilOpCodes.Stfld, hoisted.Definition), end])).IsNotNull().Because("it is stored again");
		}

		string? FindProblem(CilInstruction[] code)
		{
			return ClosureRules.FindProblem(Create([.. code.Select(i => new CilInstruction(i.OpCode, i.Operand))], [], []).Body);
		}
	}

	private GeneratedBody Create(CilInstruction[] code, CutPoint[] cutPoints, int[] calls)
	{
		CilMethodBody body = new();
		body.LocalVariables.Add(new CilLocalVariable(local.VariableType));
		body.LocalVariables.Add(new CilLocalVariable(iterator.Game.Int32.Signature));
		foreach (CilInstruction instruction in code.Where(i => i.Operand == local))
		{
			instruction.Operand = body.LocalVariables[0];
		}
		body.Instructions.AddRange(code);
		return new GeneratedBody(body, new Witness([.. cutPoints], [], [], [.. calls]));
	}
}
