namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// The collections of the class library whose constructors without arguments only make an empty collection.
/// </summary>
/// <remarks>
/// A repair may call a base constructor that creates one of them, and the check of the methods has to know the same ones. If only one of the two
/// did, the repair would always be taken back and the constructor would lose its code.
/// </remarks>
internal static class PlainCollections
{
	private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "List`1", "Dictionary`2", "HashSet`1", "Queue`1", "Stack`1" };

	/// <summary>
	/// Whether a type is one of them.
	/// </summary>
	public static bool Contains(string? @namespace, string? name)
	{
		return @namespace is "System.Collections.Generic" && name is not null && Names.Contains(name);
	}
}
