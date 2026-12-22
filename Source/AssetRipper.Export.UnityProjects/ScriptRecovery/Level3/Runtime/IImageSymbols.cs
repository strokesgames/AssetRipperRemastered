namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The names that a binary keeps because the loader needs them.
/// </summary>
/// <remarks>
/// They are the fixed points of everything that is known about the runtime. The meaning of an exported function of IL2CPP or of an
/// imported C function is documented, and the names cannot be removed without breaking the game.
/// </remarks>
internal interface IImageSymbols
{
	/// <summary>
	/// The address of an exported function, or null if there is none with this name.
	/// </summary>
	ulong? FindExport(string name);

	/// <summary>
	/// The name by which the loader finds the function or variable whose address it writes to a place, or null if it does not write
	/// such an address there.
	/// </summary>
	/// <param name="address">The address of the eight bytes that hold the pointer.</param>
	string? FindImport(ulong address);
}
