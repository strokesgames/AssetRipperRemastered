using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The memory of a method on the stack, by offset from the stack pointer on entry.
/// </summary>
/// <remarks>
/// The return address of x86-64 is at offset 0, arguments and the space for them are above it, and the method's own variables below. Nobody
/// else can see this memory as long as its address does not leave the method, which the lifter makes sure of. Each byte knows the
/// value it is a part of, so a value can be read back in any size and at any position.
/// <para>
/// The caller also gives a method memory of which only the address is passed: the copies of large structure arguments and the place
/// for a large return value. Nobody else uses that either while the method runs, so it is treated like a part of the frame, very far
/// from everything else.
/// </para>
/// <para>
/// The places of variables whose address was passed to a method are an exception. What they hold is only known from the effects of the
/// method, so <see cref="ManagedMemory"/> reads and writes them, and they are out of reach here.
/// </para>
/// </remarks>
internal sealed class StackFrame
{
	private const int LentMemoryStart = 0x10000000;
	private const int LentMemorySize = 0x100000;

	/// <summary>
	/// What is in the frame, from its lower end. No two pieces overlap, and neighbors that belong together are one piece.
	/// </summary>
	private List<Piece> pieces;
	private readonly Dictionary<int, int> lentSizes;
	private readonly int argumentEnd;
	private readonly int returnAddressSize;

	/// <summary>
	/// Whether another frame uses the same list of pieces, so that it needs a copy before something changes. Most copies of a frame never
	/// change.
	/// </summary>
	private bool isShared;

	/// <summary>
	/// The variables that have a place now, from the lower end of the frame.
	/// </summary>
	public ImmutableArray<StackVariable> Variables { get; private set; }

	/// <summary>
	/// Whether something that a method returned or stored may lead to a variable. Then no place of a variable can be used for anything
	/// else, because nobody would see a change of it.
	/// </summary>
	public bool AreVariablesExposed { get; private set; }

	/// <summary>
	/// Creates the frame of a method that has just been called.
	/// </summary>
	/// <param name="argumentEnd">The offset after the last byte that belongs to the arguments of the method.</param>
	/// <param name="returnAddressSize">The number of bytes of the return address at the stack pointer, which a method must not change.</param>
	public StackFrame(int argumentEnd, int returnAddressSize = 8)
		: this(argumentEnd, returnAddressSize, [], [], [], false)
	{
	}

	private StackFrame(int argumentEnd, int returnAddressSize, List<Piece> pieces, Dictionary<int, int> lentSizes, ImmutableArray<StackVariable> variables, bool areVariablesExposed)
	{
		this.argumentEnd = argumentEnd;
		this.returnAddressSize = returnAddressSize;
		this.pieces = pieces;
		this.lentSizes = lentSizes;
		Variables = variables;
		AreVariablesExposed = areVariablesExposed;
	}

	/// <summary>
	/// Adds memory that the caller made for this call and whose address it passes.
	/// </summary>
	/// <param name="index">A number that no other such memory of the method has.</param>
	/// <param name="size">The number of bytes.</param>
	/// <returns>The offset that stands for its address.</returns>
	/// <exception cref="StubException">It is too large.</exception>
	public int AddLentMemory(int index, int size)
	{
		if (size > LentMemorySize)
		{
			throw new StubException(StubReason.UnknownTypeLayout, "huge structure");
		}
		lentSizes.Add(index, size);
		return LentMemoryStart + index * LentMemorySize;
	}

	/// <summary>
	/// The first variable that shares a byte with a range, or null.
	/// </summary>
	/// <param name="offset">The offset of the range.</param>
	/// <param name="size">The number of bytes of the range.</param>
	public StackVariable? FindVariable(int offset, int size)
	{
		foreach (StackVariable variable in Variables)
		{
			if (variable.Offset < offset + size && offset < variable.Offset + variable.Size)
			{
				return variable;
			}
		}
		return null;
	}

	/// <summary>
	/// Notes that a place belongs to a variable from now on.
	/// </summary>
	/// <exception cref="StubException">The place belongs to the caller or to another variable.</exception>
	public void AddVariable(StackVariable variable)
	{
		CheckOwnMemory(variable.Offset, variable.Size);
		CheckNoVariable(variable.Offset, variable.Size);
		Forget(variable.Offset, variable.Size);
		int position = 0;
		while (position < Variables.Length && Variables[position].Offset < variable.Offset)
		{
			position++;
		}
		Variables = Variables.Insert(position, variable);
	}

