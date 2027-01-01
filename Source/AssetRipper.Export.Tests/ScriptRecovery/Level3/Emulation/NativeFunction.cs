namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A function whose code does not run. The witness does its work itself, because it belongs to the runtime or to another library.
/// </summary>
/// <param name="Name">What it is called.</param>
/// <param name="Work">Does the work and says what comes next. The arguments and the result are in the registers.</param>
internal sealed record NativeFunction(string Name, Func<EmulatedMachine, FunctionEnd> Work)
{
	/// <summary>
	/// Creates a function that always returns to its caller.
	/// </summary>
	/// <param name="name">What it is called.</param>
	/// <param name="work">Gives the result.</param>
	public static NativeFunction Create(string name, Func<EmulatedMachine, ulong> work)
	{
		return new NativeFunction(name, m =>
		{
			m.Processor.Result = work.Invoke(m);
			return FunctionEnd.Return;
		});
	}
}

/// <summary>
/// What comes after the work of a <see cref="NativeFunction"/>.
/// </summary>
internal enum FunctionEnd
{
	/// <summary>
	/// The caller goes on.
	/// </summary>
	Return,

	/// <summary>
	/// The work has set the address of the next instruction.
	/// </summary>
	Jump,

	/// <summary>
	/// The real code runs, because the function has nothing to say about these arguments.
	/// </summary>
	RunCode,
}
