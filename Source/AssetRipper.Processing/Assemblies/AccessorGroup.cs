using AsmResolver.DotNet;
using System.Globalization;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// The properties or events that need the same name, because their accessors override or implement each other.
/// </summary>
internal sealed class AccessorGroup
{
	private readonly List<AccessorOwner> owners = [];
	/// <summary>
	/// All accessors with what C# writes before the name. Some have no property, because it is gone or in an assembly that cannot be changed.
	/// </summary>
	private readonly Dictionary<MethodDefinition, string> methods = new(ReferenceEqualityComparer.Instance);
	private readonly ProjectTypes types;

	private AccessorGroup(ProjectTypes types)
	{
		this.types = types;
	}

	/// <summary>
	/// The properties and events.
	/// </summary>
	public IReadOnlyList<AccessorOwner> Owners => owners;

	/// <summary>
	/// The name that fits best.
	/// </summary>
	public string Name { get; private set; } = "";

	/// <summary>
	/// Whether no other name is possible, because a member of the engine or of the class library has this one.
	/// </summary>
	public bool HasFixedName { get; private set; }

	/// <summary>
	/// Whether everything in the group can get another name.
	/// </summary>
	public bool CanBeRenamed { get; private set; }

	/// <summary>
	/// Whether the properties and events already have the name of their accessors, and the accessors the usual names.
	/// </summary>
	public bool HasUsualNames => owners.All(owner => owner.HasName(Name)) && methods.All(method => method.Key.Name == $"{method.Value}{Name}");

	/// <summary>
	/// Everything in the group that can be renamed.
	/// </summary>
	public IEnumerable<IMemberDefinition> Members => GetNewNames(Name).Select(pair => pair.Member);

	/// <summary>
	/// Puts all properties and events into groups.
	/// </summary>
	/// <param name="owners">The properties and events.</param>
	/// <param name="families">The methods that override and implement each other.</param>
	/// <param name="types">The types that can be changed.</param>
	public static IEnumerable<AccessorGroup> FindAll(IReadOnlyList<AccessorOwner> owners, MethodFamilies families, ProjectTypes types)
	{
		Dictionary<MethodDefinition, AccessorOwner> ownersByMethod = new(ReferenceEqualityComparer.Instance);
		foreach (AccessorOwner owner in owners)
		{
			foreach ((MethodDefinition method, _) in owner.Accessors)
			{
				ownersByMethod.TryAdd(method, owner);
			}
		}
		// All indexers of a type have the same name in C#.
		ILookup<TypeDefinition, AccessorOwner> indexers = owners.Where(owner => owner.IsIndexer).ToLookup(owner => owner.Type);

		HashSet<AccessorOwner> visited = [];
		foreach (AccessorOwner first in owners)
		{
			if (!visited.Add(first))
			{
				continue;
			}
			AccessorGroup group = new(types);
			Queue<AccessorOwner> queue = new([first]);
			while (queue.TryDequeue(out AccessorOwner? owner))
			{
				group.owners.Add(owner);
				foreach ((MethodDefinition accessor, string prefix) in owner.Accessors)
				{
					foreach (MethodDefinition method in families.GetFamily(accessor))
					{
						group.methods.TryAdd(method, prefix);
						if (ownersByMethod.TryGetValue(method, out AccessorOwner? relative) && visited.Add(relative))
						{
							queue.Enqueue(relative);
						}
					}
				}
				foreach (AccessorOwner indexer in owner.IsIndexer ? indexers[owner.Type] : [])
				{
					if (visited.Add(indexer))
					{
						queue.Enqueue(indexer);
					}
				}
			}
			group.ChooseName();
			yield return group;
		}
	}

	/// <summary>
	/// The present names of everything that would get another one if the group had this name.
	/// </summary>
	public IEnumerable<string> GetChangingNames(string name)
	{
		return GetNewNames(name).Where(pair => pair.Member.Name != pair.Name).Select(pair => pair.Member.Name!);
	}

	/// <summary>
	/// The names that the types would have to have free if the group had this name.
	/// </summary>
	public IEnumerable<(TypeDefinition Type, string Name)> GetNames(string name)
	{
		return GetNewNames(name).Select(pair => (pair.Member.DeclaringType!, pair.Name));
	}

	/// <summary>
	/// Gives this name to the properties, events and accessors, and to the fields that the compiler made for them.
	/// </summary>
	public void Rename(string name, MemberRenames renames)
	{
		foreach ((IMemberDefinition member, string newName) in GetNewNames(name))
		{
			renames.Set(member, newName);
		}
	}

