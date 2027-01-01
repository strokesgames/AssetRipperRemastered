namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// What one version of a method has done.
/// </summary>
/// <param name="Result">Its result.</param>
/// <param name="Exception">The address of the exception that it has thrown, or 0.</param>
/// <param name="Crash">How it has used memory that does not exist, or null.</param>
/// <param name="Memory">The memory afterwards.</param>
/// <param name="Calls">The calls that left the code.</param>
/// <param name="Delegates">The numbers of the delegates that nobody has written.</param>
/// <param name="Snapshot">The memory at the time of the wanted call, or null.</param>
internal sealed record WitnessOutcome(NativeValue Result, ulong Exception, BadAddressException? Crash, IMemoryReader Memory, LoggedCall[] Calls, Func<ulong, int?> Delegates, MemorySnapshot? Snapshot)
{
	/// <summary>
	/// Whether it has used memory that does not exist.
	/// </summary>
	public bool HasCrashed => Crash is not null;
}
