using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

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
	/// The number of an instruction also says where control goes after a <c>finally</c> block, and the numbers behind the last one stand for the
	/// <c>try</c> blocks.
	/// </summary>
	[Test]
	public async Task HandlersKeepTheirPlaces()
	{
		CilInstruction[] code =
		[
			new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stloc, local), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc, local), new(CilOpCodes.Stfld, hoisted.Definition),
			new(CilOpCodes.Ldloc, local), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stfld, amount.Definition), new(CilOpCodes.Ret),
		];
		OpenHandler open = new(1, 0, null, 8);
		GeneratedBody body = Create(code, [new CutPoint(1, 9, []), new CutPoint(2, 10, []), new CutPoint(3, 5, []) { Handlers = [open, open with { Target = -1 }] }], []);

		GeneratedBody result = HoistedClosures.Apply(body);

		using (Assert.Multiple())
		{
			await Assert.That(result.Body.Instructions.Count).IsEqualTo(8);
			await Assert.That(result.Witness.CutPoints.Select(c => c.Instruction)).IsEquivalentTo([8, 9, 3], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(result.Witness.CutPoints[2].Handlers.Select(h => h.Target)).IsEquivalentTo([7, -1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(result.Witness.CutPoints[2].Handlers.All(h => h.Region == 1)).IsTrue();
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

	/// <summary>
	/// The object is in a register across several blocks. It is only the one of the field if every way brings it from there and nothing has
	/// stored to the field since.
	/// </summary>
	[Test]
	[Arguments(false, false, true)]
	[Arguments(true, false, false)]
	[Arguments(false, true, false)]
	public async Task ARegisterHasTheObjectOfTheField(bool isStoredBetween, bool comesFromElsewhere, bool isKnown)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, iterator.States);
		Term field = terms.FieldAddress(self, hoisted);
		ManagedType type = hoisted.Type;
		Term passed = terms.Symbol(3, 0, 64, type);
		LiftedMethod method = new(iterator.MoveNext, terms, [],
		[
			Block(0, [], r => BlockExit.Branch(terms.IsZero(r.Load(terms.FieldAddress(self, iterator.Limit), iterator.Game.Int32)), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(1, [], r => BlockExit.Jump(new BlockEdge(3, [r.Load(field, type)]))),
			Block(2, [], r =>
			{
				Term value = comesFromElsewhere ? terms.Null() : r.Load(field, type);
				if (isStoredBetween)
				{
					r.Store(0, field, type, terms.Null());
				}
				return BlockExit.Jump(new BlockEdge(3, [value]));
			}),
			Block(3, [passed], r => BlockExit.Return(terms.Constant(0, 8))),
		]);

		LiftedMethod result = NeededFacts.AddHoistedObjects(method);

		using (Assert.Multiple())
		{
			await Assert.That(result == method).IsEqualTo(!isKnown);
			await Assert.That(result.Blocks[3].KnownConditions.Any(c => ConditionFacts.FindKnownObject(c) is { } known && known.Variable == passed)).IsEqualTo(isKnown);
			await Assert.That(LiftedMethodValidator.FindProblem(result)).IsNull();
		}

		LiftedBlock Block(int index, System.Collections.Immutable.ImmutableArray<Term> parameters, Func<EffectRecorder, BlockExit> run)
		{
			EffectRecorder recorder = new(terms, index, [self], []);
			BlockExit exit = run(recorder);
			return new LiftedBlock(index, (ulong)index, parameters, [self], [], [.. recorder.Effects], exit);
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
