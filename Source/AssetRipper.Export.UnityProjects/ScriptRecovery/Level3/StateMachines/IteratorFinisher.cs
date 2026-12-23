using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Decides for each iterator whether the export shows it with <c>yield return</c> or as the class that the compiler made of it.
/// </summary>
/// <remarks>
/// Every method of such a class is proven on its own, but the decompiler changes what they do together, and it believes that a compiler
/// wrote them. Where <see cref="IteratorFlow"/> finds something that would be different then, the class loses its mark. The decompiler
/// prints it like any other class, which does exactly what the machine code does and compiles as well.
/// </remarks>
internal static class IteratorFinisher
{
	/// <summary>
	/// Finishes the iterator that a method starts, after all methods have got their bodies.
	/// </summary>
	/// <param name="method">Any method.</param>
	/// <param name="isRecovered">Whether a method has a body that does the same as the machine code, and not a stub.</param>
	/// <param name="problem">Why the source has the class, or null.</param>
	/// <returns>Null if the method starts no iterator.</returns>
	public static IteratorOutcome? Finish(MethodDefinition method, Func<MethodDefinition, bool> isRecovered, out string? problem)
	{
		problem = null;
		if (!isRecovered(method) || IteratorClass.Find(method) is not { } iterator)
		{
			return null;
		}
		if (!isRecovered(iterator.MoveNext))
		{
			return IteratorOutcome.Stub;
		}
		problem = FindProblem(iterator, isRecovered, out IteratorBlocks? blocks);
		if (problem is null)
		{
			// The body gets longer, and a short jump could not reach its target any more.
			iterator.MoveNext.CilMethodBody!.Instructions.ExpandMacros();
			if (blocks?.Used.Any() is true)
			{
				IteratorDisposal.Rebuild(iterator, blocks);
			}
			IteratorFrameRules.UseFault(iterator);
			HoistedObjects.RemoveClears(iterator.MoveNext.CilMethodBody!);
			ReadObjectOnce(iterator);
			return IteratorOutcome.Source;
		}
		HoistedObjects.RemoveMark(iterator.Type);
		HoistedObjects.ShowClasses(iterator.MoveNext.CilMethodBody!);
		return IteratorOutcome.Class;
	}

	private static string? FindProblem(IteratorClass iterator, Func<MethodDefinition, bool> isRecovered, out IteratorBlocks? blocks)
	{
		blocks = null;
		if (iterator.Type.Methods.FirstOrDefault(m => m.CilMethodBody is not null && !isRecovered(m)) is { } stub)
		{
			return $"{stub.Name} is a stub";
		}
		try
		{
			string? problem = IteratorFlow.FindProblem(iterator, out blocks);
			return blocks is not null && IteratorEntries.MoveStates(iterator, blocks.Starts) ? IteratorFlow.FindProblem(iterator, out blocks) : problem;
		}
		catch (IlEvaluationException exception)
		{
			return exception.Message;
		}
	}

	/// <summary>
	/// Reads the object that the iterator was called on at the start of <c>MoveNext</c> if a local keeps it, as compilers do it.
	/// </summary>
	/// <remarks>
	/// Only the start of the iterator ever stores to that field, so it has the same value everywhere. The decompiler uses <c>this</c> in place
	/// of a local that gets it once at the start. Otherwise the source would have a variable for it.
	/// </remarks>
	private static void ReadObjectOnce(IteratorClass iterator)
	{
		CilMethodBody body = iterator.MoveNext.CilMethodBody!;
		CilInstructionCollection code = body.Instructions;
		List<CilInstruction> start = [];
		foreach (CilLocalVariable local in body.LocalVariables)
		{
			int[] stores = [.. Enumerable.Range(0, code.Count).Where(i => code[i].IsStloc() && code[i].GetLocalVariable(body.LocalVariables) == local)];
			bool hasAddress = code.Any(i => i.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S && i.GetLocalVariable(body.LocalVariables) == local);
			if (stores.Length == 0 || hasAddress || !stores.All(i => i >= 2 && code[i - 2].IsLdarg() && code[i - 1].OpCode.Code is CilCode.Ldfld && IteratorClass.IsThis(iterator.GetField(code[i - 1]))))
			{
				continue;
			}
			start.AddRange([new CilInstruction(CilOpCodes.Ldarg_0), new CilInstruction(CilOpCodes.Ldfld, code[stores[0] - 1].Operand), new CilInstruction(CilOpCodes.Stloc, local)]);
			foreach (int store in stores)
			{
				// The instructions stay, because branches can lead to them.
				code[store - 2].ReplaceWithNop();
				code[store - 1].ReplaceWithNop();
				code[store].ReplaceWithNop();
			}
		}
		if (start.Count == 0)
		{
			return;
		}
		CilInstruction first = code[0];
		code.InsertRange(0, start);
		foreach (CilExceptionHandler handler in body.ExceptionHandlers.Where(h => h.TryStart is CilInstructionLabel label && label.Instruction == first))
		{
			// The decompiler wants nothing outside of the block that is around everything.
			handler.TryStart = new CilInstructionLabel(start[0]);
		}
	}
}