	/// <summary>
	/// Notes that a place no longer belongs to a variable. Nothing is there until something is written.
	/// </summary>
	/// <exception cref="StubException">Something may still lead to the variable.</exception>
	public void RemoveVariable(StackVariable variable)
	{
		if (AreVariablesExposed)
		{
			throw new StubException(StubReason.StackAddressEscapes, "the address of a variable is still in use");
		}
		Variables = Variables.RemoveAll(v => v.Offset == variable.Offset);
	}

	/// <summary>
	/// Notes that something other than the method may lead to its variables from now on.
	/// </summary>
	public void ExposeVariables()
	{
		AreVariablesExposed = true;
	}

	/// <summary>
	/// Reads a value. Bytes that nothing has written are undefined.
	/// </summary>
	/// <exception cref="StubException">A part of it belongs to a variable.</exception>
	public Term Load(TermFactory terms, int offset, int size)
	{
		CheckNoVariable(offset, size);
		List<Term>? parts = null;
		int end = offset + size;
		while (end > offset)
		{
			// Neighboring bytes of the same value are read at once.
			int next = Find(end - 1);
			int start;
			Term part;
			if (next < pieces.Count && pieces[next].Start < end)
			{
				Piece piece = pieces[next];
				start = int.Max(piece.Start, offset);
				part = terms.Extract(piece.Value, (piece.Index + start - piece.Start) * 8, (end - start) * 8);
			}
			else
			{
				start = next == 0 ? offset : int.Max(pieces[next - 1].End, offset);
				part = terms.Undefined((end - start) * 8);
			}
			if (parts is null && start == offset)
			{
				return part;
			}
			parts ??= [];
			parts.Add(part);
			end = start;
		}
		return terms.Concat([.. parts!]);
	}

	/// <summary>
	/// Writes a value.
	/// </summary>
	/// <exception cref="StubException">The place belongs to the caller or to a variable.</exception>
	public void Store(int offset, Term value)
	{
		CheckOwnMemory(offset, value.Width / 8);
		CheckNoVariable(offset, value.Width / 8);
		Initialize(offset, value);
	}

	/// <summary>
	/// Sets a value that is there when the method starts.
	/// </summary>
	public void Initialize(int offset, Term value)
	{
		Replace(offset, offset + value.Width / 8, value);
	}

	/// <summary>
	/// Forgets the bytes in a range, which are undefined from now on.
	/// </summary>
	public void Forget(int offset, int size)
	{
		Replace(offset, offset + size, null);
	}

	/// <summary>
	/// Replaces values that are certainly the same as simpler ones with the same width.
	/// </summary>
	public void Simplify(Func<Term, Term> simplify)
	{
		for (int i = pieces.Count - 1; i >= 0; i--)
		{
			Piece piece = pieces[i];
			if (piece.Value.Kind is TermKind.IfThenElse && simplify(piece.Value) is { } simple && simple != piece.Value)
			{
				Own();
				pieces[i] = piece with { Value = simple };
				if (i + 1 < pieces.Count && pieces[i].IsContinuedBy(pieces[i + 1]))
				{
					pieces[i] = pieces[i] with { End = pieces[i + 1].End };
					pieces.RemoveAt(i + 1);
				}
			}
		}
	}

	/// <summary>
	/// Forgets what a callee may have overwritten: everything below the stack pointer, and its arguments and the space for them
	/// above it.
	/// </summary>
	/// <param name="stackPointer">The offset of the stack pointer before the call.</param>
	/// <param name="argumentSize">The number of bytes above it that belong to the callee.</param>
	public void Clobber(int stackPointer, int argumentSize)
	{
		int end = stackPointer + argumentSize;
		if (pieces.Count > 0 && pieces[0].Start < end)
		{
			Replace(pieces[0].Start, end, null);
		}
		if (!Variables.IsEmpty)
		{
			// Nothing leads to a place that does not exist any more.
			Variables = Variables.RemoveAll(v => v.Offset < end);
		}
	}

