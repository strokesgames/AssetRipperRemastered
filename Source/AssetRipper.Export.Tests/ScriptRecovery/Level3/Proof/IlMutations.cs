using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Makes one small mistake at a time in the IL of a sample.
/// </summary>
internal static class IlMutations
{
	/// <summary>
	/// The operations that are easily confused with each other.
	/// </summary>
	private static readonly ImmutableArray<ImmutableArray<CilOpCode>> SimilarOperations =
	[
		[CilOpCodes.Add, CilOpCodes.Sub, CilOpCodes.Mul, CilOpCodes.Div, CilOpCodes.Div_Un, CilOpCodes.Rem, CilOpCodes.And, CilOpCodes.Or, CilOpCodes.Xor],
		[CilOpCodes.Clt, CilOpCodes.Clt_Un, CilOpCodes.Cgt, CilOpCodes.Cgt_Un, CilOpCodes.Ceq],
		[CilOpCodes.Blt_S, CilOpCodes.Blt_Un_S, CilOpCodes.Ble_S, CilOpCodes.Bgt_S, CilOpCodes.Bge_S, CilOpCodes.Bge_Un_S, CilOpCodes.Beq_S, CilOpCodes.Bne_Un_S],
		[CilOpCodes.Brtrue_S, CilOpCodes.Brfalse_S],
		[CilOpCodes.Ldarg_0, CilOpCodes.Ldarg_1],
		[CilOpCodes.Ldloc_0, CilOpCodes.Ldloc_1],
		[CilOpCodes.Stloc_0, CilOpCodes.Stloc_1],
		[CilOpCodes.Conv_I1, CilOpCodes.Conv_U1, CilOpCodes.Conv_I2, CilOpCodes.Conv_U2, CilOpCodes.Conv_I4],
		[CilOpCodes.Call, CilOpCodes.Callvirt],
	];

	/// <summary>
	/// All mistakes for a sample, with a description of each.
	/// </summary>
	public static IEnumerable<(string Description, ProofSample Sample)> GetAll(SampleGame game, ProofSample sample)
	{
		ImmutableArray<CilInstruction> code = sample.Code;
		for (int i = 0; i < code.Length; i++)
		{
			yield return ($"remove {i}", Remove(sample, i));
			yield return ($"repeat {i}", Insert(sample, i, code[i]));
			if (i + 1 < code.Length)
			{
				yield return ($"exchange {i}", sample with { Code = code.SetItem(i, code[i + 1]).SetItem(i + 1, code[i]) });
			}
			foreach (CilInstruction other in GetSimilar(game, code[i], code.Length))
			{
				yield return ($"{i} {Describe(code[i])} -> {Describe(other)}", sample with { Code = code.SetItem(i, other) });
			}
		}
		foreach ((int start, int middle, int end) in FindStatements(code))
		{
			ImmutableArray<CilInstruction> exchanged = [.. code[..start], .. code[middle..end], .. code[start..middle], .. code[end..]];
			yield return ($"exchange statements {start} and {middle}", sample with { Code = exchanged });
		}
	}

	private static IEnumerable<CilInstruction> GetSimilar(SampleGame game, CilInstruction instruction, int length)
	{
		foreach (ImmutableArray<CilOpCode> group in SimilarOperations)
		{
			if (group.Contains(instruction.OpCode))
			{
				foreach (CilOpCode other in group.Where(o => o != instruction.OpCode))
				{
					yield return new CilInstruction(other, instruction.Operand);
				}
			}
		}
		if (instruction.IsLdcI4())
		{
			int value = instruction.GetLdcI4Constant();
			yield return CilInstruction.CreateLdcI4(value + 1);
			yield return CilInstruction.CreateLdcI4(value - 1);
			yield return CilInstruction.CreateLdcI4(~value);
		}
		switch (instruction.Operand)
		{
			case float number:
				yield return new CilInstruction(instruction.OpCode, -number);
				break;
			case string text:
				yield return new CilInstruction(instruction.OpCode, text + " ");
				break;
			case int target:
				for (int i = 0; i < length; i++)
				{
					if (i != target)
					{
						yield return new CilInstruction(instruction.OpCode, i);
					}
				}
				break;
			case int[] targets:
				yield return new CilInstruction(instruction.OpCode, targets.Reverse().ToArray());
				yield return new CilInstruction(instruction.OpCode, targets.Skip(1).ToArray());
				break;
			case FieldDefinition field:
				foreach (FieldDefinition other in game.Scripts.TopLevelTypes.SelectMany(t => t.Fields).Where(f => f != field && f.IsStatic == field.IsStatic))
				{
					yield return new CilInstruction(instruction.OpCode, other);
				}
				break;
			case MethodDefinition method:
				foreach (MethodDefinition other in game.Scripts.TopLevelTypes.SelectMany(t => t.Methods).Where(m => m != method && m.Name != ".cctor"))
				{
					yield return new CilInstruction(instruction.OpCode, other);
				}
				break;
		}
	}

