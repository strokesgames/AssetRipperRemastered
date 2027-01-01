using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Finds the fields in which a compiler keeps a delegate by what the code does with them.
/// </summary>
/// <remarks>
/// <para>
/// An obfuscator can have taken away the name and the attribute. The decompiler still knows such a field and shows the method in its place.
/// </para>
/// <para>
/// All code that can see the field has to do the same with it: it loads the field, and if there is nothing in it, it creates a delegate for
/// always the same method and stores it, and does nothing else. Then nobody can tell whether the field was empty.
/// </para>
/// </remarks>
internal static class KeptDelegates
{
	private static readonly ConditionalWeakTable<TypeDefinition, HashSet<FieldDefinition>> known = [];

	/// <summary>
	/// Whether a field is one of them.
	/// </summary>
	public static bool Contains(FieldDefinition field)
	{
		if (field.DeclaringType is not { } type || !IsHidden(field))
		{
			return false;
		}
		while (type.DeclaringType is { } outer)
		{
			type = outer;
		}
		return known.GetValue(type, FindAll).Contains(field);
	}

	/// <summary>
	/// Whether only the code of the type around it can see the field.
	/// </summary>
	private static bool IsHidden(FieldDefinition field)
	{
		return field.IsPrivate || field.DeclaringType!.IsNestedPrivate;
	}

	private static HashSet<FieldDefinition> FindAll(TypeDefinition type)
	{
		TypeDefinition[] types = [.. GetTypes(type)];
		HashSet<FieldDefinition> fields = [.. types.SelectMany(t => t.Fields).Where(f => IsHidden(f) && DelegateCaches.IsDelegate(f))];
		if (fields.Count == 0)
		{
			return [];
		}
		HashSet<string> names = fields.Select(f => f.Name!.Value).ToHashSet(StringComparer.Ordinal);
		Dictionary<FieldDefinition, string> targets = [];
		foreach (CilMethodBody body in types.SelectMany(t => t.Methods).Select(m => m.CilMethodBody).OfType<CilMethodBody>())
		{
			Dictionary<FieldDefinition, List<int>> accesses = [];
			for (int i = 0; i < body.Instructions.Count; i++)
			{
				if (body.Instructions[i].Operand is IFieldDescriptor operand && names.Contains(operand.Name!) && operand.TryResolve(type.DeclaringModule?.RuntimeContext, out FieldDefinition? field) && fields.Contains(field))
				{
					if (!accesses.TryGetValue(field, out List<int>? list))
					{
						accesses.Add(field, list = []);
					}
					list.Add(i);
				}
			}
			foreach ((FieldDefinition field, List<int> list) in accesses)
			{
				if (FindTarget(body, list) is not { } target || (targets.TryGetValue(field, out string? other) && other != target))
				{
					fields.Remove(field);
				}
				else
				{
					targets[field] = target;
				}
			}
		}
		fields.IntersectWith(targets.Keys);
		return fields;
	}

	/// <summary>
	/// The method of the delegate if a body only fills an empty field and uses what is in it then, or null.
	/// </summary>
	/// <param name="body">The body.</param>
	/// <param name="accesses">The indices of the instructions that name the field.</param>
	private static string? FindTarget(CilMethodBody body, List<int> accesses)
	{
		string? result = null;
		for (int i = 0; i < accesses.Count; i += 2)
		{
			if (i + 1 == accesses.Count || FindTarget(body.Instructions, accesses[i], accesses[i + 1]) is not { } target || (result ?? target) != target)
			{
				return null;
			}
			result = target;
		}
		return result;
	}

	private static string? FindTarget(CilInstructionCollection instructions, int load, int store)
	{
		if (instructions[load].OpCode.Code is not (CilCode.Ldsfld or CilCode.Ldfld) || instructions[store].OpCode.Code is not (CilCode.Stsfld or CilCode.Stfld))
		{
			return null;
		}
		// Between the branch and the store, there is nothing but the new delegate.
		string? target = null;
		int branch = store - 1;
		for (; branch > load && !instructions[branch].IsConditionalBranch(); branch--)
		{
			CilInstruction instruction = instructions[branch];
			switch (instruction.OpCode.Code)
			{
				case CilCode.Ldftn when target is null:
					target = ((IMethodDescriptor)instruction.Operand!).FullName;
					break;
				case CilCode.Newobj or CilCode.Ldnull or CilCode.Dup or CilCode.Pop or CilCode.Nop:
					break;
				default:
					if (!instruction.IsLdloc() && !instruction.IsStloc() && !instruction.IsLdarg())
					{
						return null;
					}
					break;
			}
		}
		if (branch == load || target is null || !SkipsOnly(instructions, branch, store))
		{
			return null;
		}
		return TestsLoaded(instructions, load, branch) ? target : null;
	}

	/// <summary>
	/// Whether a branch goes to the first instruction behind a store that does something else than to move the new delegate.
	/// </summary>
	private static bool SkipsOnly(CilInstructionCollection instructions, int branch, int store)
	{
		if (instructions[branch].Operand is not ICilLabel label)
		{
			return false;
		}
		for (int i = store + 1; i < instructions.Count; i++)
		{
			if (instructions[i].Offset == label.Offset)
			{
				return true;
			}
			if (!instructions[i].IsLdloc() && !instructions[i].IsStloc() && instructions[i].OpCode.Code is not CilCode.Nop)
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a branch asks if there was something in the field, and nobody has asked before.
	/// </summary>
	private static bool TestsLoaded(CilInstructionCollection instructions, int load, int branch)
	{
		bool isCompared = branch - 2 > load && instructions[branch - 1].OpCode.Code is CilCode.Ceq && instructions[branch - 2].OpCode.Code is CilCode.Ldnull;
		// The field has to be empty where the delegate is created.
		CilCode code = instructions[branch].OpCode.Code;
		if (isCompared ? code is not (CilCode.Brfalse or CilCode.Brfalse_S) : code is not (CilCode.Brtrue or CilCode.Brtrue_S))
		{
			return false;
		}
		int tested = isCompared ? branch - 3 : branch - 1;
		if (tested == load || (tested == load + 1 && instructions[tested].OpCode.Code is CilCode.Dup))
		{
			return true;
		}
		if (tested <= load + 1 || !instructions[load + 1].IsStloc() || !instructions[tested].IsLdloc())
		{
			return false;
		}
		CilLocalVariable local = instructions[tested].GetLocalVariable(instructions.Owner.LocalVariables);
		return instructions[load + 1].GetLocalVariable(instructions.Owner.LocalVariables) == local
			&& !Enumerable.Range(load + 2, tested - load - 2).Any(i => instructions[i].IsBranch() || ((instructions[i].IsLdloc() || instructions[i].IsStloc()) && instructions[i].GetLocalVariable(instructions.Owner.LocalVariables) == local));
	}

	private static IEnumerable<TypeDefinition> GetTypes(TypeDefinition type)
	{
		return type.NestedTypes.SelectMany(GetTypes).Prepend(type);
	}
}
