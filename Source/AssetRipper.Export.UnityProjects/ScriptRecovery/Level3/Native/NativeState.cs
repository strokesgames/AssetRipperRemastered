using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The registers, flags and stack at one point of a method.
/// </summary>
/// <remarks>
/// General registers are terms of width 64 and vector registers terms of width 128. The upper halves of the vector registers of x86-64 do
/// not exist, because an instruction that uses them has no semantics here.
/// </remarks>
internal sealed class NativeState
{
	private const int GeneralWidth = 64;
	private const int VectorWidth = 128;
	private readonly TermFactory terms;
	private RegisterValue[] generalRegisters;
	private RegisterValue[] vectorRegisters;

	/// <summary>
	/// Whether other states use the same tables, so that they need a copy before something is written. Most copies of a state never change,
	/// or only a few of their registers do.
	/// </summary>
	private bool areGeneralShared;
	private bool areVectorsShared;

	/// <summary>
	/// The registers that the processor has.
	/// </summary>
	public RegisterFile Registers { get; }

	/// <summary>
	/// The status flags.
	/// </summary>
	public NativeFlags Flags { get; set; }

	/// <summary>
	/// The memory of the method on the stack.
	/// </summary>
	public StackFrame Frame { get; }

	/// <summary>
	/// Creates a state in which only the stack pointer is known.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="frame">The stack.</param>
	/// <param name="registers">The registers of the processor, or null for those of x86-64.</param>
	public NativeState(TermFactory terms, StackFrame frame, RegisterFile? registers = null)
		: this(terms, registers ?? RegisterFile.X64, frame, new RegisterValue[(registers ?? RegisterFile.X64).GeneralCount], new RegisterValue[(registers ?? RegisterFile.X64).VectorCount], NativeFlags.CreateUndefined(terms))
	{
		foreach (NativeRegister register in Registers.All)
		{
			Forget(register);
		}
		Write(Registers.StackPointer, terms.StackPointer());
	}

	private NativeState(TermFactory terms, RegisterFile registers, StackFrame frame, RegisterValue[] generalRegisters, RegisterValue[] vectorRegisters, NativeFlags flags)
	{
		this.terms = terms;
		Registers = registers;
		this.generalRegisters = generalRegisters;
		this.vectorRegisters = vectorRegisters;
		Frame = frame;
		Flags = flags;
	}

	/// <summary>
	/// Whether a register has the same value in another state of the method. An undefined one that nobody has read does not get a term for
	/// that.
	/// </summary>
	public bool HasSameValue(NativeState other, NativeRegister register)
	{
		RegisterValue own = (register.IsVector ? vectorRegisters : generalRegisters)[register.Index];
		return own.IsSameAs((register.IsVector ? other.vectorRegisters : other.generalRegisters)[register.Index]);
	}

	/// <summary>
	/// Whether nothing is known about a register, not even that another one has the same value.
	/// </summary>
	public bool IsUnread(NativeRegister register)
	{
		return (register.IsVector ? vectorRegisters : generalRegisters)[register.Index].IsUnread;
	}

	/// <summary>
	/// The value of a whole register.
	/// </summary>
	public Term Read(NativeRegister register)
	{
		return register.IsVector ? vectorRegisters[register.Index].Get(terms, VectorWidth) : generalRegisters[register.Index].Get(terms, GeneralWidth);
	}

	/// <summary>
	/// Sets a whole register.
	/// </summary>
	public void Write(NativeRegister register, Term value)
	{
		CheckWidth(value, register.IsVector ? VectorWidth : GeneralWidth);
		GetOwnRegisters(register.IsVector)[register.Index] = new RegisterValue(value);
	}

	/// <summary>
	/// The value of a general register of x86-64 or a part of one, or of an <c>xmm</c> register.
	/// </summary>
	public Term Read(Register register)
	{
		if (IsVector(register))
		{
			return vectorRegisters[register - Register.XMM0].Get(terms, VectorWidth);
		}
		Term whole = generalRegisters[GetIndex(register)].Get(terms, GeneralWidth);
		return IsHighByte(register) ? terms.Extract(whole, 8, 8) : terms.Truncate(whole, register.GetSize() * 8);
	}

