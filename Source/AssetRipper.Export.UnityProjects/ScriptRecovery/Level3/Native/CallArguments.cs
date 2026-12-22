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
	private readonly ITypeLayout types;
	private readonly int calleeStackPointer;

	/// <summary>
	/// Creates the arguments of one call.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="state">The state at the call. It must not change while the arguments are used.</param>
	/// <param name="types">The layout of structures.</param>
	/// <param name="calleeStackPointer">The offset of the stack pointer when the callee starts, where the return address is.</param>
	public CallArguments(TermFactory terms, NativeState state, ITypeLayout types, int calleeStackPointer)
	{
		this.terms = terms;
		this.state = state;
		this.types = types;
		this.calleeStackPointer = calleeStackPointer;
	}

	public ImmutableArray<Term>? Read(MethodPlacement placement)
	{
		ImmutableArray<Term>.Builder result = ImmutableArray.CreateBuilder<Term>(placement.Arguments.Length);
		foreach (ArgumentPlacement argument in placement.Arguments)
		{
			Term? value = argument.Type.Kind is ManagedTypeKind.Struct ? ReadStructure(argument) : Read(argument.Pieces[0]);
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
		return Read(new PlacedPiece(placement.MethodInfo, 0, 8));
	}

	private Term Read(PlacedPiece piece)
	{
		return piece.Location.IsOnStack
			? state.Frame.Load(terms, calleeStackPointer + piece.Location.StackOffset, piece.Size)
			: terms.Truncate(state.Read(piece.Location.Register), piece.Size * 8);
	}

	/// <summary>
	/// Reads a structure leaf by leaf, or returns null if the caller certainly passes something else.
	/// </summary>
	private Term? ReadStructure(ArgumentPlacement argument)
	{
		ImmutableArray<LayoutLeaf> leaves = types.GetLeaves(argument.Type) ?? throw new StubException(StubReason.UnknownTypeLayout, argument.Type.ToString());
		if (!argument.IsIndirect)
		{
			return terms.Aggregate(argument.Type, [.. leaves.Select(l => ReadLeaf(argument, l))]);
		}
		Term address = Read(argument.Pieces[0]);
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			return terms.Aggregate(argument.Type, [.. leaves.Select(l => state.Frame.Load(terms, offset + l.Offset, l.Size))]);
		}
		if (address.Contains(TermContents.RuntimeValue))
		{
			// This may be a structure that the method itself got as an argument.
			throw new StubException(StubReason.StructValue);
		}
		// Every caller copies such a structure to its own stack, so nothing else is the address of one.
		return null;
	}

	private Term ReadLeaf(ArgumentPlacement argument, LayoutLeaf leaf)
	{
		foreach (PlacedPiece piece in argument.Pieces)
		{
			if (leaf.Offset >= piece.ValueOffset && leaf.Offset + leaf.Size <= piece.ValueOffset + piece.Size)
			{
				return terms.Extract(Read(piece), (leaf.Offset - piece.ValueOffset) * 8, leaf.Type.Width);
			}
		}
		throw new StubException(StubReason.UnknownTypeLayout, argument.Type.ToString());
	}
}
