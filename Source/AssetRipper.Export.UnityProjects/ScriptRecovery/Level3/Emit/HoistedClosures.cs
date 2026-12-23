using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Uses the object for the variables of lambda expressions through the field of an iterator, as compilers do it there.
/// </summary>
/// <remarks>
/// <para>
/// An iterator keeps such an object in a field, because its variables live longer than one call of <c>MoveNext</c>. The decompiler only finds
/// the variables again if every use goes through the field. The machine code still has the object in a register, so the body has it in a
/// local, too.
/// </para>
/// <para>
/// This happens before the proof, which shows that the field has the same object at each of these places.
/// </para>
/// </remarks>
internal static class HoistedClosures
{
	/// <summary>
	/// Replaces the locals that hold the same object as a field.
	/// </summary>
	/// <returns>The body itself if there are none.</returns>
	public static GeneratedBody Apply(GeneratedBody body)
	{
		CilInstructionCollection code = body.Body.Instructions;
		Dictionary<CilLocalVariable, object> fields = [];
		HashSet<int> starts = [];
		for (int i = 0; i + 4 < code.Count; i++)
		{
			if (code[i].OpCode.Code is CilCode.Newobj && code[i].Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type)
				&& FindField(body.Body, i, out CilLocalVariable? local) is { } field && fields.TryAdd(local, field))
			{
				starts.Add(i);
			}
		}
		return fields.Count == 0 ? body : Rewrite(body, fields, starts);
	}

	/// <summary>
	/// The field to which a new object goes right after it is in a local, or null. Nothing else may ever be in the local.
	/// </summary>
	private static object? FindField(CilMethodBody body, int create, [NotNullWhen(true)] out CilLocalVariable? local)
	{
		CilInstructionCollection code = body.Instructions;
		CilLocalVariable? stored = code[create + 1].IsStloc() ? code[create + 1].GetLocalVariable(body.LocalVariables) : null;
		local = stored;
		bool isKept = stored is not null
			&& code[create + 2].OpCode.Code is CilCode.Ldarg_0
			&& code[create + 3].IsLdloc() && code[create + 3].GetLocalVariable(body.LocalVariables) == stored
			&& code[create + 4].OpCode.Code is CilCode.Stfld && code[create + 4].Operand is IFieldDescriptor { DeclaringType: { } owner } && SourceNames.IsStateMachine(owner)
			&& code.Count(i => i.IsStloc() && i.GetLocalVariable(body.LocalVariables) == stored) == 1
			&& !code.Any(i => i.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S && i.GetLocalVariable(body.LocalVariables) == stored);
		return isKept ? code[create + 4].Operand : null;
	}

	private static GeneratedBody Rewrite(GeneratedBody body, Dictionary<CilLocalVariable, object> fields, HashSet<int> starts)
	{
		CilInstruction[] old = [.. body.Body.Instructions];
		List<CilInstruction> code = [];
		int[] positions = new int[old.Length];
		for (int i = 0; i < old.Length; i++)
		{
			positions[i] = code.Count;
			if (starts.Contains(i))
			{
				// A branch can lead to the instruction that creates the object, so that one becomes the first of the new ones.
				CilInstruction create = old[i] is InlinedCall inlined ? new InlinedCall(inlined.OpCode, (IMethodDescriptor)inlined.Operand!, inlined.Frames) : new CilInstruction(old[i].OpCode, old[i].Operand);
				old[i].ReplaceWith(CilOpCodes.Ldarg_0);
				code.AddRange([old[i], create, old[i + 4]]);
				positions[i] = code.Count - 2;
				i += 4;
			}
			else if (old[i].IsLdloc() && fields.TryGetValue(old[i].GetLocalVariable(body.Body.LocalVariables), out object? field))
			{
				old[i].ReplaceWith(CilOpCodes.Ldarg_0);
				code.AddRange([old[i], new CilInstruction(CilOpCodes.Ldfld, field)]);
			}
			else
			{
				code.Add(old[i]);
			}
		}
		body.Body.Instructions.Clear();
		body.Body.Instructions.AddRange(code);
		Witness witness = body.Witness;
		return body with
		{
			Witness = new Witness(
				[.. witness.CutPoints.Select(Move)],
				witness.Variables,
				[.. witness.EmptyCalls.Select(i => positions[i])],
				[.. witness.InlinedCalls.Select(i => positions[i])],
				[.. witness.Frames.Select(f => f with { Instruction = positions[f.Instruction] })])
		};

		CutPoint Move(CutPoint point)
		{
			int instruction = starts.Contains(point.Instruction) ? positions[point.Instruction] - 1 : positions[point.Instruction];
			ImmutableArray<LocalBinding> locals = [.. point.Locals.Where(l => !fields.ContainsKey(body.Body.LocalVariables[l.Local]))];
			return new CutPoint(point.Block, instruction, locals);
		}
	}
}
