using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Checks that every variable of an iterator has a value before anything reads it.
/// </summary>
/// <remarks>
/// The class keeps the variables in fields, which always have a value. The source has variables in place of them, and C# refuses one that
/// could be read before it was written.
/// </remarks>
internal sealed class VariableRules
{
	/// <summary>
	/// What an instruction does to a variable.
	/// </summary>
	private enum Use
	{
		None,
		Read,
		Write,
	}

	private readonly IteratorClass iterator;
	private readonly IlCode code;
	private readonly IReadOnlyDictionary<int, int> resumed;
	private readonly IteratorBlocks blocks;

	private VariableRules(IteratorClass iterator, IlCode code, IReadOnlyDictionary<int, int> resumed, IteratorBlocks blocks)
	{
		this.iterator = iterator;
		this.code = code;
		this.resumed = resumed;
		this.blocks = blocks;
	}

	/// <summary>
	/// Describes the first variable that can be read too early, or returns null.
	/// </summary>
	/// <param name="iterator">The iterator.</param>
	/// <param name="code">The code of its <c>MoveNext</c>.</param>
	/// <param name="resumed">For each state, the instruction where the iterator goes on.</param>
	/// <param name="blocks">Its <c>try</c> blocks with a <c>finally</c> block.</param>
	/// <param name="fields">The fields that its code uses.</param>
	public static string? FindProblem(IteratorClass iterator, IlCode code, IReadOnlyDictionary<int, int> resumed, IteratorBlocks blocks, IEnumerable<string> fields)
	{
		VariableRules rules = new(iterator, code, resumed, blocks);
		return iterator.FindVariables(fields).Order(StringComparer.Ordinal).FirstOrDefault(rules.IsReadTooEarly) is { } field ? $"{field} is read before it has a value" : null;
	}

	/// <summary>
	/// Whether any way from the start of the iterator reads a variable before it writes it, in the first call or in a later one.
	/// </summary>
	private bool IsReadTooEarly(string field)
	{
		if (!resumed.TryGetValue(0, out int start))
		{
			return true;
		}
		HashSet<int> readers = [.. blocks.Used.Where(b => iterator.FindFinally(b)?.CilMethodBody is not { } last || IsReadFirst(new IlCode(last), field))];
		HashSet<(int Instruction, int State)> visited = [];
		Stack<(int Instruction, int State)> open = new([(start, IteratorBlocks.Outside)]);
		while (open.TryPop(out (int Instruction, int State) place))
		{
			if (place.Instruction >= code.Instructions.Length || !visited.Add(place))
			{
				continue;
			}
			CilInstruction instruction = code.Instructions[place.Instruction];
			int state = place.State;
			switch (FindUse(code, place.Instruction, field))
			{
				case Use.Read:
					return true;
				case Use.Write:
					continue;
			}
			if (IteratorClass.IsState(iterator.GetField(instruction)) && instruction.OpCode.Code is CilCode.Stfld && code.Instructions[place.Instruction - 1].IsLdcI4())
			{
				state = code.Instructions[place.Instruction - 1].GetLdcI4Constant();
				if (state <= IteratorClass.FirstInnerState && blocks.GetAround(state).Any(readers.Contains))
				{
					// The finally block can run from now on.
					return true;
				}
			}
			foreach (IlPart part in code.Regions.GetPlace(place.Instruction).Where(p => p.IsBlock))
			{
				foreach (IlClause clause in code.Regions.All[part.Region].Clauses)
				{
					open.Push((clause.Start, state));
				}
			}
			if (instruction.OpCode.Code is CilCode.Ret)
			{
				if (resumed.TryGetValue(state, out int next))
				{
					open.Push((next, state));
				}
				continue;
			}
			foreach (int next in code.GetSuccessors(place.Instruction))
			{
				open.Push((next, state));
			}
		}
		return false;
	}

	/// <summary>
	/// Whether any way through a <c>finally</c> block reads a variable before it writes it.
	/// </summary>
	private bool IsReadFirst(IlCode last, string field)
	{
		HashSet<int> visited = [];
		Stack<int> open = new([0]);
		while (open.TryPop(out int index))
		{
			if (index >= last.Instructions.Length || !visited.Add(index))
			{
				continue;
			}
			switch (FindUse(last, index, field))
			{
				case Use.Read:
					return true;
				case Use.Write:
					continue;
			}
			foreach (int next in last.GetSuccessors(index))
			{
				open.Push(next);
			}
		}
		return false;
	}

	/// <summary>
	/// What an instruction does to a variable. The address of a structure can be for reading or for writing, which only shows where it goes.
	/// </summary>
	private Use FindUse(IlCode body, int index, string field)
	{
		if (iterator.GetField(body.Instructions[index]) != field)
		{
			return Use.None;
		}
		return body.Instructions[index].OpCode.Code switch
		{
			CilCode.Stfld => Use.Write,
			CilCode.Ldflda => FindUseOfAddress(body, index),
			_ => Use.Read,
		};
	}

	private static Use FindUseOfAddress(IlCode body, int index)
	{
		int above = 0;
		for (int i = index + 1; i < body.Instructions.Length; i++)
		{
			CilInstruction instruction = body.Instructions[i];
			int popped = instruction.GetStackPopCount(body.Body);
			if (popped > above)
			{
				switch (instruction.OpCode.Code)
				{
					case CilCode.Ldflda when above == 0:
						// It is the address of a part now.
						continue;
					case CilCode.Stfld or CilCode.Stobj or CilCode.Initobj:
						return Use.Write;
					case CilCode.Call or CilCode.Callvirt when instruction.Operand is IMethodDescriptor { Signature: { } signature } callee:
						// The object of a call has to have its value, unless the call makes it. An argument can be one that the method writes.
						return signature.HasThis && above == popped - 1 && callee.Name != ".ctor" ? Use.Read : Use.Write;
					default:
						return Use.Read;
				}
			}
			above += instruction.GetStackPushCount() - popped;
			if (instruction.OpCode.FlowControl is CilFlowControl.Branch or CilFlowControl.ConditionalBranch or CilFlowControl.Return or CilFlowControl.Throw)
			{
				return Use.Read;
			}
		}
		return Use.Read;
	}
}
