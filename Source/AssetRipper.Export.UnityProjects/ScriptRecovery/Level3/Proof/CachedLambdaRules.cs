using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that the fields for lambda expressions without variables are used in the way that a C# compiler uses them.
/// </summary>
/// <remarks>
/// The decompiler recognizes the instructions between the load of the delegate and the store of a new one, and writes the lambda expression
/// in their place. In any other place, the name of a field would remain that no source code can have.
/// </remarks>
internal static class CachedLambdaRules
{
	/// <summary>
	/// The number of instructions from the load of the field to the store.
	/// </summary>
	private const int Length = 9;

	/// <summary>
	/// Describes the first use that a compiler would not write, or returns null.
	/// </summary>
	/// <param name="method">The method. The class of the fields itself may use them, because nobody sees its source.</param>
	/// <param name="body">Its IL.</param>
	public static string? FindProblem(MethodDefinition method, CilMethodBody body)
	{
		CilInstructionCollection code = body.Instructions;
		if ((method is { IsStatic: true, IsConstructor: true, DeclaringType: { } type } && SourceNames.IsLambdaHolder(type)) || !code.Any(IsMember))
		{
			return null;
		}
		code.CalculateOffsets();
		HashSet<int> inside = [];
		for (int i = 0; i < code.Count; i++)
		{
			if (!IsMember(code[i]) || inside.Contains(i))
			{
				continue;
			}
			if (!IsExpression(code, i))
			{
				return $"instruction {i} uses {code[i].Operand} in another way";
			}
			inside.UnionWith(Enumerable.Range(i, Length));
		}
		// Nothing jumps into the middle.
		for (int i = 0; i < code.Count; i++)
		{
			foreach (ICilLabel target in GetTargets(code[i]))
			{
				int index = code.GetIndexByOffset(target.Offset);
				if (inside.Contains(index) && inside.Contains(index - 1) && !IsMember(code[index - 1], CilCode.Stsfld))
				{
					return $"instruction {i} jumps into a lambda expression";
				}
			}
		}
		return null;
	}

	/// <summary>
	/// <code>
	/// ldsfld cache; dup; brtrue end; pop; ldsfld object; ldftn lambda; newobj delegate; dup; stsfld cache; end:
	/// </code>
	/// </summary>
	private static bool IsExpression(CilInstructionCollection code, int start)
	{
		return start + Length < code.Count
			&& code[start] is { OpCode.Code: CilCode.Ldsfld, Operand: IFieldDescriptor { DeclaringType: { } owner } cache }
			&& code[start + 1].OpCode.Code is CilCode.Dup
			&& code[start + 2] is { OpCode.Code: CilCode.Brtrue or CilCode.Brtrue_S, Operand: ICilLabel end } && end.Offset == code[start + Length].Offset
			&& code[start + 3].OpCode.Code is CilCode.Pop
			&& code[start + 4] is { OpCode.Code: CilCode.Ldsfld, Operand: IFieldDescriptor instance }
			&& code[start + 5] is { OpCode.Code: CilCode.Ldftn, Operand: IMethodDescriptor lambda }
			&& code[start + 6].OpCode.Code is CilCode.Newobj
			&& code[start + 7].OpCode.Code is CilCode.Dup
			&& code[start + 8] is { OpCode.Code: CilCode.Stsfld, Operand: IFieldDescriptor stored }
			&& stored.Name == cache.Name && stored.DeclaringType!.FullName == owner.FullName
			&& instance.DeclaringType!.FullName == owner.FullName && instance.Name == SourceNames.LambdaObject
			&& lambda.DeclaringType!.FullName == owner.FullName
			&& SourceNames.IsCacheFor(cache.Name, lambda.Name);
	}

	/// <summary>
	/// Whether an instruction uses something in a class for lambda expressions.
	/// </summary>
	private static bool IsMember(CilInstruction instruction)
	{
		return instruction.Operand switch
		{
			IFieldDescriptor { DeclaringType: { } type } field => SourceNames.IsLambdaHolder(type) && field.Name?.Value.StartsWith(SourceNames.LambdaObject, StringComparison.Ordinal) is true,
			_ => false,
		};
	}

	private static bool IsMember(CilInstruction instruction, CilCode code)
	{
		return instruction.OpCode.Code == code && IsMember(instruction);
	}

	private static IEnumerable<ICilLabel> GetTargets(CilInstruction instruction)
	{
		return instruction.Operand switch
		{
			ICilLabel label => [label],
			IEnumerable<ICilLabel> labels => labels,
			_ => [],
		};
	}
}
