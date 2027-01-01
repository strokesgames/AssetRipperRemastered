using AsmResolver.DotNet;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// The types of the assemblies that a processor may change, because the exported project gets them.
/// </summary>
/// <remarks>
/// The engine and the class library are not among them. Unity brings its own ones, and their names cannot change.
/// </remarks>
internal sealed class ProjectTypes
{
	private readonly HashSet<TypeDefinition> set = new(ReferenceEqualityComparer.Instance);
	private readonly List<TypeDefinition> list = [];

	private ProjectTypes()
	{
	}

	/// <param name="manager">The loaded assemblies.</param>
	/// <param name="assemblies">The names of the assemblies that may be changed.</param>
	public static ProjectTypes Find(IAssemblyManager manager, IReadOnlySet<string> assemblies)
	{
		ProjectTypes result = new();
		if (assemblies.Count > 0)
		{
			manager.ForEachType(type =>
			{
				if (type.DeclaringModule?.Assembly?.Name is { } name && assemblies.Contains(name.Value))
				{
					result.set.Add(type);
					result.list.Add(type);
				}
			});
		}
		return result;
	}

	/// <summary>
	/// The types, in the order of the assemblies. A type comes before the types inside of it.
	/// </summary>
	public IReadOnlyList<TypeDefinition> All => list;

	/// <summary>
	/// Whether a type may be changed.
	/// </summary>
	public bool Contains(TypeDefinition? type)
	{
		return type is not null && set.Contains(type);
	}
}
