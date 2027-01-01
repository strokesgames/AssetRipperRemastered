using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Where a method is and what its arguments, locals and evaluation stack hold.
/// </summary>
internal sealed class IlState
{
	private readonly List<IlValue> stack = [];
	private int current;

	/// <summary>
	/// The method that contains the IL.
	/// </summary>
	public ManagedMethod Method { get; }

	/// <summary>
	/// The IL.
	/// </summary>
	public IlCode Code { get; }

	/// <summary>
	/// Whether the IL is original code, of which the question is what IL2CPP makes of it. Generated IL has to do the same by itself.
	/// </summary>
	public bool IsInputOfIl2Cpp { get; }

	/// <summary>
	/// The index of the instruction that comes next. A branch changes it.
	/// </summary>
	public int Next { get; set; }

	/// <summary>
	/// The IL arguments, counting <c>this</c>.
	/// </summary>
	public ImmutableArray<IlSlot> Arguments { get; }

	/// <summary>
	/// The IL locals.
	/// </summary>
	public ImmutableArray<IlSlot> Locals { get; }

	/// <summary>
	/// The exception that arrives at a <c>try</c> block, if <see cref="Next"/> stands for that, otherwise null.
	/// </summary>
	public Term? Incoming { get; init; }

	/// <summary>
	/// The handlers that run, from the outside to the inside.
	/// </summary>
	public List<OpenHandler> Handlers { get; } = [];

	/// <summary>
	/// The values on the evaluation stack.
	/// </summary>
	public IReadOnlyList<IlValue> Stack => stack;

	/// <summary>
	/// The number of values on the evaluation stack.
	/// </summary>
	public int StackDepth => stack.Count;

	public IlState(ManagedMethod method, IlCode code, int next, ImmutableArray<IlSlot> arguments, ImmutableArray<IlSlot> locals, bool isInputOfIl2Cpp = false)
	{
		Method = method;
		Code = code;
		Next = next;
		Arguments = arguments;
		Locals = locals;
		IsInputOfIl2Cpp = isInputOfIl2Cpp;
	}

	/// <summary>
	/// Starts an instruction, after which the next one follows if it is no branch.
	/// </summary>
	public void MoveTo(int index)
	{
		current = index;
		Next = index + 1;
	}

	/// <summary>
	/// What kind of values are on the evaluation stack.
	/// </summary>
	public ImmutableArray<IlStackEntry> GetShape()
	{
		return [.. stack.Select(v => new IlStackEntry(v.Kind, v.Kind is IlStackKind.Struct or IlStackKind.ByReference ? v.Type : null))];
	}

	/// <summary>
	/// Removes everything from the evaluation stack.
	/// </summary>
	public void ClearStack()
	{
		stack.Clear();
	}

	public void Push(IlValue value)
	{
		stack.Add(value);
	}

	/// <exception cref="IlEvaluationException">The stack is empty.</exception>
	public IlValue Pop()
	{
		if (stack.Count == 0)
		{
			throw IlEvaluationException.Invalid($"{Code.Instructions[current].OpCode.Mnemonic} at {current} takes a value from an empty stack");
		}
		IlValue value = stack[^1];
		stack.RemoveAt(stack.Count - 1);
		return value;
	}

	/// <summary>
	/// The argument that an instruction names.
	/// </summary>
	public IlSlot GetArgument(CilInstruction instruction)
	{
		int index = instruction.OpCode.Code switch
		{
			CilCode.Ldarg_0 => 0,
			CilCode.Ldarg_1 => 1,
			CilCode.Ldarg_2 => 2,
			CilCode.Ldarg_3 => 3,
			_ => GetIndex(instruction.Operand),
		};
		return index >= 0 && index < Arguments.Length ? Arguments[index] : throw IlEvaluationException.Invalid($"there is no argument {index}");
	}

	/// <summary>
	/// The local that an instruction names.
	/// </summary>
	public IlSlot GetLocal(CilInstruction instruction)
	{
		int index = instruction.OpCode.Code switch
		{
			CilCode.Ldloc_0 or CilCode.Stloc_0 => 0,
			CilCode.Ldloc_1 or CilCode.Stloc_1 => 1,
			CilCode.Ldloc_2 or CilCode.Stloc_2 => 2,
			CilCode.Ldloc_3 or CilCode.Stloc_3 => 3,
			_ => GetIndex(instruction.Operand),
		};
		return index >= 0 && index < Locals.Length ? Locals[index] : throw IlEvaluationException.Invalid($"there is no local {index}");
	}

	private static int GetIndex(object? operand)
	{
		return operand switch
		{
			Parameter parameter => parameter.MethodSignatureIndex,
			CilLocalVariable local => local.Index,
			byte number => number,
			sbyte number => unchecked((byte)number),
			short number => unchecked((ushort)number),
			ushort number => number,
			int number => number,
			_ => -1,
		};
	}
}
