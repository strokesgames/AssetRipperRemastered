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
/// creating delegates for its methods. Otherwise the name of a class would remain that no source code can have.
/// </remarks>
internal static class ClosureRules
{
	/// <summary>
	/// Describes the first use that a compiler would not write, or returns null.
	/// </summary>
	public static string? FindProblem(CilMethodBody body)
	{
		CilInstructionCollection code = body.Instructions;
		HashSet<CilLocalVariable> closures = [];
		for (int i = 0; i < code.Count; i++)
		{
			if (code[i].OpCode.Code is CilCode.Newobj && code[i].Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type))
			{
				if (i + 1 == code.Count || !code[i + 1].IsStloc() || !closures.Add(code[i + 1].GetLocalVariable(body.LocalVariables)))
				{
					return $"{type} is not in a local of its own";
				}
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

	private static bool IsClosureField(CilInstruction instruction)
	{
		return instruction.Operand is IFieldDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type);
	}
}