	private IEnumerable<(IMemberDefinition Member, string Name)> GetNewNames(string name)
	{
		foreach (AccessorOwner owner in owners)
		{
			yield return (owner.Member, name);
			if (owner.Member is EventDefinition)
			{
				// The decompiler only knows the field of an event by the same name.
				if (owner.Type.Fields.FirstOrDefault(f => f.Name == owner.Member.Name) is { } field)
				{
					yield return (field, name);
				}
			}
			else if (FindBackingField(owner) is { } field)
			{
				yield return (field, $"<{name}>k__BackingField");
			}
		}
		foreach ((MethodDefinition method, string prefix) in methods)
		{
			if (types.Contains(method.DeclaringType))
			{
				yield return (method, $"{prefix}{name}");
			}
		}
	}

	private static FieldDefinition? FindBackingField(AccessorOwner property)
	{
		string name = $"<{property.Member.Name}>k__BackingField";
		return property.Type.Fields.FirstOrDefault(f => f.Name == name);
	}

	private void ChooseName()
	{
		string[] fixedNames = [.. methods.Where(method => !types.Contains(method.Key.DeclaringType))
			.Select(method => GetNameBehindPrefix(method.Key, method.Value) ?? "")
			.Distinct(StringComparer.Ordinal)];
		HasFixedName = fixedNames.Length > 0;
		// An accessor that kept its usual name has the original one.
		Name = fixedNames.FirstOrDefault()
			?? GetMostFrequent(methods.Select(method => GetNameBehindPrefix(method.Key, method.Value)))
			?? GetSharedName()
			?? GetMostFrequent(methods.Where(method => method.Value is "get_" or "add_").Select(method => method.Key.Name?.Value))
			?? GetMostFrequent(methods.Select(method => method.Key.Name?.Value))
			?? "";
		CanBeRenamed = fixedNames.Length <= 1
			&& Name.Length > 0
			&& methods.All(method => !types.Contains(method.Key.DeclaringType) || !AccessorNameProcessor.IsExplicit(method.Key))
			&& !owners.Any(owner => owner.Member.Name != Name && owner.Member is PropertyDefinition && FindBackingField(owner) is { } field && IsSaved(field));
	}

	/// <summary>
	/// The name that all properties and events have already, or null. C# only needs the accessors to follow then.
	/// </summary>
	/// <remarks>
	/// Some obfuscators leave names of properties that are read by reflection, and a serializer can write them into its files. A name with
	/// letters that C# does not know is not worth keeping: the decompiler replaces them, and the name is another one than in a library.
	/// </remarks>
	private string? GetSharedName()
	{
		string name = owners[0].Member.Name!;
		return IsIdentifier(name) && name.All(IsLetterOfAName) && owners.TrueForAll(owner => owner.Member.Name == name) ? name : null;
	}

	/// <summary>
	/// The name that occurs most often, and the first one of the alphabet among those.
	/// </summary>
	private static string? GetMostFrequent(IEnumerable<string?> names)
	{
		return names.OfType<string>()
			.Where(IsIdentifier)
			.CountBy(name => name, StringComparer.Ordinal)
			.OrderByDescending(pair => pair.Value)
			.ThenBy(pair => pair.Key, StringComparer.Ordinal)
			.Select(pair => pair.Key)
			.FirstOrDefault();
	}

	private static string? GetNameBehindPrefix(MethodDefinition method, string prefix)
	{
		string name = method.Name?.Value ?? "";
		return name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length ? name[prefix.Length..] : null;
	}

	/// <remarks>
	/// The decompiler replaces the letters that C# does not know, but gives another meaning to names such as <c>IDoor.Open</c>.
	/// </remarks>
	private static bool IsIdentifier(string name)
	{
		return name.Length > 0 && !char.IsAsciiDigit(name[0]) && name.All(c => !char.IsAscii(c) || char.IsAsciiLetterOrDigit(c) || c == '_');
	}

	/// <summary>
	/// Whether C# allows a character behind the first one of a name.
	/// </summary>
	private static bool IsLetterOfAName(char c)
	{
		return char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
	}

	/// <summary>
	/// Whether Unity saves a field that the compiler made. Its name is in the assets then.
	/// </summary>
	private static bool IsSaved(FieldDefinition field)
	{
		return field.CustomAttributes.Any(a => a.IsSerializeField() || a.IsType("UnityEngine", "SerializeReference"));
	}
}
