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
	private readonly Dictionary<int, (Term Value, int Index)> bytes;
	private readonly Dictionary<int, int> lentSizes;
	private readonly SortedDictionary<int, StackVariable> variables;
	private readonly int argumentEnd;
	private readonly int returnAddressSize;

	/// <summary>
	/// The variables that have a place now, from the lower end of the frame.
	/// </summary>
	public ImmutableArray<StackVariable> Variables => [.. variables.Values];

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

	private StackFrame(int argumentEnd, int returnAddressSize, Dictionary<int, (Term, int)> bytes, Dictionary<int, int> lentSizes, SortedDictionary<int, StackVariable> variables, bool areVariablesExposed)
	{
		this.argumentEnd = argumentEnd;
		this.returnAddressSize = returnAddressSize;
		this.bytes = bytes;
		this.lentSizes = lentSizes;
		this.variables = variables;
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
		foreach (StackVariable variable in variables.Values)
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
		variables.Add(variable.Offset, variable);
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
		variables.Remove(variable.Offset);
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
		List<Term> parts = [];
		int end = size;
		while (end > 0)
		{
			// Neighboring bytes of the same value are read at once.
			bool isDefined = bytes.TryGetValue(offset + end - 1, out (Term Value, int Index) last);
			int start = end - 1;
			while (start > 0 && IsContinued(offset + start - 1, isDefined, last.Value, last.Index - (end - start)))
			{
				start--;
			}
			int width = (end - start) * 8;
			Term part = isDefined ? terms.Extract(last.Value, (last.Index - (end - start) + 1) * 8, width) : terms.Undefined(width);
			if (end == size && start == 0)
			{
				return part;
			}
			parts.Add(part);
			end = start;
		}
		return terms.Concat([.. parts]);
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
		for (int i = 0; i < value.Width / 8; i++)
		{
			bytes[offset + i] = (value, i);
		}
	}

	/// <summary>
	/// Forgets the bytes in a range, which are undefined from now on.
	/// </summary>
	public void Forget(int offset, int size)
	{
		for (int i = 0; i < size; i++)
		{
			bytes.Remove(offset + i);
		}
	}

	/// <summary>
	/// Replaces values that are certainly the same as simpler ones with the same width.
	/// </summary>
	public void Simplify(Func<Term, Term> simplify)
	{
		foreach ((int offset, (Term Value, int Index) entry) in bytes.Where(p => p.Value.Value.Kind is TermKind.IfThenElse).ToArray())
		{
			bytes[offset] = (simplify(entry.Value), entry.Index);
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
		foreach (int offset in bytes.Keys)
		{
			if (offset < stackPointer + argumentSize)
			{
				// Removing entries does not disturb the enumeration.
				bytes.Remove(offset);
			}
		}
		foreach (StackVariable variable in variables.Values.Where(v => v.Offset < stackPointer + argumentSize).ToArray())
		{
			// Nothing leads to a place that does not exist any more.
			variables.Remove(variable.Offset);
		}
	}

	/// <summary>
	/// Forgets every byte that is not the same in another frame of the method. The variables stay as they are.
	/// </summary>
	public void KeepCommon(StackFrame other)
	{
		foreach ((int offset, (Term Value, int Index) entry) in bytes)
		{
			if (!other.bytes.TryGetValue(offset, out (Term Value, int Index) known) || known != entry)
			{
				// Removing entries does not disturb the enumeration.
				bytes.Remove(offset);
			}
		}
	}

	/// <summary>
	/// All values of which a part is in the frame.
	/// </summary>
	public IEnumerable<Term> GetValues()
	{
		return bytes.OrderBy(b => b.Key).Select(b => b.Value.Value).Distinct();
	}

	/// <summary>
	/// The offsets of neighboring bytes that belong to the same value, from the lower end of the frame. A value that is put together from
	/// others counts as those, because a compiler copies several fields of a structure at once.
	/// </summary>
	public List<(int Start, int End)> GetRuns()
	{
		List<(int Start, int End)> runs = [];
		(Term? Value, int Index) last = (null, 0);
		foreach ((int offset, (Term Value, int Index) entry) in bytes.OrderBy(b => b.Key))
		{
			if (runs.Count > 0 && runs[^1].End == offset && entry.Value == last.Value && entry.Index == last.Index + 1 && !IsPartStart(entry.Value, entry.Index))
			{
				runs[^1] = (runs[^1].Start, offset + 1);
			}
			else
			{
				runs.Add((offset, offset + 1));
			}
			last = entry;
		}
		return runs;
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
		return new StackFrame(argumentEnd, returnAddressSize, new Dictionary<int, (Term, int)>(bytes), lentSizes, new SortedDictionary<int, StackVariable>(variables), AreVariablesExposed);
	}

	/// <summary>
	/// The frame where two ways through the method meet. A byte that differs is undefined, and so is a variable that only one of them has.
	/// </summary>
	/// <exception cref="StubException">Something may still lead to such a variable.</exception>
	public static StackFrame Merge(TermFactory terms, StackFrame a, StackFrame b)
	{
		bool areExposed = a.AreVariablesExposed || b.AreVariablesExposed;
		SortedDictionary<int, StackVariable> variables = [];
		foreach (StackVariable variable in a.variables.Values.Concat(b.variables.Values))
		{
			if (a.variables.GetValueOrDefault(variable.Offset) == b.variables.GetValueOrDefault(variable.Offset))
			{
				variables.TryAdd(variable.Offset, variable);
			}
			else if (areExposed)
			{
				throw new StubException(StubReason.StackAddressEscapes, "the address of a variable is still in use");
			}
		}
		Dictionary<int, (Term, int)> result = [];
		foreach ((int offset, (Term Value, int Index) entry) in a.bytes.OrderBy(p => p.Key))
		{
			if (b.bytes.TryGetValue(offset, out (Term Value, int Index) other)
				&& (entry == other || GetByte(terms, entry) == GetByte(terms, other)))
			{
				result.Add(offset, entry);
			}
		}
		return new StackFrame(a.argumentEnd, a.returnAddressSize, result, a.lentSizes, variables, areExposed);
	}

	/// <summary>
	/// Whether another part of a value that is put together starts with a byte.
	/// </summary>
	private static bool IsPartStart(Term value, int index)
	{
		if (value.Kind is not TermKind.Concat)
		{
			return false;
		}
		// The most significant part comes first.
		int bit = 0;
		for (int i = value.Arguments.Length - 1; i >= 0 && bit < index * 8; i--)
		{
			bit += value.Arguments[i].Width;
		}
		return bit == index * 8;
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
		if (variables.Count > 0 && FindVariable(offset, size) is not null)
		{
			throw new StubException(StubReason.StackAddressEscapes, "variable in use");
		}
	}

	private bool IsLent(int offset, int size)
	{
		int position = offset - LentMemoryStart;
		return position >= 0 && lentSizes.TryGetValue(position / LentMemorySize, out int available) && position % LentMemorySize + size <= available;
	}

	private bool IsContinued(int offset, bool isDefined, Term? value, int index)
	{
		return bytes.TryGetValue(offset, out (Term Value, int Index) entry)
			? isDefined && entry.Value == value && entry.Index == index
			: !isDefined;
	}

	private static Term GetByte(TermFactory terms, (Term Value, int Index) entry)
	{
		return terms.Extract(entry.Value, entry.Index * 8, 8);
	}
}