	/// <summary>
	/// Finds neighboring statements, which are pieces that start and end with an empty stack.
	/// </summary>
	private static IEnumerable<(int Start, int Middle, int End)> FindStatements(ImmutableArray<CilInstruction> code)
	{
		if (code.Any(i => i.IsBranch()))
		{
			yield break;
		}
		List<int> ends = [0];
		int depth = 0;
		for (int i = 0; i < code.Length - 1; i++)
		{
			depth += GetStackChange(code[i]);
			if (depth == 0)
			{
				ends.Add(i + 1);
			}
		}
		for (int i = 2; i < ends.Count; i++)
		{
			yield return (ends[i - 2], ends[i - 1], ends[i]);
		}
	}

	private static int GetStackChange(CilInstruction instruction)
	{
		if (instruction.Operand is MethodDefinition method)
		{
			int arguments = method.Signature!.ParameterTypes.Count + (method.Signature.HasThis && instruction.OpCode != CilOpCodes.Newobj ? 1 : 0);
			int results = method.Signature.ReturnsValue || instruction.OpCode == CilOpCodes.Newobj ? 1 : 0;
			return results - arguments;
		}
		return instruction.OpCode.Code switch
		{
			CilCode.Ldfld or CilCode.Conv_I2 => 0,
			CilCode.Stfld => -2,
			CilCode.Stsfld or CilCode.Pop or CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Div or CilCode.Clt or CilCode.Clt_Un => -1,
			_ => instruction.IsStloc() ? -1 : 1,
		};
	}

	private static ProofSample Remove(ProofSample sample, int index)
	{
		return Move(sample, sample.Code.RemoveAt(index), i => i > index ? i - 1 : i);
	}

	private static ProofSample Insert(ProofSample sample, int index, CilInstruction instruction)
	{
		return Move(sample, sample.Code.Insert(index, new CilInstruction(instruction.OpCode, instruction.Operand)), i => i > index ? i + 1 : i);
	}

	/// <summary>
	/// Adapts everything that names an instruction, so that only the mistake itself is left.
	/// </summary>
	private static ProofSample Move(ProofSample sample, ImmutableArray<CilInstruction> code, Func<int, int> move)
	{
		ImmutableArray<CilInstruction> moved = [.. code.Select(i => i.Operand switch
		{
			int target => new CilInstruction(i.OpCode, move(target)),
			int[] targets => new CilInstruction(i.OpCode, targets.Select(move).ToArray()),
			_ => i,
		})];
		return sample with
		{
			Code = moved,
			CutPoints = t => [.. sample.CutPoints(t).Select(c => c with { Instruction = move(c.Instruction) })],
			EmptyCalls = [.. sample.EmptyCalls.Select(move)],
		};
	}

	private static string Describe(CilInstruction instruction)
	{
		string operand = instruction.Operand switch
		{
			null => "",
			int[] targets => $" {string.Join(",", targets)}",
			IMemberDescriptor member => $" {member.DeclaringType?.Name}.{member.Name}",
			_ => $" {instruction.Operand}",
		};
		return instruction.OpCode.Mnemonic + operand;
	}
}
