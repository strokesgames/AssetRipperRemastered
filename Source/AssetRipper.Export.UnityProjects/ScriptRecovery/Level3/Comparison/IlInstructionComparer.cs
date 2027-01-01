using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Decides whether two bodies have the same instructions, apart from <c>nop</c> and short forms.
/// </summary>
internal static class IlInstructionComparer
{
	/// <summary>
	/// Describes the first difference, or returns null if there is none.
	/// </summary>
	/// <param name="members">Finds the members that both bodies name.</param>
	/// <param name="method">The method.</param>
	/// <param name="recovered">The recovered body and the types of its locals.</param>
	/// <param name="original">The original body and the types of its locals.</param>
	public static string? FindDifference(IIlMembers members, ManagedMethod method, (CilMethodBody Body, IReadOnlyList<ManagedType> Locals) recovered, (CilMethodBody Body, IReadOnlyList<ManagedType> Locals) original)
	{
		List<(CilCode Code, object? Operand)> a = Normalize(members, method, recovered.Body, recovered.Locals);
		List<(CilCode Code, object? Operand)> b = Normalize(members, method, original.Body, original.Locals);
		for (int i = 0; i < a.Count && i < b.Count; i++)
		{
			if (a[i].Code != b[i].Code || !Equals(a[i].Operand, b[i].Operand))
			{
				return $"{a[i]} instead of {b[i]}";
			}
		}
		return a.Count != b.Count ? $"{a.Count} instructions instead of {b.Count}"
			: NormalizeHandlers(members, method, recovered.Body).SequenceEqual(NormalizeHandlers(members, method, original.Body)) ? null
			: "exception handlers";
	}

	/// <summary>
	/// The handlers with the positions of their borders among the instructions that count.
	/// </summary>
	private static List<(CilExceptionHandlerType Kind, ManagedType? Type, string Range)> NormalizeHandlers(IIlMembers members, ManagedMethod method, CilMethodBody body)
	{
		if (body.ExceptionHandlers.Count == 0)
		{
			return [];
		}
		body.Instructions.CalculateOffsets();
		return [.. body.ExceptionHandlers.Select(h => (h.HandlerType, h.ExceptionType is null ? null : members.GetType(h.ExceptionType, method),
			string.Join(",", new[] { h.TryStart, h.TryEnd, h.HandlerStart, h.HandlerEnd, h.FilterStart }.Select(GetPosition))))];

		int GetPosition(ICilLabel? label)
		{
			return label is null ? -1 : body.Instructions.Count(i => i.Offset < label.Offset && i.OpCode.Code is not CilCode.Nop);
		}
	}

	private static List<(CilCode Code, object? Operand)> Normalize(IIlMembers members, ManagedMethod method, CilMethodBody body, IReadOnlyList<ManagedType> locals)
	{
		IlCode code = new(body, true);
		int[] positions = new int[code.Instructions.Length + 1];
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			positions[i + 1] = positions[i] + (code.Instructions[i].OpCode.Code is CilCode.Nop ? 0 : 1);
		}
		IlState state = CreateNames(method, code, locals);
		List<(CilCode, object?)> result = [];
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			CilInstruction instruction = code.Instructions[i];
			if (instruction.OpCode.Code is CilCode.Nop)
			{
				continue;
			}
			if (instruction.IsLdcI4())
			{
				result.Add((CilCode.Ldc_I4, instruction.GetLdcI4Constant()));
			}
			else if (instruction.IsLdarg() || instruction.IsStarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
			{
				CilCode general = instruction.IsLdarg() ? CilCode.Ldarg : instruction.IsStarg() ? CilCode.Starg : CilCode.Ldarga;
				result.Add((general, state.Arguments.IndexOf(state.GetArgument(instruction))));
			}
			else if (instruction.IsLdloc() || instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
			{
				CilCode general = instruction.IsLdloc() ? CilCode.Ldloc : instruction.IsStloc() ? CilCode.Stloc : CilCode.Ldloca;
				IlSlot local = state.GetLocal(instruction);
				result.Add((general, (state.Locals.IndexOf(local), local.Type)));
			}
			else if (!code.GetTargets(i).IsEmpty)
			{
				result.Add((ExpandBranch(instruction.OpCode.Code), string.Join(",", code.GetTargets(i).Select(t => positions[t]))));
			}
			else
			{
				// A reference to a member can stand for a field or a method, so the instruction has to say which.
				result.Add((instruction.OpCode.Code, instruction.OpCode.OperandType switch
				{
					CilOperandType.InlineMethod => FindMethod(members, method, (IMethodDescriptor)instruction.Operand!),
					CilOperandType.InlineField => members.GetField((IFieldDescriptor)instruction.Operand!, method),
					CilOperandType.InlineType => members.GetType((ITypeDefOrRef)instruction.Operand!, method),
					CilOperandType.InlineTok => FindToken(members, method, instruction.Operand!),
					// As numbers, 0 equals -0, and all values that are not a number are the same.
					CilOperandType.ShortInlineR => BitConverter.SingleToUInt32Bits((float)instruction.Operand!),
					CilOperandType.InlineR => BitConverter.DoubleToUInt64Bits((double)instruction.Operand!),
					_ => instruction.Operand,
				}));
			}
		}
		return result;
	}

	private static object FindMethod(IIlMembers members, ManagedMethod method, IMethodDescriptor operand)
	{
		try
		{
			return members.GetMethod(operand, method);
		}
		catch (StubException)
		{
			// No assembly defines the methods of an array with several dimensions. Their full name says everything.
			return operand.FullName;
		}
	}

	private static object FindToken(IIlMembers members, ManagedMethod method, object operand)
	{
		return operand switch
		{
			ITypeDefOrRef type => members.GetType(type, method),
			FieldDefinition or MemberReference { IsField: true } => members.GetField((IFieldDescriptor)operand, method),
			_ => members.GetMethod((IMethodDescriptor)operand, method),
		};
	}

	/// <summary>
	/// A state that is only used to find the arguments and locals that instructions name.
	/// </summary>
	private static IlState CreateNames(ManagedMethod method, IlCode code, IReadOnlyList<ManagedType> locals)
	{
		return new IlState(method, code, 0, [.. method.ArgumentTypes.Select(t => new IlSlot(t, (IlValue)null!))], [.. locals.Select(t => new IlSlot(t, (IlValue)null!))]);
	}

	private static CilCode ExpandBranch(CilCode code)
	{
		// The short forms are in the same order as the long ones.
		return code is >= CilCode.Br_S and <= CilCode.Blt_Un_S ? code - CilCode.Br_S + CilCode.Br : code;
	}
}
