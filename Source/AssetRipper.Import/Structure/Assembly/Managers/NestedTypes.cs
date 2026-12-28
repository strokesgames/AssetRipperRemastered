using AsmResolver.DotNet;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Finds classes that are declared inside of other classes.
/// </summary>
/// <remarks>
/// Unity writes the class of a <c>[SerializeReference]</c> value as <c>Outer/Inner</c>, while a module only knows its top level classes by name.
/// </remarks>
internal static class NestedTypes
{
	private const char Separator = '/';

	/// <summary>
	/// Finds a class by the name that Unity gives it.
	/// </summary>
	/// <param name="module">The module with the class.</param>
	/// <param name="namespace">The namespace of the outermost class.</param>
	/// <param name="name">The names of all classes from the outermost to the innermost, separated by slashes.</param>
	/// <returns>The class, or null if the name has no slash or a part of it does not exist.</returns>
	public static TypeDefinition? Find(ModuleDefinition module, string @namespace, string name)
	{
		string[] parts = name.Split(Separator);
		if (parts.Length == 1)
		{
			return null;
		}
		TypeDefinition? type = module.TopLevelTypes.FirstOrDefault(t => t.Name == parts[0] && (t.Namespace?.Value ?? "") == @namespace);
		foreach (string part in parts.Skip(1))
		{
			type = type?.NestedTypes.FirstOrDefault(t => t.Name == part);
		}
		return type;
	}
}