	/// <summary>
	/// Forgets every byte that is not the same in another frame of the method. The variables stay as they are.
	/// </summary>
	public void KeepCommon(StackFrame other)
	{
		pieces = FindCommon(null, this, other);
		isShared = false;
	}

	/// <summary>
	/// All values of which a part is in the frame.
	/// </summary>
	public IEnumerable<Term> GetValues()
	{
		return pieces.Select(p => p.Value).Distinct();
	}

	/// <summary>
	/// The offsets of neighboring bytes that belong to the same value, from the lower end of the frame. A value that is put together from
	/// others counts as those, because a compiler copies several fields of a structure at once.
	/// </summary>
	/// <param name="dividesVectors">Whether a vector counts as its numbers, too.</param>
	public List<(int Start, int End)> GetRuns(bool dividesVectors = true)
	{
		List<(int Start, int End)> runs = new(pieces.Count);
		foreach (Piece piece in pieces)
		{
			int start = piece.Start;
			if (piece.Value.Kind is TermKind.Concat && (dividesVectors || !IsVector(piece.Value)))
			{
				// The most significant part comes first.
				int bit = 0;
				for (int i = piece.Value.Arguments.Length - 1; i > 0; i--)
				{
					bit += piece.Value.Arguments[i].Width;
					int next = piece.Start + (bit / 8) - piece.Index;
					if (bit % 8 == 0 && next > start && next < piece.End)
					{
						runs.Add((start, next));
						start = next;
					}
				}
			}
			runs.Add((start, piece.End));
		}
		return runs;
	}

	/// <summary>
	/// Whether a value that is put together from others can be one value behind a branch. A structure cannot if it has a reference or bytes
	/// between its fields that nobody defines, and its integers are read one by one.
	/// </summary>
	private static bool IsVector(Term value)
	{
		return !value.Contains(TermContents.Inexpressible) && value.Arguments.All(a => a.Type is null or { Kind: ManagedTypeKind.Float });
	}

	/// <summary>
	/// A frame of the same method in which nothing is defined.
	/// </summary>
	public StackFrame CreateEmpty()
	{
		return new StackFrame(argumentEnd, returnAddressSize, [], lentSizes, [], false);
	}

	public StackFrame Clone()
	{
		isShared = true;
		StackFrame clone = new(argumentEnd, returnAddressSize, pieces, lentSizes, Variables, AreVariablesExposed);
		clone.isShared = true;
		return clone;
	}

	/// <summary>
	/// The frame where two ways through the method meet. A byte that differs is undefined, and so is a variable that only one of them has.
	/// </summary>
	/// <exception cref="StubException">Something may still lead to such a variable.</exception>
	public static StackFrame Merge(TermFactory terms, StackFrame a, StackFrame b)
	{
		bool areExposed = a.AreVariablesExposed || b.AreVariablesExposed;
		ImmutableArray<StackVariable> variables = a.Variables.IsEmpty ? [] : a.Variables.RemoveAll(v => !b.Variables.Contains(v));
		if (areExposed && (variables.Length < a.Variables.Length || variables.Length < b.Variables.Length))
		{
			throw new StubException(StubReason.StackAddressEscapes, "the address of a variable is still in use");
		}
		return new StackFrame(a.argumentEnd, a.returnAddressSize, FindCommon(terms, a, b), a.lentSizes, variables, areExposed);
	}

	/// <summary>
	/// The bytes that are the same in two frames.
	/// </summary>
	/// <param name="terms">The factory to compare bytes of different values, or null if those never count as the same.</param>
	/// <param name="a">The frame whose values are used.</param>
	/// <param name="b">The other one.</param>
	private static List<Piece> FindCommon(TermFactory? terms, StackFrame a, StackFrame b)
	{
		List<Piece> result = [];
		int next = 0;
		foreach (Piece piece in a.pieces)
		{
			while (next < b.pieces.Count && b.pieces[next].End <= piece.Start)
			{
				next++;
			}
			for (int i = next; i < b.pieces.Count && b.pieces[i].Start < piece.End; i++)
			{
				AddCommon(terms, result, piece, b.pieces[i]);
			}
		}
		return result;
	}

