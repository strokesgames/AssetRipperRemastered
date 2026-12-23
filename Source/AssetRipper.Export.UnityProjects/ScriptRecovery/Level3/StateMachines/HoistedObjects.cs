using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The objects for the variables of lambda expressions, which an iterator keeps in fields.
/// </summary>
/// <remarks>
/// The decompiler makes variables of the fields of such an object if there is only one place that stores it. A compiler also forgets the
/// object at the end of the block with the variables. Nobody can see that if nothing uses it afterwards, and the source has no statement
/// for it.
/// </remarks>
internal static class HoistedObjects
{
	/// <summary>
	/// The number of instructions that forget an object: the iterator, null and the store.
	/// </summary>
	private const int ClearLength = 3;

	/// <summary>
	/// Describes the first thing that the decompiler would not make variables of, or returns null.
	/// </summary>
	/// <param name="iterator">The iterator.</param>
	/// <param name="code">The code of its <c>MoveNext</c>.</param>
	/// <param name="resumed">For each state, the instruction where the iterator goes on.</param>
	public static string? FindProblem(IteratorClass iterator, IlCode code, IReadOnlyDictionary<int, int> resumed)
	{
		HashSet<string> created = [];
		HashSet<string> read = [];
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			// The source declares the variables before it uses them.
			if (ClosureRules.IsHoisted(code.Instructions[i], CilCode.Ldfld) && read.Add(iterator.GetField(code.Instructions[i])!)
				&& (!resumed.TryGetValue(0, out int start) || IsUsed(iterator, code, resumed, start - 1, iterator.GetField(code.Instructions[i])!)))
			{
				return $"{iterator.GetField(code.Instructions[i])} is used before it is created";
			}
			if (!ClosureRules.IsHoisted(code.Instructions[i], CilCode.Stfld))
			{
				continue;
			}
			string field = iterator.GetField(code.Instructions[i])!;
			if (code.Instructions[i - 1].OpCode.Code is not CilCode.Ldnull)
			{
				if (!created.Add(field))
				{
					return $"{field} is created in several places";
				}
			}
			else if (IsUsed(iterator, code, resumed, i, field))
			{
				return $"{field} is used after it was cleared";
			}
		}
		return null;
	}

	/// <summary>
	/// Removes the stores that forget the objects.
	/// </summary>
	public static void RemoveClears(CilMethodBody body)
	{
		CilInstructionCollection code = body.Instructions;
		for (int i = ClearLength - 1; i < code.Count; i++)
		{
			if (code[i - 1].OpCode.Code is CilCode.Ldnull && ClosureRules.IsHoisted(code[i], CilCode.Stfld))
			{
				// The instructions stay, because branches can lead to them.
				for (int j = 0; j < ClearLength; j++)
				{
					code[i - j].ReplaceWithNop();
				}
			}
		}
	}

	/// <summary>
	/// Shows the classes of the objects in the source, for an iterator that keeps its class.
	/// </summary>
	public static void ShowClasses(CilMethodBody body)
	{
		foreach (CilInstruction instruction in body.Instructions)
		{
			if (instruction.OpCode.Code is CilCode.Newobj && instruction.Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type) && IteratorClass.GetDefinition(type) is { } definition)
			{
				RemoveMark(definition);
			}
		}
	}

	/// <summary>
	/// Whether the decompiler takes a class for the work of a compiler, because it or a class around it has the attribute.
	/// </summary>
	public static bool IsHidden(TypeDefinition type)
	{
		return IsMarked(type) || (type.DeclaringType is { } outer && IsHidden(outer));
	}

	/// <summary>
	/// Whether a class has the attribute that hides it in the source.
	/// </summary>
	public static bool IsMarked(TypeDefinition type)
	{
		return type.CustomAttributes.Any(IsMark);
	}

	private static bool IsMark(CustomAttribute attribute)
	{
		return attribute.Constructor?.DeclaringType?.Name == "CompilerGeneratedAttribute";
	}

	/// <summary>
	/// Removes the attribute that hides a class in the source.
	/// </summary>
	public static void RemoveMark(TypeDefinition type)
	{
		for (int i = type.CustomAttributes.Count - 1; i >= 0; i--)
		{
			if (IsMark(type.CustomAttributes[i]))
			{
				type.CustomAttributes.RemoveAt(i);
			}
		}
	}

	/// <summary>
	/// Whether any way behind an instruction reads a field before it gets a new object, in this call or in a later one.
	/// </summary>
	private static bool IsUsed(IteratorClass iterator, IlCode code, IReadOnlyDictionary<int, int> resumed, int before, string field)
	{
		HashSet<(int Instruction, int State)> visited = [];
		Stack<(int Instruction, int State)> open = new([(before + 1, IteratorBlocks.Outside)]);
		while (open.TryPop(out (int Instruction, int State) place))
		{
			if (place.Instruction >= code.Instructions.Length || !visited.Add(place))
			{
				continue;
			}
			CilInstruction instruction = code.Instructions[place.Instruction];
			int state = place.State;
			if (iterator.GetField(instruction) is { } used)
			{
				if (used == field && instruction.OpCode.Code is not CilCode.Stfld)
				{
					return true;
				}
				if (used == field && code.Instructions[place.Instruction - 1].OpCode.Code is not CilCode.Ldnull)
				{
					continue;
				}
				if (IteratorClass.IsState(used) && instruction.OpCode.Code is CilCode.Stfld && code.Instructions[place.Instruction - 1].IsLdcI4())
				{
					state = code.Instructions[place.Instruction - 1].GetLdcI4Constant();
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
}
