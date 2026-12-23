using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Puts the variables that an iterator sets right before a <c>try</c> block in front of it.
/// </summary>
/// <remarks>
/// A C# compiler sets them first and says then in the state that the iterator is in the block. Native compilers and the recovery have their
/// own order for such stores, because nobody can see it: they go to different fields of one object, and nothing between them can throw. The
/// decompiler starts the block where the state is, and a variable that is only set inside of it has no value for the <c>finally</c> block.
/// </remarks>
internal static class IteratorEntries
{
	/// <summary>
	/// The number of instructions that store the state: the object, the number and the store.
	/// </summary>
	private const int StoreLength = 3;

	/// <summary>
	/// Moves the stores of the state behind the other ones that follow.
	/// </summary>
	/// <param name="iterator">The iterator.</param>
	/// <param name="starts">The instructions that store the state at the start of a block, and not where the iterator goes on in it.</param>
	/// <returns>Whether anything was moved.</returns>
	public static bool MoveStates(IteratorClass iterator, IEnumerable<int> starts)
	{
		CilMethodBody body = iterator.MoveNext.CilMethodBody!;
		CilInstructionCollection code = body.Instructions;
		IlCode known = new(body, true);
		HashSet<int> targets = [.. Enumerable.Range(0, code.Count).SelectMany(i => known.GetTargets(i)), .. known.Regions.All.SelectMany(r => r.Clauses.SelectMany(c => new[] { r.Start, r.End, c.Start, c.End }))];
		bool hasMoved = false;
		foreach (int store in starts)
		{
			int start = store - StoreLength + 1;
			if (start < 0 || !code[start].IsLdarg() || !code[start + 1].IsLdcI4())
			{
				continue;
			}
			int end = store + 1;
			while (FindEnd(iterator, code, end) is { } next)
			{
				end = next;
			}
			if (end == store + 1 || Enumerable.Range(start + 1, end - start - 1).Any(targets.Contains))
			{
				continue;
			}
			// The instructions stay, because branches lead to the first one. Only what they do changes places.
			(CilOpCode Code, object? Operand)[] old = [.. Enumerable.Range(start, end - start).Select(i => (code[i].OpCode, code[i].Operand))];
			for (int i = 0; i < old.Length; i++)
			{
				(CilOpCode opCode, object? operand) = old[(i + StoreLength) % old.Length];
				code[start + i].ReplaceWith(opCode, operand);
			}
			hasMoved = true;
		}
		return hasMoved;
	}

	/// <summary>
	/// The end of a statement that stores something known to a variable of the iterator, or null if there is none.
	/// </summary>
	private static int? FindEnd(IteratorClass iterator, CilInstructionCollection code, int start)
	{
		if (start >= code.Count || !code[start].IsLdarg())
		{
			return null;
		}
		int position = start + 1;
		if (position + 1 < code.Count && code[position].IsLdarg() && code[position + 1].OpCode.Code is CilCode.Ldfld && iterator.GetField(code[position + 1]) is not null)
		{
			position += 2;
		}
		else if (position < code.Count && (code[position].IsLdloc() || code[position].IsLdcI4() || code[position].OpCode.Code is CilCode.Ldnull or CilCode.Ldstr or CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8))
		{
			position++;
		}
		else
		{
			return null;
		}
		return position < code.Count && code[position].OpCode.Code is CilCode.Stfld && iterator.GetField(code[position]) is { } field && !IteratorClass.IsState(field) && !IteratorClass.IsCurrent(field)
			? position + 1
			: null;
	}
}