	/// <summary>
	/// Adds the bytes of a piece that are the same in another one.
	/// </summary>
	private static void AddCommon(TermFactory? terms, List<Piece> result, Piece piece, Piece other)
	{
		Piece common = piece.Cut(int.Max(piece.Start, other.Start), int.Min(piece.End, other.End));
		int index = other.Index + common.Start - other.Start;
		if (common.Value == other.Value && common.Index == index)
		{
			Add(result, common);
			return;
		}
		if (terms is null)
		{
			return;
		}
		bool canBeSame = !(common.Value.Kind is TermKind.Undefined && !other.Value.Contains(TermContents.Undefined))
			&& !(other.Value.Kind is TermKind.Undefined && !common.Value.Contains(TermContents.Undefined));
		for (int i = 0; canBeSame && i < common.End - common.Start; i++)
		{
			if (terms.Extract(common.Value, (common.Index + i) * 8, 8) == terms.Extract(other.Value, (index + i) * 8, 8))
			{
				Add(result, common.Cut(common.Start + i, common.Start + i + 1));
			}
		}
	}

	private static void Add(List<Piece> result, Piece piece)
	{
		if (result.Count > 0 && result[^1].IsContinuedBy(piece))
		{
			result[^1] = result[^1] with { End = piece.End };
		}
		else
		{
			result.Add(piece);
		}
	}

	/// <summary>
	/// The position of the first piece that ends behind an offset.
	/// </summary>
	private int Find(int offset)
	{
		int low = 0;
		int high = pieces.Count;
		while (low < high)
		{
			int middle = (low + high) / 2;
			if (pieces[middle].End > offset)
			{
				high = middle;
			}
			else
			{
				low = middle + 1;
			}
		}
		return low;
	}

	/// <summary>
	/// Puts a value in the place of whatever is in a range, or nothing.
	/// </summary>
	private void Replace(int start, int end, Term? value)
	{
		if (start >= end)
		{
			return;
		}
		int first = Find(start);
		int last = first;
		Piece? before = null;
		Piece? after = null;
		while (last < pieces.Count && pieces[last].Start < end)
		{
			Piece piece = pieces[last++];
			before = piece.Start < start ? piece.Cut(piece.Start, start) : before;
			after = piece.End > end ? piece.Cut(end, piece.End) : after;
		}
		if (first == last && value is null)
		{
			return;
		}
		Own();
		if (before is null && after is null && value is not null && last == first + 1)
		{
			pieces[first] = new Piece(start, end, value, 0);
			return;
		}
		pieces.RemoveRange(first, last - first);
		if (after is { } rest)
		{
			pieces.Insert(first, rest);
		}
		if (value is not null)
		{
			pieces.Insert(first, new Piece(start, end, value, 0));
		}
		if (before is { } beginning)
		{
			pieces.Insert(first, beginning);
		}
	}

	/// <summary>
	/// Makes sure that no other frame uses the pieces of this one.
	/// </summary>
	private void Own()
	{
		if (isShared)
		{
			pieces = [.. pieces];
			isShared = false;
		}
	}

	private void CheckOwnMemory(int offset, int size)
	{
		bool isOwn = offset + size <= 0 || (offset >= returnAddressSize && offset + size <= argumentEnd);
		if (!isOwn && !IsLent(offset, size))
		{
			throw new StubException(StubReason.StackAddressEscapes, "write to the frame of the caller");
		}
	}

	private void CheckNoVariable(int offset, int size)
	{
		if (FindVariable(offset, size) is not null)
		{
			throw new StubException(StubReason.StackAddressEscapes, "variable in use");
		}
	}

	private bool IsLent(int offset, int size)
	{
		int position = offset - LentMemoryStart;
		return position >= 0 && lentSizes.TryGetValue(position / LentMemorySize, out int available) && position % LentMemorySize + size <= available;
	}

	/// <summary>
	/// Neighboring bytes that belong to the same value.
	/// </summary>
	/// <param name="Start">The offset of the first byte.</param>
	/// <param name="End">The offset behind the last byte.</param>
	/// <param name="Value">The value.</param>
	/// <param name="Index">Which byte of the value the first one is.</param>
	private readonly record struct Piece(int Start, int End, Term Value, int Index)
	{
		public Piece Cut(int start, int end)
		{
			return new Piece(start, end, Value, Index + start - Start);
		}

		public bool IsContinuedBy(Piece next)
		{
			return next.Start == End && next.Value == Value && next.Index == Index + End - Start;
		}
	}
}