	/// <summary>
	/// Sets a register of x86-64. Writing 32 bits clears the upper half of a general register, and writing less keeps the other bits.
	/// </summary>
	public void Write(Register register, Term value)
	{
		if (IsVector(register))
		{
			CheckWidth(value, VectorWidth);
			GetOwnRegisters(true)[register - Register.XMM0] = new RegisterValue(value);
			return;
		}
		int index = GetIndex(register);
		int width = register.GetSize() * 8;
		CheckWidth(value, width);
		if (width < 32)
		{
			Term old = generalRegisters[index].Get(terms, GeneralWidth);
			value = IsHighByte(register)
				? terms.Concat(terms.Extract(old, 16, 48), value, terms.Truncate(old, 8))
				: terms.Concat(terms.Extract(old, width, GeneralWidth - width), value);
		}
		GetOwnRegisters(false)[index] = new RegisterValue(terms.ZeroExtend(value, GeneralWidth));
	}

	/// <summary>
	/// Makes a register undefined.
	/// </summary>
	public void Forget(NativeRegister register)
	{
		GetOwnRegisters(register.IsVector)[register.Index] = new RegisterValue(terms);
	}

	/// <summary>
	/// Makes the upper half of a vector register undefined.
	/// </summary>
	public void ForgetUpperHalf(NativeRegister register)
	{
		// Nobody can tell the difference if the whole register is undefined.
		if (!vectorRegisters[register.Index].IsUnread)
		{
			WriteLow(register, terms.Truncate(Read(register), VectorWidth / 2));
		}
	}

	/// <summary>
	/// Sets the lowest bits of a register. The others have no meaning afterwards.
	/// </summary>
	public void WriteLow(NativeRegister register, Term value)
	{
		int width = register.IsVector ? VectorWidth : GeneralWidth;
		Write(register, value.Width == width ? value : terms.Concat(terms.Undefined(width - value.Width), value));
	}

	/// <summary>
	/// The offset of an address on the stack from the stack pointer on entry, or null if it is none.
	/// </summary>
	public static int? GetStackOffset(Term address)
	{
		if (address.Kind is TermKind.StackPointer)
		{
			return 0;
		}
		if (address.Kind is not TermKind.Linear || address.Arguments.Length != 1 || address.Arguments[0].Kind is not TermKind.StackPointer || address.Factors[0] != UInt128.One)
		{
			return null;
		}
		Int128 offset = TermFactory.ToSigned(address.Value, GeneralWidth);
		return offset >= int.MinValue / 2 && offset <= int.MaxValue / 2 ? (int)offset : null;
	}

	/// <summary>
	/// The offset of the stack pointer from its value on entry.
	/// </summary>
	/// <exception cref="StubException">The method changes the stack pointer by a value that is not constant.</exception>
	public int GetStackPointer()
	{
		return GetStackOffset(Read(Registers.StackPointer)) ?? throw new StubException(StubReason.StackAddressEscapes, "variable stack pointer");
	}

	/// <summary>
	/// All values in registers and on the stack.
	/// </summary>
	public IEnumerable<Term> GetValues()
	{
		return [.. Registers.All.Select(Read), .. Frame.GetValues()];
	}

	/// <summary>
	/// A state of the same method of which nothing is known.
	/// </summary>
	/// <param name="getUndefined">The value for each register.</param>
	public NativeState CreateEmpty(Func<StateLocation, Term> getUndefined)
	{
		RegisterValue[] general = new RegisterValue[generalRegisters.Length];
		RegisterValue[] vector = new RegisterValue[vectorRegisters.Length];
		foreach (NativeRegister register in Registers.All)
		{
			(register.IsVector ? vector : general)[register.Index] = new RegisterValue(getUndefined(StateLocation.ForRegister(register)));
		}
		return new NativeState(terms, Registers, Frame.CreateEmpty(), general, vector, NativeFlags.CreateUndefined(terms));
	}

	public NativeState Clone()
	{
		areGeneralShared = true;
		areVectorsShared = true;
		NativeState clone = new(terms, Registers, Frame.Clone(), generalRegisters, vectorRegisters, Flags);
		clone.areGeneralShared = true;
		clone.areVectorsShared = true;
		return clone;
	}

	/// <summary>
	/// The registers of one kind in a table that no other state uses.
	/// </summary>
	private RegisterValue[] GetOwnRegisters(bool areVectors)
	{
		if (areVectors)
		{
			if (areVectorsShared)
			{
				vectorRegisters = [.. vectorRegisters];
				areVectorsShared = false;
			}
			return vectorRegisters;
		}
		if (areGeneralShared)
		{
			generalRegisters = [.. generalRegisters];
			areGeneralShared = false;
		}
		return generalRegisters;
	}

	/// <summary>
	/// The state where two ways through the method meet. Whatever differs is undefined, and so are the flags.
	/// </summary>
	public static NativeState Merge(NativeState a, NativeState b)
	{
		TermFactory terms = a.terms;
		return new NativeState(terms, a.Registers, StackFrame.Merge(terms, a.Frame, b.Frame),
			Merge(terms, a.generalRegisters, b.generalRegisters, GeneralWidth),
			Merge(terms, a.vectorRegisters, b.vectorRegisters, VectorWidth),
			NativeFlags.CreateUndefined(terms));
	}

