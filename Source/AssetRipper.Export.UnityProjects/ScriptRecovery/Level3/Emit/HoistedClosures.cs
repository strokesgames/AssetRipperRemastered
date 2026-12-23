using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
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
	/// The number of instructions that create an object and store it in the local and in the field.
	/// </summary>
	private const int CreationLength = 5;

	/// <summary>
	/// The number of instructions that store the object of the field in a local.
	/// </summary>
	private const int LoadLength = 3;

	/// <summary>
	/// Replaces the locals that hold the same object as a field.
	/// </summary>
	/// <returns>The body itself if there are none.</returns>
	public static GeneratedBody Apply(GeneratedBody body)
	{
		CilInstructionCollection code = body.Body.Instructions;
		Dictionary<CilLocalVariable, object> fields = [];
		HashSet<CilLocalVariable> others = [];
		Dictionary<int, int> stores = [];
		for (int i = 0; i < code.Count; i++)
		{
			if (code[i].OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
			{
				others.Add(code[i].GetLocalVariable(body.Body.LocalVariables));
			}
			if (!code[i].IsStloc())
			{
				continue;
			}
			CilLocalVariable local = code[i].GetLocalVariable(body.Body.LocalVariables);
			if (FindField(body.Body, i, local, out int start, out int length) is { } field && (!fields.TryGetValue(local, out object? other) || SignatureComparer.Default.Equals(other as IFieldDescriptor, field)))
			{
				fields.TryAdd(local, field);
				stores.Add(start, length);
			}
			else
			{
				others.Add(local);
			}
		}
		foreach (CilLocalVariable local in others)
		{
			fields.Remove(local);
		}
		foreach (int start in stores.Keys.Where(s => !fields.ContainsKey(code[s + (stores[s] == LoadLength ? LoadLength - 1 : 1)].GetLocalVariable(body.Body.LocalVariables))).ToList())
		{
			stores.Remove(start);
		}
		return fields.Count == 0 ? body : Rewrite(body, fields, stores);
	}

	/// <summary>
	/// The field whose object an instruction puts into a local, or null: either a new one that goes to the field at once, or the one that
	/// is there.
	/// </summary>
	private static IFieldDescriptor? FindField(CilMethodBody body, int store, CilLocalVariable local, out int start, out int length)
	{
		CilInstructionCollection code = body.Instructions;
		if (store > 0 && store + 3 < code.Count
			&& code[store - 1].OpCode.Code is CilCode.Newobj && code[store - 1].Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsClosure(type)
			&& code[store + 1].OpCode.Code is CilCode.Ldarg_0
			&& code[store + 2].IsLdloc() && code[store + 2].GetLocalVariable(body.LocalVariables) == local
			&& ClosureRules.IsHoisted(code[store + 3], CilCode.Stfld))
		{
			(start, length) = (store - 1, CreationLength);
			return (IFieldDescriptor)code[store + 3].Operand!;
		}
		(start, length) = (store - 2, LoadLength);
		return store > 1 && code[store - 2].OpCode.Code is CilCode.Ldarg_0 && ClosureRules.IsHoisted(code[store - 1], CilCode.Ldfld) ? (IFieldDescriptor)code[store - 1].Operand! : null;
	}

	private static GeneratedBody Rewrite(GeneratedBody body, Dictionary<CilLocalVariable, object> fields, Dictionary<int, int> stores)
	{
		CilInstruction[] old = [.. body.Body.Instructions];
		List<CilInstruction> code = [];
		int[] positions = new int[old.Length];
		for (int i = 0; i < old.Length; i++)
		{
			positions[i] = code.Count;
			if (stores.TryGetValue(i, out int length) && length == LoadLength)
			{
				// A branch can lead here, and then nothing is left to do.
				old[i].ReplaceWithNop();
				code.Add(old[i]);
				i += LoadLength - 1;
			}
			else if (length == CreationLength)
			{
				// A branch can lead to the instruction that creates the object, so that one becomes the first of the new ones.
				CilInstruction create = old[i] is InlinedCall inlined ? new InlinedCall(inlined.OpCode, (IMethodDescriptor)inlined.Operand!, inlined.Frames) : new CilInstruction(old[i].OpCode, old[i].Operand);
				old[i].ReplaceWith(CilOpCodes.Ldarg_0);
				code.AddRange([old[i], create, old[i + 4]]);
				positions[i] = code.Count - 2;
				i += CreationLength - 1;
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
			// The numbers behind those of the instructions stand for exceptions that arrive at a try block.
			int instruction = point.Instruction >= old.Length ? point.Instruction - old.Length + code.Count
				: stores.GetValueOrDefault(point.Instruction) == CreationLength ? positions[point.Instruction] - 1
				: positions[point.Instruction];
			ImmutableArray<LocalBinding> locals = [.. point.Locals.Where(l => !fields.ContainsKey(body.Body.LocalVariables[l.Local]))];
			return new CutPoint(point.Block, instruction, locals)
			{
				Handlers = [.. point.Handlers.Select(h => h with { Target = h.Target < 0 ? h.Target : positions[h.Target] })],
			};
		}
	}
}
