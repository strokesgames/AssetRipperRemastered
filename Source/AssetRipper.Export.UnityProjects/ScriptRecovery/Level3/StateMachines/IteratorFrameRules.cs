using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The handler around the whole <c>MoveNext</c> of an iterator with <c>finally</c> blocks, which calls <c>Dispose</c> if anything is thrown.
/// </summary>
internal static class IteratorFrameRules
{
	/// <summary>
	/// The last two instructions, which load the result and return it.
	/// </summary>
	private const int EndLength = 2;

	/// <summary>
	/// Whether the only handler of a body is such a one.
	/// </summary>
	/// <param name="iterator">The iterator.</param>
	/// <param name="code">The code of its <c>MoveNext</c>.</param>
	public static bool IsFramed(IteratorClass iterator, IlCode code)
	{
		int end = code.Instructions.Length - EndLength;
		if (code.Regions.All is not [{ Start: 0, Clauses: [IlClause clause] } region, ..] || region.End != clause.Start || clause.End != end || !code.Instructions[end].IsLdloc() || code.Instructions[end + 1].OpCode.Code is not CilCode.Ret)
		{
			return false;
		}
		ReadOnlySpan<CilInstruction> handler = code.Instructions.AsSpan()[clause.Start..clause.End];
		bool isRight = clause.Kind switch
		{
			IlClauseKind.Fault => handler is [_, _, { OpCode.Code: CilCode.Endfinally }],
			IlClauseKind.Catch => clause.Type is { Name.Value: "Exception" or "Object", Namespace.Value: "System" } && handler is [{ OpCode.Code: CilCode.Pop }, _, _, { OpCode.Code: CilCode.Rethrow }],
			_ => false,
		};
		return isRight
			&& HasPlainReturns(code)
			&& handler[^3].IsLdarg()
			&& handler[^2] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee } && iterator.IsDispose(callee)
			&& Enumerable.Range(0, region.End).All(i => code.Instructions[i].OpCode.Code is not (CilCode.Leave or CilCode.Leave_S) || code.GetTargets(i)[0] == end || code.GetTargets(i)[0] < region.End);
	}

	/// <summary>
	/// Whether every return of a body with handlers has a number right before it. If a local has the result, the instruction behind the
	/// store leaves for the one place that returns it, or the result is false.
	/// </summary>
	public static bool HasPlainReturns(IlCode code)
	{
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			if (code.Instructions[i].OpCode.Code is not CilCode.Ret)
			{
				continue;
			}
			if (i == 0 || !(code.Instructions[i - 1].IsLdcI4() || (code.Instructions[i - 1].IsLdloc() && IsResult(i - 1))))
			{
				return false;
			}
		}
		return true;

		bool IsResult(int end)
		{
			CilLocalVariable result = code.Instructions[end].GetLocalVariable(code.Body.LocalVariables);
			return Enumerable.Range(0, code.Instructions.Length).All(i => i == end || !IsUse(i, result) || (code.Instructions[i].IsStloc() && i > 0 && code.Instructions[i - 1].IsLdcI4()
				&& (code.Instructions[i - 1].GetLdcI4Constant() == 0 || i + 1 == end || (code.Instructions[i + 1].IsUnconditionalBranch() && code.GetTargets(i + 1)[0] == end))));
		}

		// The decompiler puts the number into each return only if nothing else happens on the way there. At the end, a finally block can.
		bool IsUse(int index, CilLocalVariable result)
		{
			CilInstruction instruction = code.Instructions[index];
			return (instruction.IsLdloc() || instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S) && instruction.GetLocalVariable(code.Body.LocalVariables) == result;
		}
	}

	/// <summary>
	/// Makes the handler one that C# does not have but its compiler writes: it runs and lets the exception go on. The decompiler knows only
	/// that one, and it does the same as catching everything and throwing it again.
	/// </summary>
	public static void UseFault(IteratorClass iterator)
	{
		CilMethodBody body = iterator.MoveNext.CilMethodBody!;
		if (body.ExceptionHandlers.Count == 0 || !IsFramed(iterator, new IlCode(body, true)))
		{
			return;
		}
		CilInstructionCollection code = body.Instructions;
		CilExceptionHandler frame = body.ExceptionHandlers.Single(h => h.HandlerEnd is CilInstructionLabel label && label.Instruction == code[^EndLength]);
		if (frame.HandlerType is CilExceptionHandlerType.Fault)
		{
			return;
		}
		// The first instruction stays, because the end of another block can be there.
		int start = code.IndexOf(((CilInstructionLabel)frame.HandlerStart!).Instruction!);
		code[start].ReplaceWith(CilOpCodes.Ldarg_0);
		code[start + 1].ReplaceWith(code[start + 2].OpCode, code[start + 2].Operand);
		code[start + 2].ReplaceWith(CilOpCodes.Endfinally);
		code.RemoveAt(start + 3);
		frame.HandlerType = CilExceptionHandlerType.Fault;
		frame.ExceptionType = null;
	}
}
