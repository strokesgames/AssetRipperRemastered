using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The registers, flags and memory that ARM64 instructions work on.
/// </summary>
/// <remarks>
/// The meaning of the instructions is the same for whoever follows a method and for whoever looks at a function of the runtime, but the
/// two keep different things about memory.
/// </remarks>
internal abstract class Arm64Machine
{
	private const int GeneralWidth = 64;
	private const int VectorWidth = 128;

	/// <summary>
	/// The factory of the function.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The status flags. The carry flag in them is that of a subtraction on x86-64, which says that something was borrowed. ARM64 sets its
	/// carry flag if nothing was, so it is always the opposite of the one here.
	/// </summary>
	public abstract NativeFlags Flags { get; set; }

	protected Arm64Machine(TermFactory terms)
	{
		Terms = terms;
	}

	/// <summary>
	/// The value of a whole register.
	/// </summary>
	protected abstract Term Read(NativeRegister register);

	/// <summary>
	/// Sets a whole register.
	/// </summary>
	protected abstract void Write(NativeRegister register, Term value);

	/// <summary>
	/// Reads memory.
	/// </summary>
	public abstract Term Load(Term address, int width);

	/// <summary>
	/// Writes memory.
	/// </summary>
	public abstract void Store(Term address, Term value);

	/// <summary>
	/// The address of something in the binary.
	/// </summary>
	public abstract Term CreateImageAddress(ulong address);

	/// <summary>
	/// The lowest bits of a general register, or zero for number 31.
	/// </summary>
	public Term ReadGeneral(int number, int width)
	{
		return number == Arm64Code.StackPointerOrZero ? Terms.Constant(UInt128.Zero, width) : Terms.Truncate(Read(NativeRegister.General(number)), width);
	}

	/// <summary>
	/// The lowest bits of a general register, or of the stack pointer for number 31.
	/// </summary>
	public Term ReadGeneralOrStack(int number, int width)
	{
		return Terms.Truncate(Read(NativeRegister.General(number)), width);
	}

	/// <summary>
	/// Sets the lowest bits of a general register and clears the others. Nothing happens for number 31.
	/// </summary>
	public void WriteGeneral(int number, Term value)
	{
		if (number != Arm64Code.StackPointerOrZero)
		{
			WriteGeneralOrStack(number, value);
		}
	}

	/// <summary>
	/// Sets the lowest bits of a general register, or of the stack pointer for number 31, and clears the others.
	/// </summary>
	public void WriteGeneralOrStack(int number, Term value)
	{
		Write(NativeRegister.General(number), Terms.ZeroExtend(value, GeneralWidth));
	}

	/// <summary>
	/// The lowest bits of a vector register.
	/// </summary>
	public Term ReadVector(int number, int width)
	{
		return Terms.Truncate(Read(NativeRegister.Vector(number)), width);
	}

	/// <summary>
	/// Sets the lowest bits of a vector register and clears the others.
	/// </summary>
	public void WriteVector(int number, Term value)
	{
		Write(NativeRegister.Vector(number), Terms.ZeroExtend(value, VectorWidth));
	}
}
