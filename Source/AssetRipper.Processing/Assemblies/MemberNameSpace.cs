using AsmResolver.DotNet;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// The names that are in use inside of each type.
/// </summary>
internal sealed class MemberNameSpace
{
	private readonly Dictionary<TypeDefinition, HashSet<string>> names = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IMemberDefinition> changing = new(ReferenceEqualityComparer.Instance);
	private readonly ProjectTypes types;

	/// <param name="types">The types.</param>
	/// <param name="changing">The members that get another name anyway, so that their present ones are free.</param>
	public MemberNameSpace(ProjectTypes types, IEnumerable<IMemberDefinition> changing)
	{
		this.types = types;
		this.changing.UnionWith(changing);
	}

	/// <summary>
	/// Finds a name that is not in use yet.
	/// </summary>
	/// <param name="name">The first choice.</param>
	/// <param name="getNames">All names that this choice needs, with their types.</param>
	public string FindFreeName(string name, Func<string, IEnumerable<(TypeDefinition Type, string Name)>> getNames)
	{
		string candidate = name;
		for (int i = 2; getNames(candidate).Any(IsUsed); i++)
		{
			candidate = $"{name}_{i}";
		}
		return candidate;
	}

	/// <summary>
	/// Marks names as used.
	/// </summary>
	public void Add(IEnumerable<(TypeDefinition Type, string Name)> newNames)
	{
		foreach ((TypeDefinition type, string name) in newNames)
		{
			GetNames(type).Add(name);
		}
	}

	private bool IsUsed((TypeDefinition Type, string Name) name)
	{
		return GetNames(name.Type).Contains(name.Name);
	}

	private HashSet<string> GetNames(TypeDefinition type)
	{
		if (!names.TryGetValue(type, out HashSet<string>? result))
		{
			result = new(StringComparer.Ordinal);
			// C# does not allow a member with the name of its type either.
			result.Add(GetSimpleName(type));
			foreach (GenericParameter parameter in type.GenericParameters)
			{
				result.Add(parameter.Name ?? "");
			}
			foreach (TypeDefinition nestedType in type.NestedTypes)
			{
				result.Add(GetSimpleName(nestedType));
			}
			foreach (IMemberDefinition member in type.Fields.Concat<IMemberDefinition>(type.Methods).Concat(type.Properties).Concat(type.Events))
			{
				if (!changing.Contains(member))
				{
					result.Add(member.Name ?? "");
				}
			}
			names.Add(type, result);
		}
		return result;
	}

	private static string GetSimpleName(TypeDefinition type)
	{
		string name = type.Name?.Value ?? "";
		int index = name.IndexOf('`');
		return index < 0 ? name : name[..index];
	}
}
