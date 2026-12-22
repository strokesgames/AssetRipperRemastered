using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Where a value is passed: in a register or on the stack.
/// </summary>
/// <param name="Register">
/// The 64-bit general register or the <c>xmm</c> register, or <see cref="Register.None"/> for the stack.
/// </param>
/// <param name="StackOffset">
/// For the stack, the offset from the stack pointer on entry to the callee, where the return address is at 0. Otherwise 0.
/// </param>
internal readonly record struct NativeLocation(Register Register, int StackOffset)
{
	/// <summary>
	/// Whether the value is on the stack.
	/// </summary>
	public bool IsOnStack => Register is Register.None;

	/// <summary>
	/// A register.
	/// </summary>
	public static NativeLocation InRegister(Register register)
	{
		return new NativeLocation(register, 0);
	}

	/// <summary>
	/// A place on the stack.
	/// </summary>
	public static NativeLocation OnStack(int offset)
	{
		return new NativeLocation(Register.None, offset);
	}
}
