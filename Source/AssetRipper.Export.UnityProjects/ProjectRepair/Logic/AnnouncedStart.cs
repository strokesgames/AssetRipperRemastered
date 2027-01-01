using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Removes the start that a repair gave to a constructor, so that the rest can be compared with the body from before.
/// </summary>
/// <remarks>
/// Machine code often has the code of the base constructor in it. The recovered body then fills the fields of the base class itself, and C#
/// still wants a call. Such a call does no harm if the constructor does nothing but store values that are zero or that the recovered body
/// stores too, also if one of them is a new and empty collection.
/// </remarks>
internal static class AnnouncedStart
{
	private const int MaximumDepth = 10;

	/// <summary>
	/// Removes the start.
	/// </summary>
	/// <param name="effect">What the repair says that it did.</param>
	/// <param name="constructor">The constructor of the compiled scripts.</param>
	/// <param name="before">The body from before the repair.</param>
	/// <param name="context">Resolves references of the compiled scripts.</param>
	/// <returns>Whether the constructor had this start and it does no harm. If not, nothing is removed.</returns>
	public static bool TryRemove(RepairEffect effect, MethodDefinition constructor, CilMethodBody before, RuntimeContext context)
	{
		if (constructor.CilMethodBody is not { } body)
		{
			return false;
		}
		(int first, int last)? start = effect switch
		{
			RepairEffect.ClearsStructure => FindClear(constructor, body),
			RepairEffect.CallsBaseConstructor => FindBaseCall(constructor, body, before, context),
			_ => null,
		};
		if (start is not (int from, int to))
		{
			return false;
		}
		for (int i = from; i <= to; i++)
		{
			body.Instructions[i].ReplaceWithNop();
		}
		return true;
	}

	/// <summary>
	/// <c>: this()</c> of a structure without such a constructor sets all fields to zero.
	/// </summary>
	private static (int, int)? FindClear(MethodDefinition constructor, CilMethodBody body)
	{
		int index = 0;
		while (index < body.Instructions.Count && body.Instructions[index].OpCode.Code is CilCode.Nop)
		{
			index++;
		}
		return index + 1 < body.Instructions.Count && body.Instructions[index].OpCode.Code is CilCode.Ldarg_0
			&& body.Instructions[index + 1] is { OpCode.Code: CilCode.Initobj, Operand: ITypeDefOrRef type } && type.Name == constructor.DeclaringType!.Name
			? (index, index + 1)
			: null;
	}

	/// <summary>
	/// <c>: base(default, ...)</c>. The values of fields that the source gives them where it declares them come before it.
	/// </summary>
	private static (int, int)? FindBaseCall(MethodDefinition constructor, CilMethodBody body, CilMethodBody before, RuntimeContext context)
	{
		int call = 0;
		while (call < body.Instructions.Count && !IsConstructorCall(body.Instructions[call]))
		{
			call++;
		}
		if (call == body.Instructions.Count || !((IMethodDescriptor)body.Instructions[call].Operand!).TryResolve(context, out MethodDefinition? callee)
			|| callee.DeclaringType == constructor.DeclaringType)
		{
			return null;
		}
		int start = call - 1;
		while (start >= 0 && IsDefaultValue(body.Instructions[start]))
		{
			start--;
		}
		if (start < 0 || body.Instructions[start].OpCode.Code is not CilCode.Ldarg_0)
		{
			return null;
		}
		HashSet<string> stored = [.. before.Instructions.Where(i => i.OpCode.Code is CilCode.Stfld).Select(i => ((IFieldDescriptor)i.Operand!).Name!.Value)];
		return IsHarmless(callee, stored, context, 0) ? (start, call) : null;
	}

	private static bool IsConstructorCall(CilInstruction instruction)
	{
		return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: ".ctor" } };
	}

	private static bool IsNewCollection(CilInstruction instruction)
	{
		if (instruction.Operand is not IMethodDescriptor { DeclaringType: { } type, Signature.ParameterTypes.Count: 0 })
		{
			return false;
		}
		// The name of List<int> would have its type argument in it.
		ITypeDescriptor? collection = type is TypeSpecification { Signature: { } signature } ? signature.GetUnderlyingTypeDefOrRef() : type;
		return PlainCollections.Contains(collection?.Namespace, collection?.Name);
	}

	private static bool IsDefaultValue(CilInstruction instruction)
	{
		return instruction.OpCode.Code is CilCode.Ldnull or CilCode.Conv_I8 or CilCode.Conv_U8 or CilCode.Conv_I or CilCode.Conv_U or CilCode.Initobj or CilCode.Nop
			|| instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
			|| instruction.IsLdloc()
			|| IsZero(instruction);
	}

	private static bool IsZero(CilInstruction instruction)
	{
		return instruction.OpCode.Code is CilCode.Ldnull
			|| (instruction.IsLdcI4() && instruction.GetLdcI4Constant() == 0)
			|| instruction is { OpCode.Code: CilCode.Ldc_I8, Operand: 0L } or { OpCode.Code: CilCode.Ldc_R4, Operand: 0f } or { OpCode.Code: CilCode.Ldc_R8, Operand: 0d };
	}

	/// <summary>
	/// Whether a constructor that only gets zeros stores nothing but zeros, and values that somebody stores again.
	/// </summary>
	private static bool IsHarmless(MethodDefinition constructor, HashSet<string> stored, RuntimeContext context, int depth)
	{
		if (constructor.DeclaringType is { Namespace.Value: "System", Name.Value: nameof(Object) })
		{
			return true;
		}
		if (depth > MaximumDepth || constructor.CilMethodBody is not { ExceptionHandlers.Count: 0 } body)
		{
			return false;
		}
		bool isZero = true;
		foreach (CilInstruction instruction in body.Instructions)
		{
			switch (instruction.OpCode.Code)
			{
				case CilCode.Nop or CilCode.Ret or CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Initobj or CilCode.Conv_I8 or CilCode.Conv_U8 or CilCode.Conv_I or CilCode.Conv_U:
					break;
				case CilCode.Stfld:
					if (!isZero && !stored.Contains(((IFieldDescriptor)instruction.Operand!).Name!.Value))
					{
						return false;
					}
					isZero = true;
					break;
				case CilCode.Call when IsConstructorCall(instruction) && isZero:
					if (!((IMethodDescriptor)instruction.Operand!).TryResolve(context, out MethodDefinition? next) || !IsHarmless(next, stored, context, depth + 1))
					{
						return false;
					}
					break;
				case CilCode.Newobj when IsNewCollection(instruction):
					isZero = false;
					break;
				case CilCode.Ldstr or CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8 or CilCode.Ldnull:
					isZero &= IsZero(instruction);
					break;
				default:
					if (instruction.IsLdcI4())
					{
						isZero &= IsZero(instruction);
					}
					else if (!instruction.IsLdarg() && !instruction.IsLdloc())
					{
						return false;
					}
					break;
			}
		}
		return true;
	}
}
