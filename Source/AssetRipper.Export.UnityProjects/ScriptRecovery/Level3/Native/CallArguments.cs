using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The arguments of a call, read from the registers and the stack at the call.
/// </summary>
internal sealed class CallArguments : ICallArguments
{
	private readonly TermFactory terms;
	private readonly NativeState state;
	private readonly ManagedMemory memory;
	private readonly int calleeStackPointer;

	/// <summary>
	/// Creates the arguments of one call.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="state">The state at the call. It must not change while the arguments are used.</param>
	/// <param name="memory">Knows structures and the locations that by-reference arguments mean.</param>
	/// <param name="calleeStackPointer">The offset of the stack pointer when the callee starts, where the return address is.</param>
	public CallArguments(TermFactory terms, NativeState state, ManagedMemory memory, int calleeStackPointer)
	{
		this.terms = terms;
		this.state = state;
		this.memory = memory;
		this.calleeStackPointer = calleeStackPointer;
	}

	public ImmutableArray<Term>? Read(MethodPlacement placement)
	{
		ImmutableArray<Term>.Builder result = ImmutableArray.CreateBuilder<Term>(placement.Arguments.Length);
		foreach (ArgumentPlacement argument in placement.Arguments)
		{
			Term? value = argument.Type.Kind switch
			{
				ManagedTypeKind.Struct => ReadStructure(argument),
				ManagedTypeKind.ByReference => memory.Addresses.Find(Read(argument.Pieces[0]), argument.Type.ElementType!),
				_ => Read(argument.Pieces[0]),
			};
			if (value is null)
			{
				return null;
			}
			result.Add(value);
		}
		return result.ToImmutable();
	}

	public Term ReadMethodInfo(MethodPlacement placement)
	{
		if (placement.MethodInfo.IsOnStack && state.Frame.FindVariable(calleeStackPointer + placement.MethodInfo.StackOffset, 8) is not null)
		{
			// A method with this many arguments is only one of several that the call could mean, and it is not this one.
			return terms.Undefined(64);
		}
		return Read(new PlacedPiece(placement.MethodInfo, 0, 8));
	}

	public ManagedType? FindBox(Term address)
	{
		return StackBox.FindType(terms, state, address);
	}

	/// <summary>
	/// Where on the stack a callee puts a large return value, or null if it returns none.
	/// </summary>
	/// <exception cref="StubException">
	/// It goes somewhere else. Then it is not certain that the callee cannot see the place while it still runs.
	/// </exception>
	public int? ReadReturnBuffer(MethodPlacement placement)
	{
		return placement.ReturnBuffer is { } location
			? NativeState.GetStackOffset(Read(new PlacedPiece(location, 0, 8))) ?? throw new StubException(StubReason.StructValue, "return value outside the stack")
			: null;
	}

	/// <summary>
	/// The places on the stack of the structures that are passed by their address. They belong to the callee, which can change them.
	/// </summary>
	public ImmutableArray<(int Offset, int Size)> FindCopies(MethodPlacement placement)
	{
		return [.. placement.Arguments
			.Where(a => a.IsIndirect)
			.Select(a => (NativeState.GetStackOffset(Read(a.Pieces[0])) ?? throw new StubException(StubReason.StructValue), memory.Structures.GetSize(a.Type)))];
	}

	private Term Read(PlacedPiece piece)
	{
		return piece.Location.IsOnStack
			? memory.ReadStack(state, calleeStackPointer + piece.Location.StackOffset, piece.Size)
			: terms.Truncate(state.Read(piece.Location.Register), piece.Size * 8);
	}

	/// <summary>
	/// Reads a structure leaf by leaf, or returns null if the caller certainly passes something else.
	/// </summary>
	private Term? ReadStructure(ArgumentPlacement argument)
	{
		if (!argument.IsIndirect)
		{
			return memory.Structures.Read(argument.Pieces, argument.Type, Read);
		}
		Term address = Read(argument.Pieces[0]);
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			return memory.ReadStructure(state, offset, argument.Type);
		}
		if (address.Contains(TermContents.RuntimeValue))
		{
			// This may be an address of which nothing is known.
			throw new StubException(StubReason.StructValue);
		}
		// Every caller copies such a structure to its own stack, so nothing else is the address of one.
		return null;
	}
}
