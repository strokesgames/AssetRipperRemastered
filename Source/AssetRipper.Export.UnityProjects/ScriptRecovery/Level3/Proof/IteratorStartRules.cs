using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that a method creates the object for the states of an iterator in the way that a C# compiler does it.
/// </summary>
/// <remarks>
/// The compiler moves the whole code of an iterator into a class of its own. What is left of the method creates an object of that class,
/// copies the arguments into its fields and returns it. The decompiler only puts the code back if the method does exactly that and
/// nothing else. Otherwise the name of a class would remain that no source code can have.
/// </remarks>
internal static class IteratorStartRules
{
	/// <summary>
	/// The state of an object that was not asked for an enumerator yet, which is that of an <see cref="IEnumerable{T}"/>.
	/// </summary>
	private const int WaitsForEnumerator = -2;

	/// <summary>
	/// Describes the first thing that a compiler would not write, or returns null.
	/// </summary>
	/// <param name="method">The method, which need not be an iterator.</param>
	/// <param name="body">Its body.</param>
	public static string? FindProblem(MethodDefinition method, CilMethodBody body)
	{
		CilInstructionCollection code = body.Instructions;
		int start = -1;
		for (int i = 0; i < code.Count; i++)
		{
			if (code[i].OpCode.Code is CilCode.Newobj && code[i].Operand is IMethodDescriptor { DeclaringType: { } type } && SourceNames.IsStateMachine(type) && !IsInside(method, type))
			{
				start = i;
				break;
			}
		}
		return start < 0 || IsStart(body, start) ? null : $"instruction {start} creates {((IMethodDescriptor)code[start].Operand!).DeclaringType} in another way";
	}

	/// <summary>
	/// Whether a method belongs to a type. <c>GetEnumerator</c> of the class creates objects of the class, too. The code of the iterator in
	/// <c>MoveNext</c> only does that through the method.
	/// </summary>
	private static bool IsInside(MethodDefinition method, ITypeDescriptor type)
	{
		string? name = (type is TypeSpecification { Signature: { } signature } ? signature.GetUnderlyingTypeDefOrRef() : type)?.FullName;
		for (TypeDefinition? current = method.DeclaringType; current is not null; current = current.DeclaringType)
		{
			if (current.FullName == name)
			{
				return method.Name != "MoveNext";
			}
		}
		return false;
	}

	private static bool IsStart(CilMethodBody body, int create)
	{
		CilInstructionCollection code = body.Instructions;
		if (create != 1 || !code[0].IsLdcI4() || code[0].GetLdcI4Constant() is not (0 or WaitsForEnumerator) || body.ExceptionHandlers.Count > 0)
		{
			return false;
		}
		ITypeDescriptor type = ((IMethodDescriptor)code[create].Operand!).DeclaringType!;
		int position = create + 1;
		CilLocalVariable? local = null;
		if (position < code.Count && code[position].IsStloc())
		{
			local = code[position++].GetLocalVariable(body.LocalVariables);
		}
		HashSet<string> fields = [];
		HashSet<int> arguments = [];
		while (position + 2 < code.Count && IsObject(code[position], true))
		{
			position++;
			if (!code[position].IsLdarg() || !arguments.Add(GetArgument(code[position])))
			{
				return false;
			}
			position++;
			if (code[position].OpCode.Code is CilCode.Ldobj && code[position - 1].OpCode.Code is CilCode.Ldarg_0)
			{
				// The object of a method of a structure is copied.
				position++;
			}
			if (code[position].OpCode.Code is not CilCode.Stfld
				|| code[position].Operand is not IFieldDescriptor { DeclaringType: { } owner, Name.Value: { } field }
				|| owner.FullName != type.FullName
				|| !fields.Add(field))
			{
				return false;
			}
			position++;
		}
		if (local is not null)
		{
			if (position >= code.Count || !IsObject(code[position], false))
			{
				return false;
			}
			position++;
		}
		return position == code.Count - 1 && code[position].OpCode.Code is CilCode.Ret;

		bool IsObject(CilInstruction instruction, bool stays)
		{
			return local is null ? stays && instruction.OpCode.Code is CilCode.Dup : instruction.IsLdloc() && instruction.GetLocalVariable(body.LocalVariables) == local;
		}
	}

	private static int GetArgument(CilInstruction instruction)
	{
		return instruction.OpCode.Code switch
		{
			CilCode.Ldarg_0 => 0,
			CilCode.Ldarg_1 => 1,
			CilCode.Ldarg_2 => 2,
			CilCode.Ldarg_3 => 3,
			_ => instruction.Operand is AsmResolver.DotNet.Collections.Parameter parameter ? parameter.MethodSignatureIndex : Convert.ToInt32(instruction.Operand, System.Globalization.CultureInfo.InvariantCulture),
		};
	}
}
