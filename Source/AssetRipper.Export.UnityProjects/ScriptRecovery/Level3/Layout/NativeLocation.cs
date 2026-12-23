namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Where a value is passed: in a register or on the stack.
/// </summary>
/// <param name="Register">
/// The whole register, or <see cref="NativeRegisterKind.None"/> for the stack.
/// </param>
/// <param name="StackOffset">
/// For the stack, the offset from the stack pointer on entry to the callee, where x86-64 has the return address. Otherwise 0.
/// </param>
internal readonly record struct NativeLocation(NativeRegister Register, int StackOffset)
{
	/// <summary>
	/// Whether the value is on the stack.
	/// </summary>
	public bool IsOnStack => Register.Kind is NativeRegisterKind.None;

	/// <summary>
	/// A register.
	/// </summary>
	public static NativeLocation InRegister(NativeRegister register)
	{
		return new NativeLocation(register, 0);
	}

	/// <summary>
	/// A place on the stack.
	/// </summary>
	public static NativeLocation OnStack(int offset)
	{
		return new NativeLocation(default, offset);
	}
}
