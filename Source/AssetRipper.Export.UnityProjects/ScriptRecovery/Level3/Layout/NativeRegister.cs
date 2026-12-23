using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// A whole register of any processor: a general register of 64 bits or a vector register of 128 bits.
/// </summary>
/// <param name="Kind">What kind of register it is.</param>
/// <param name="Index">The number that the processor gives it among the registers of its kind.</param>
internal readonly record struct NativeRegister(NativeRegisterKind Kind, int Index)
{
	/// <summary>
	/// Whether it is a vector register.
	/// </summary>
	public bool IsVector => Kind is NativeRegisterKind.Vector;

	/// <summary>
	/// The general register with a number.
	/// </summary>
	public static NativeRegister General(int index)
	{
		return new NativeRegister(NativeRegisterKind.General, index);
	}

	/// <summary>
	/// The vector register with a number.
	/// </summary>
	public static NativeRegister Vector(int index)
	{
		return new NativeRegister(NativeRegisterKind.Vector, index);
	}

	/// <summary>
	/// A whole register of an x86-64 processor.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">It is only a part of a register, or it is neither general nor <c>xmm</c>.</exception>
	public static implicit operator NativeRegister(Register register)
	{
		return register switch
		{
			Register.None => default,
			>= Register.RAX and <= Register.R15 => General(register - Register.RAX),
			>= Register.XMM0 and <= Register.XMM15 => Vector(register - Register.XMM0),
			_ => throw new ArgumentOutOfRangeException(nameof(register), register, null),
		};
	}
}
