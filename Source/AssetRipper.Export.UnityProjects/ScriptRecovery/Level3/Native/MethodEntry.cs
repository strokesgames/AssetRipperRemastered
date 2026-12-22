using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The registers and the stack when a method starts, and what must hold of them when it ends.
/// </summary>
internal sealed class MethodEntry
{
	private const int StackSlotSize = 8;
	private const int NarrowWidth = 32;
	private readonly ICallingConvention convention;
	private readonly TermFactory terms;
	private readonly ManagedType returnType;
	private readonly StructureValues structures;
	private readonly NativeState initial;
	private readonly int? returnBuffer;

	/// <summary>
	/// How the method takes its arguments and returns its value.
	/// </summary>
	public MethodPlacement Placement { get; }

	public MethodEntry(ManagedMethod method, ICallingConvention convention, ITypeLayout types, TermFactory terms)
	{
		this.convention = convention;
		this.terms = terms;
		returnType = method.ReturnType;
		structures = new StructureValues(terms, types);
		Placement = convention.GetPlacement(method);
		initial = new NativeState(terms, new StackFrame(StackFrame.ReturnAddressSize + GetArgumentSize(convention, Placement)));
		for (int i = 0; i < Placement.Arguments.Length; i++)
		{
			ArgumentPlacement argument = Placement.Arguments[i];
			Term value = terms.Argument(i, argument.Type);
			if (argument.Type.Kind is ManagedTypeKind.Struct)
			{
				EnterStructure(value, i, argument);
				continue;
			}
			if (Placement.AreNarrowArgumentsExtended && argument.Type.Kind is ManagedTypeKind.Integer && value.Width < NarrowWidth)
			{
				value = argument.Type.IsSigned ? terms.SignExtend(value, NarrowWidth) : terms.ZeroExtend(value, NarrowWidth);
			}
			Set(argument.Pieces[0].Location, value);
		}
		Set(Placement.MethodInfo, terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodInfo), 64));
		if (Placement.ReturnBuffer is { } buffer)
		{
			returnBuffer = initial.Frame.AddLentMemory(Placement.Arguments.Length, structures.GetSize(returnType));
			Set(buffer, GetStackAddress(returnBuffer.Value));
		}
	}

	/// <summary>
	/// The value that the method returns, which is a structure if its return type is one.
	/// </summary>
	/// <param name="state">The state at the end of the method.</param>
	/// <exception cref="StubException">
	/// The method does not return the address of a large structure, which every compiled method does.
	/// </exception>
	public Term ReadReturnValue(NativeState state)
	{
		if (returnBuffer is { } buffer)
		{
			return state.Read(Register.RAX) == GetStackAddress(buffer)
				? structures.Read(state.Frame, buffer, returnType)
				: throw new StubException(StubReason.UndefinedValue, "address of the return value");
		}
		return returnType.Kind is ManagedTypeKind.Struct
			? structures.Read(Placement.ReturnPieces, returnType, p => terms.Truncate(state.Read(p.Location.Register), p.Size * 8))
			: terms.Truncate(state.Read(Placement.ReturnPieces[0].Location.Register), returnType.Width);
	}

	/// <summary>
	/// A new state for the first instruction.
	/// </summary>
	public NativeState CreateState()
	{
		return initial.Clone();
	}

	/// <summary>
	/// A new state of which nothing is known.
	/// </summary>
	/// <param name="getUndefined">The value for each register.</param>
	public NativeState CreateEmptyState(Func<StateLocation, Term> getUndefined)
	{
		return initial.CreateEmpty(getUndefined);
	}

	/// <summary>
	/// The undefined values in the registers and on the stack when the method starts.
	/// </summary>
	public HashSet<Term> GetUndefinedValues()
	{
		HashSet<Term> result = [];
		Stack<Term> pending = new(initial.GetValues());
		while (pending.TryPop(out Term? value))
		{
			if (value.Kind is TermKind.Undefined)
			{
				result.Add(value);
			}
			else if (value.Contains(TermContents.Undefined))
			{
				foreach (Term argument in value.Arguments)
				{
					pending.Push(argument);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Checks that the method leaves the stack and the registers of its caller as it found them.
	/// </summary>
	/// <remarks>
	/// Every compiled method does. If it does not look like it, an instruction or a call was misunderstood.
	/// </remarks>
	/// <exception cref="StubException">A register is not what it was.</exception>
	public void CheckRestored(NativeState state)
	{
		for (int i = 0; i < NativeState.RegisterCount; i++)
		{
			CheckRestored(state, Register.RAX + i);
			CheckRestored(state, Register.XMM0 + i);
		}
	}

	/// <summary>
	/// The number of bytes above the return address that a callee may use: its arguments on the stack, and the space for them.
	/// </summary>
	public static int GetArgumentSize(ICallingConvention convention, MethodPlacement placement)
	{
		int end = StackFrame.ReturnAddressSize + convention.ShadowSpace;
		foreach (ArgumentPlacement argument in placement.Arguments)
		{
			foreach (PlacedPiece piece in argument.Pieces.Where(p => p.Location.IsOnStack))
			{
				end = int.Max(end, piece.Location.StackOffset + (piece.Size + StackSlotSize - 1) / StackSlotSize * StackSlotSize);
			}
		}
		if (placement.MethodInfo.IsOnStack)
		{
			end = int.Max(end, placement.MethodInfo.StackOffset + StackSlotSize);
		}
		return end - StackFrame.ReturnAddressSize;
	}

	/// <summary>
	/// Puts the parts of a structure where they are passed, or a copy of it into memory that only its address leads to.
	/// </summary>
	private void EnterStructure(Term value, int index, ArgumentPlacement argument)
	{
		if (argument.IsIndirect)
		{
			int offset = initial.Frame.AddLentMemory(index, structures.GetSize(argument.Type));
			structures.Write(initial.Frame, offset, value, argument.Type);
			Set(argument.Pieces[0].Location, GetStackAddress(offset));
			return;
		}
		foreach (PlacedPiece piece in argument.Pieces)
		{
			Set(piece.Location, structures.GetBytes(value, argument.Type, piece.ValueOffset, piece.Size));
		}
	}

	private Term GetStackAddress(int offset)
	{
		return terms.Add(terms.StackPointer(), terms.SignedConstant(offset, 64));
	}

	private void Set(NativeLocation location, Term value)
	{
		if (location.IsOnStack)
		{
			initial.Frame.Initialize(location.StackOffset, value);
		}
		else
		{
			initial.WriteLow(location.Register, value);
		}
	}

	private void CheckRestored(NativeState state, Register register)
	{
		if ((register is Register.RSP || convention.IsPreserved(register)) && state.Read(register) != initial.Read(register))
		{
			throw new StubException(StubReason.UndefinedValue, $"{register} is not restored");
		}
	}
}
