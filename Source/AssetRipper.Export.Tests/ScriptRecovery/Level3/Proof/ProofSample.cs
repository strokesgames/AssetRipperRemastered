using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// A method with the meaning of its machine code and IL that does the same, for tests of the checker.
/// </summary>
/// <param name="Method">The method.</param>
/// <param name="Lift">Creates the meaning of the machine code in a factory.</param>
/// <param name="Code">The IL. The operand of a branch is the <see cref="int"/> index of its target.</param>
/// <param name="Locals">The types of the IL locals.</param>
/// <param name="CutPoints">Where each block starts and what the locals hold there.</param>
/// <param name="EmptyCalls">The indices of the calls that only the IL has.</param>
internal sealed record ProofSample(
	ManagedMethod Method,
	Func<TermFactory, LiftedMethod> Lift,
	ImmutableArray<CilInstruction> Code,
	ImmutableArray<ManagedType> Locals,
	Func<TermFactory, ImmutableArray<CutPoint>> CutPoints,
	ImmutableArray<int> EmptyCalls)
{
	/// <summary>
	/// The locals that are variables of the machine code.
	/// </summary>
	public ImmutableArray<VariableBinding> Variables { get; init; } = [];

	/// <summary>
	/// The handlers in their order. The numbers are the indices of the first instructions and of those behind the last ones.
	/// </summary>
	public ImmutableArray<ProofSampleHandler> Handlers { get; init; } = [];

	/// <summary>
	/// The body with its witness.
	/// </summary>
	public GeneratedBody Generate(TermFactory terms)
	{
		CilMethodBody body = CreateBody(Code, Locals);
		// The label behind the last instruction needs the sizes of all others.
		body.Instructions.CalculateOffsets();
		foreach (ProofSampleHandler sample in Handlers)
		{
			CilExceptionHandler handler = new();
			handler.HandlerType = sample.Kind;
			handler.ExceptionType = sample.Type?.Definition;
			handler.TryStart = GetLabel(sample.Start);
			handler.TryEnd = GetLabel(sample.End);
			handler.HandlerStart = GetLabel(sample.HandlerStart);
			handler.HandlerEnd = GetLabel(sample.HandlerEnd);
			body.ExceptionHandlers.Add(handler);
		}
		return new GeneratedBody(body, new Witness(CutPoints(terms), Variables, EmptyCalls));

		ICilLabel GetLabel(int index)
		{
			return index == body.Instructions.Count ? body.Instructions.EndLabel : index < 0 ? new CilOffsetLabel(-1) : CreateLabel([.. body.Instructions], index);
		}
	}

	/// <summary>
	/// Creates a body from instructions whose branches have indices as operands.
	/// </summary>
	public static CilMethodBody CreateBody(IReadOnlyList<CilInstruction> code, IEnumerable<ManagedType> locals)
	{
		CilMethodBody body = new();
		foreach (ManagedType local in locals)
		{
			body.LocalVariables.Add(new CilLocalVariable(local.Signature));
		}
		CilInstruction[] copies = [.. code.Select(i => new CilInstruction(i.OpCode, i.Operand))];
		foreach (CilInstruction instruction in copies)
		{
			if (instruction.OpCode.OperandType is CilOperandType.InlineBrTarget or CilOperandType.ShortInlineBrTarget)
			{
				instruction.Operand = CreateLabel(copies, (int)instruction.Operand!);
			}
			else if (instruction.OpCode.OperandType is CilOperandType.InlineSwitch)
			{
				instruction.Operand = ((int[])instruction.Operand!).Select(i => CreateLabel(copies, i)).ToList();
			}
			body.Instructions.Add(instruction);
		}
		return body;
	}

	private static ICilLabel CreateLabel(CilInstruction[] code, int index)
	{
		return index < code.Length ? code[index].CreateLabel() : new CilOffsetLabel(int.MaxValue);
	}
}
