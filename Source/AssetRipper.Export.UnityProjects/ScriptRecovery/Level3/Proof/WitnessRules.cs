using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that a witness fits a body, so that the proof can use it without looking again.
/// </summary>
internal static class WitnessRules
{
	/// <summary>
	/// Describes the first claim that makes no sense, or returns null.
	/// </summary>
	/// <param name="method">The machine code.</param>
	/// <param name="code">The IL.</param>
	/// <param name="locals">The types of the IL locals.</param>
	/// <param name="witness">The witness.</param>
	public static string? FindProblem(LiftedMethod method, IlCode code, ImmutableArray<ManagedType> locals, Witness witness)
	{
		return FindProblemWithVariables(method, locals, witness)
			?? FindProblemWithCutPoints(method, code, locals, witness)
			?? FindProblemWithCalls(code, witness);
	}

	private static string? FindProblemWithVariables(LiftedMethod method, ImmutableArray<ManagedType> locals, Witness witness)
	{
		HashSet<int> usedLocals = [];
		HashSet<int> usedVariables = [];
		foreach (VariableBinding binding in witness.Variables)
		{
			if (binding.Local < 0 || binding.Local >= locals.Length || binding.Variable < 0 || binding.Variable >= method.Variables.Length)
			{
				return $"local {binding.Local} or variable {binding.Variable} does not exist";
			}
			if (!usedLocals.Add(binding.Local) || !usedVariables.Add(binding.Variable))
			{
				return $"local {binding.Local} or variable {binding.Variable} is bound twice";
			}
			if (locals[binding.Local] != method.Variables[binding.Variable].Type)
			{
				return $"local {binding.Local} does not have the type of variable {binding.Variable}";
			}
		}
		HashSet<int> inlined = [];
		foreach (InlinedFrames frames in witness.Frames)
		{
			// What the code of a callee does with its variable must not change a local.
			if (!witness.InlinedCalls.Contains(frames.Instruction) || !inlined.Add(frames.Instruction) || frames.Frames.Any(f => f.Variables.Any(usedVariables.Contains)))
			{
				return $"the call at instruction {frames.Instruction} cannot have such variables";
			}
		}
		return null;
	}

	private static string? FindProblemWithCutPoints(LiftedMethod method, IlCode code, ImmutableArray<ManagedType> locals, Witness witness)
	{
		if (witness.CutPoints is not [{ Block: 0, Instruction: 0, Locals.IsEmpty: true }, ..])
		{
			return "the first cut point is not the start of the method";
		}
		HashSet<(int, int)> places = [];
		for (int i = 0; i < witness.CutPoints.Length; i++)
		{
			CutPoint cutPoint = witness.CutPoints[i];
			bool isBlock = i == 0 || (cutPoint.Block > 0 && cutPoint.Block < method.Blocks.Length);
			bool isDispatch = code.Regions.FindDispatch(cutPoint.Instruction) is not null;
			if (isBlock && isDispatch != method.Blocks[cutPoint.Block].Exception is not null)
			{
				return $"cut point {i} connects a handler with something else";
			}
			if (!isBlock || !(isDispatch || code.IsStart(cutPoint.Instruction)) || !places.Add((cutPoint.Block, cutPoint.Instruction)))
			{
				return $"cut point {i} is at instruction {cutPoint.Instruction} for block {cutPoint.Block}";
			}
			HashSet<int> used = [.. witness.Variables.Select(v => v.Local)];
			foreach (LocalBinding binding in cutPoint.Locals)
			{
				if (binding.Local < 0 || binding.Local >= locals.Length || !used.Add(binding.Local))
				{
					return $"cut point {i} claims something about local {binding.Local}";
				}
				ManagedType type = locals[binding.Local];
				// An exception can come from anywhere, so the memory at its start is not known.
				bool fits = type.Kind is ManagedTypeKind.Struct ? binding.Value.Type == type : binding.Value.Width == type.Width;
				if (!fits || !IsKnownOnEntry(cutPoint.Block, binding.Value, []) || (isDispatch && ContainsMemory(binding.Value)))
				{
					return $"cut point {i} claims that local {binding.Local} holds {binding.Value}";
				}
			}
			if (FindProblemWithHandlers(code, cutPoint, isDispatch) is { } problem)
			{
				return $"cut point {i} claims {problem}";
			}
		}
		return null;
	}

	/// <summary>
	/// Checks that the handlers that a cut point claims to be open are those around its instruction.
	/// </summary>
	private static string? FindProblemWithHandlers(IlCode code, CutPoint cutPoint, bool isDispatch)
	{
		ImmutableArray<IlPart> parts = [.. code.Regions.GetPlace(cutPoint.Instruction).Where(p => !p.IsBlock)];
		if (parts.Length != cutPoint.Handlers.Length)
		{
			return $"{cutPoint.Handlers.Length} open handlers instead of {parts.Length}";
		}
		for (int i = 0; i < parts.Length; i++)
		{
			OpenHandler handler = cutPoint.Handlers[i];
			bool isCatch = code.Regions.GetClause(parts[i]).Kind is IlClauseKind.Catch;
			bool isRight = handler.Region == parts[i].Region && handler.Clause == parts[i].Clause
				&& (handler.Exception is { } exception
					? exception.Width == 64 && handler.Target == -1 && IsKnownOnEntry(cutPoint.Block, exception, []) && !(isDispatch && ContainsMemory(exception))
					: isCatch ? handler.Target == -1 : handler.Target >= 0 && handler.Target < code.Instructions.Length);
			if (!isRight)
			{
				return $"{handler} to be open";
			}
		}
		return null;
	}

	private static bool ContainsMemory(Term term)
	{
		return term.Kind is TermKind.Memory or TermKind.MemoryUpdate || term.Arguments.Any(ContainsMemory);
	}

	private static string? FindProblemWithCalls(IlCode code, Witness witness)
	{
		HashSet<int> used = [];
		foreach (int index in witness.EmptyCalls)
		{
			if (index < 0 || index >= code.Instructions.Length || code.Instructions[index].OpCode.Code is not CilCode.Call || !used.Add(index))
			{
				return $"instruction {index} is no call";
			}
		}
		foreach (int index in witness.InlinedCalls)
		{
			if (index < 0 || index >= code.Instructions.Length || code.Instructions[index].OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj) || !used.Add(index))
			{
				return $"instruction {index} is no call that can be inlined";
			}
		}
		return null;
	}

	/// <summary>
	/// Whether a value depends only on the parameters of a block, on the memory at its start and on what never changes.
	/// </summary>
	private static bool IsKnownOnEntry(int block, Term term, HashSet<Term> visited)
	{
		if (term.Contains(TermContents.Inexpressible))
		{
			return false;
		}
		if (!visited.Add(term))
		{
			return true;
		}
		return term.Kind switch
		{
			TermKind.Result or TermKind.MemoryUpdate => false,
			// Only the memory at the start of the block. Both sides have the same one when they come there.
			TermKind.Memory => term.Value == (UInt128)block << 32,
			TermKind.Symbol => term.Value >> 32 == (UInt128)block,
			_ => term.Arguments.All(a => IsKnownOnEntry(block, a, visited)),
		};
	}
}
