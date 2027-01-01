namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The emulated code has thrown an exception of the game.
/// </summary>
/// <param name="address">The address of the exception object.</param>
internal sealed class ManagedException(ulong address) : Exception($"an exception object at {address:X}")
{
	/// <summary>
	/// The address of the exception object.
	/// </summary>
	public ulong Address => address;

	/// <summary>
	/// What a <c>throw</c> statement does with an object that can be null.
	/// </summary>
	/// <remarks>
	/// IL2CPP does not look whether there is an exception, and stores something in it.
	/// </remarks>
	/// <param name="address">The address of the object, or 0.</param>
	public static Exception Create(ulong address)
	{
		return address != 0 ? new ManagedException(address) : new BadAddressException(0);
	}
}
