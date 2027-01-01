namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Code used memory that does not exist. In the real program this would be an access violation.
/// </summary>
/// <param name="address">The address.</param>
internal sealed class BadAddressException(ulong address) : Exception($"nothing is at {address:X}")
{
	/// <summary>
	/// The address.
	/// </summary>
	public ulong Address => address;

	/// <summary>
	/// Where the code was, or 0.
	/// </summary>
	public ulong Position { get; set; }
}