	/// <summary>
	/// Replaces values that are certainly the same as simpler ones.
	/// </summary>
	/// <param name="simplify">Gives the simpler value, or the same one.</param>
	public void Simplify(Func<Term, Term> simplify)
	{
		RegisterValue[] registers = GetOwnRegisters(false);
		for (int i = 0; i < registers.Length; i++)
		{
			registers[i] = registers[i].Simplify(simplify);
		}
		Frame.Simplify(simplify);
	}

	/// <summary>
	/// The state where two ways through the method meet, if every register that differs has a value there.
	/// </summary>
	/// <param name="a">The state on one way.</param>
	/// <param name="b">The state on the other way.</param>
	/// <param name="choose">Finds the value for two different ones, or null if there is none.</param>
	/// <returns>The state, or null if there is a register without a value.</returns>
	public static NativeState? TryJoin(NativeState a, NativeState b, Func<Term, Term, Term?> choose)
	{
		TermFactory terms = a.terms;
		return Join(a.generalRegisters, b.generalRegisters, GeneralWidth) is { } general && Join(a.vectorRegisters, b.vectorRegisters, VectorWidth) is { } vectors
			? new NativeState(terms, a.Registers, StackFrame.Merge(terms, a.Frame, b.Frame), general, vectors, NativeFlags.Join(terms, a.Flags, b.Flags))
			: null;

		RegisterValue[]? Join(RegisterValue[] first, RegisterValue[] second, int width)
		{
			RegisterValue[] result = new RegisterValue[first.Length];
			for (int i = 0; i < result.Length; i++)
			{
				if (first[i].IsSameUnread(second[i]))
				{
					result[i] = first[i];
				}
				else if (width == VectorWidth && first[i].Get(terms, width) != second[i].Get(terms, width) && terms.Truncate(first[i].Get(terms, width), VectorWidth / 2) is { } low && low == terms.Truncate(second[i].Get(terms, width), VectorWidth / 2))
				{
					// A call on one of the ways can leave only the lower half.
					result[i] = new RegisterValue(terms.Concat(terms.Undefined(VectorWidth / 2), low));
				}
				else if (choose(first[i].Get(terms, width), second[i].Get(terms, width)) is { } value)
				{
					result[i] = new RegisterValue(value);
				}
				else
				{
					return null;
				}
			}
			return result;
		}
	}

	private static RegisterValue[] Merge(TermFactory terms, RegisterValue[] a, RegisterValue[] b, int width)
	{
		RegisterValue[] result = new RegisterValue[a.Length];
		for (int i = 0; i < result.Length; i++)
		{
			// Something undefined has nothing in common with a value that is known, and what nobody has read is a part of no other value.
			result[i] = a[i].IsSameUndefined(b[i]) ? a[i]
				: a[i].IsUnread || b[i].IsUnread || (a[i].IsUndefined && b[i].IsDefined) || (b[i].IsUndefined && a[i].IsDefined) ? new RegisterValue(terms)
				: Merge(terms, a[i].Get(terms, width), b[i].Get(terms, width));
		}
		return result;
	}

	/// <summary>
	/// Keeps the lower part of a register if only the upper one differs, because a narrow value has nothing defined above it on one
	/// way and zeros on the other.
	/// </summary>
	private static RegisterValue Merge(TermFactory terms, Term a, Term b)
	{
		if (a == b)
		{
			return new RegisterValue(a);
		}
		for (int width = a.Width / 2; width >= 8; width /= 2)
		{
			Term low = terms.Truncate(a, width);
			if (low == terms.Truncate(b, width))
			{
				return new RegisterValue(terms.Concat(terms.Undefined(a.Width - width), low));
			}
		}
		return new RegisterValue(terms);
	}

	private static int GetIndex(Register register)
	{
		return register.IsGPR()
			? register.GetFullRegister() - Register.RAX
			: throw new StubException(StubReason.UnsupportedInstruction, $"register {register}");
	}

	private static bool IsVector(Register register)
	{
		return register is >= Register.XMM0 and <= Register.XMM15;
	}

	private static bool IsHighByte(Register register)
	{
		return register is Register.AH or Register.BH or Register.CH or Register.DH;
	}

	private static void CheckWidth(Term value, int width)
	{
		if (value.Width != width)
		{
			throw new ArgumentException($"{value} has {value.Width} bits instead of {width}.", nameof(value));
		}
	}
}
