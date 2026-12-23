using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that the objects for the variables of lambda expressions are used in the way that a C# compiler uses them.
/// </summary>
/// <remarks>
/// The source has variables and lambda expressions in place of such an object, and the decompiler finds them again. That only works if the
/// object stays in one local that never gets another value, and if nothing happens to it besides reading and writing its fields and
/// creating delegates for its methods. Otherwise the name of a class would remain that no source code can have. An iterator has a field in
/// place of the local.
/// </remarks>
internal static class ClosureRules
{
	/// <summary>
	/// The start of the names of the fields in which an iterator keeps such objects.
	/// </summary>
	private const string HoistedPrefix = "<>8__";

	/// <summary>
	/// The start of the names of the fields in which such an object keeps the delegates for lambda expressions inside of its own ones.
	/// </summary>
	/// <remarks>
	/// The source has nothing for them. The compiler reads and fills such a field inside of one expression, and only that form is taken away
	/// again. In any other one, the decompiler makes variables of the fields and mixes up those with the same name.
	/// </remarks>
	private const string CachePrefix = "<>9__";

	/// <summary>
	/// Describes the first use that a compiler would not write, or returns null.
	/// </summary>
	public static string? FindProblem(CilMethodBody body)
	{
		CilInstructionCollection code = body.Instructions;
		HashSet<CilLocalVariable> closures = [];
		for (int i = 0; i < code.Count; i++)
		{
			if (IsClosureField(code[i]) && ((IFieldDescriptor)code[i].Operand!).Name!.Value.StartsWith(CachePrefix, StringComparison.Ordinal))
			{
				return $"instruction {i} uses the field of an object that keeps a lambda expression";
			}
			if (code[i].OpCode.Code is CilCode.Newobj && code[i].Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type))
			{
				if (i > 0 && i + 1 < code.Count && code[i - 1].IsLdarg() && IsHoisted(code[i + 1], CilCode.Stfld))
				{
					continue;
				}
				if (i + 1 == code.Count || !code[i + 1].IsStloc() || !closures.Add(code[i + 1].GetLocalVariable(body.LocalVariables)))
				{
					return $"{type} is not in a local of its own";
				}
			}
		}
		for (int i = 0; i < code.Count; i++)
		{
			if (IsHoisted(code[i], CilCode.Ldfld) ? !IsCompilerUse(body, i) : IsHoisted(code[i], CilCode.Ldflda) || (IsHoisted(code[i], CilCode.Stfld) && code[i - 1].OpCode.Code is not (CilCode.Newobj or CilCode.Ldnull)))
			{
				return $"instruction {i} uses the object of an iterator in another way";
			}
		}
		if (closures.Count == 0)
		{
			return null;
		}
		HashSet<CilLocalVariable> stored = [];
		for (int i = 0; i < code.Count; i++)
		{
			CilInstruction instruction = code[i];
			if (instruction.IsStloc() && instruction.GetLocalVariable(body.LocalVariables) is { } target && closures.Contains(target) && !stored.Add(target))
			{
				return $"local {target.Index} gets another value";
			}
			if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S && closures.Contains(instruction.GetLocalVariable(body.LocalVariables)))
			{
				return $"the address of local {instruction.GetLocalVariable(body.LocalVariables).Index} is used";
			}
			if (instruction.IsLdloc() && closures.Contains(instruction.GetLocalVariable(body.LocalVariables)) && !IsCompilerUse(body, i))
			{
				return $"instruction {i} uses the object in another way";
			}
		}
		return null;
	}

	/// <summary>
	/// Whether the object that an instruction loads is used for a field, for a delegate, or as a variable of an inner lambda expression.
	/// </summary>
	private static bool IsCompilerUse(CilMethodBody body, int load)
	{
		CilInstructionCollection code = body.Instructions;
		int above = 0;
		for (int i = load + 1; i < code.Count; i++)
		{
			CilInstruction instruction = code[i];
			int popped = instruction.GetStackPopCount(body);
			if (popped > above)
			{
				return instruction.OpCode.Code switch
				{
					CilCode.Ldfld or CilCode.Ldflda => IsClosureField(instruction),
					CilCode.Stfld => IsClosureField(instruction),
					CilCode.Newobj => popped == 2 && above == 1 && code[i - 1].OpCode.Code is CilCode.Ldftn,
					_ => false,
				};
			}
			above += instruction.GetStackPushCount() - popped;
			if (instruction.OpCode.FlowControl is CilFlowControl.Branch or CilFlowControl.ConditionalBranch or CilFlowControl.Return or CilFlowControl.Throw)
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether an instruction uses the field of an iterator for such an object.
	/// </summary>
	public static bool IsHoisted(CilInstruction instruction, CilCode opCode)
	{
		return instruction.OpCode.Code == opCode
			&& instruction.Operand is IFieldDescriptor { DeclaringType: { } owner, Name.Value: { } name }
			&& IsHoisted(name)
			&& SourceNames.IsStateMachine(owner);
	}

	/// <summary>
	/// Whether the name of a field in the class of an iterator is that of a field for such an object.
	/// </summary>
	public static bool IsHoisted(string field)
	{
		return field.StartsWith(HoistedPrefix, StringComparison.Ordinal);
	}

	private static bool IsClosureField(CilInstruction instruction)
	{
		return instruction.Operand is IFieldDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type);
	}
}
