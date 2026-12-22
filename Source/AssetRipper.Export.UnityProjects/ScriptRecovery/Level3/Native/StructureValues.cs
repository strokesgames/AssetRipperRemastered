using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Turns structure values into bytes in registers and on the stack, and back.
/// </summary>
/// <remarks>
/// A structure is always one term, which is made of its leaves. Padding between them has no value: it is undefined when a structure is
/// written, and is never looked at when one is read.
/// </remarks>
internal sealed class StructureValues
{
	private readonly TermFactory terms;
	private readonly ITypeLayout types;

	/// <param name="terms">The factory of the method.</param>
	/// <param name="types">The layout of structures.</param>
	public StructureValues(TermFactory terms, ITypeLayout types)
	{
		this.terms = terms;
		this.types = types;
	}

	/// <summary>
	/// The size of a structure in bytes.
	/// </summary>
	/// <exception cref="StubException">It is not known.</exception>
	public int GetSize(ManagedType type)
	{
		return types.GetSize(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}

	/// <summary>
	/// The bytes of a part of a structure that no leaf crosses.
	/// </summary>
	/// <param name="structure">The structure.</param>
	/// <param name="type">Its type.</param>
	/// <param name="offset">The offset of the first byte.</param>
	/// <param name="size">The number of bytes.</param>
	/// <exception cref="StubException">The layout is not known, or a leaf is only partly in the range.</exception>
	public Term GetBytes(Term structure, ManagedType type, int offset, int size)
	{
		// The parts from the most significant to the least.
		List<Term> parts = [];
		int end = offset + size;
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		for (int i = leaves.Length - 1; i >= 0; i--)
		{
			LayoutLeaf leaf = leaves[i];
			if (leaf.Offset >= offset + size || leaf.Offset + leaf.Size <= offset)
			{
				continue;
			}
			if (leaf.Offset < offset || leaf.Offset + leaf.Size > end)
			{
				throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
			}
			AddPadding(parts, end - leaf.Offset - leaf.Size);
			parts.Add(terms.Member(structure, i, leaf.Type));
			end = leaf.Offset;
		}
		AddPadding(parts, end - offset);
		return terms.Concat([.. parts]);
	}

	/// <summary>
	/// Writes a structure to the stack.
	/// </summary>
	/// <param name="frame">The memory.</param>
	/// <param name="offset">Where it starts.</param>
	/// <param name="structure">The structure.</param>
	/// <param name="type">Its type.</param>
	public void Write(StackFrame frame, int offset, Term structure, ManagedType type)
	{
		frame.Forget(offset, GetSize(type));
		ImmutableArray<LayoutLeaf> leaves = GetLeaves(type);
		for (int i = 0; i < leaves.Length; i++)
		{
			frame.Initialize(offset + leaves[i].Offset, terms.Member(structure, i, leaves[i].Type));
		}
	}

	/// <summary>
	/// Reads a structure from the stack.
	/// </summary>
	/// <inheritdoc cref="Write"/>
	public Term Read(StackFrame frame, int offset, ManagedType type)
	{
		return terms.Aggregate(type, [.. GetLeaves(type).Select(l => frame.Load(terms, offset + l.Offset, l.Size))]);
	}

	/// <summary>
	/// Puts a structure together from the places where its parts are passed.
	/// </summary>
	/// <param name="pieces">The parts.</param>
	/// <param name="type">The type of the structure.</param>
	/// <param name="readPiece">Reads the value of a part.</param>
	public Term Read(ImmutableArray<PlacedPiece> pieces, ManagedType type, Func<PlacedPiece, Term> readPiece)
	{
		return terms.Aggregate(type, [.. GetLeaves(type).Select(ReadLeaf)]);

		Term ReadLeaf(LayoutLeaf leaf)
		{
			foreach (PlacedPiece piece in pieces)
			{
				if (leaf.Offset >= piece.ValueOffset && leaf.Offset + leaf.Size <= piece.ValueOffset + piece.Size)
				{
					return terms.Extract(readPiece(piece), (leaf.Offset - piece.ValueOffset) * 8, leaf.Type.Width);
				}
			}
			throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
		}
	}

	/// <summary>
	/// The leaves of a structure.
	/// </summary>
	/// <exception cref="StubException">They are not known.</exception>
	public ImmutableArray<LayoutLeaf> GetLeaves(ManagedType type)
	{
		return types.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
	}

	private void AddPadding(List<Term> parts, int size)
	{
		if (size > 0)
		{
			parts.Add(terms.Undefined(size * 8));
		}
	}
}
