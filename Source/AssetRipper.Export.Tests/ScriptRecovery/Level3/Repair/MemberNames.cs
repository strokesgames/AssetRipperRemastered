using AsmResolver;
using AsmResolver.DotNet;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// New names for members of loaded assemblies.
/// </summary>
internal sealed class MemberNames
{
	private readonly Dictionary<IMetadataMember, (Utf8String? Space, Utf8String? Name)> names = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The number of members that get another name.
	/// </summary>
	public int Count => names.Count;

	/// <summary>
	/// Whether a member already has a new name.
	/// </summary>
	public bool Contains(IMetadataMember member)
	{
		return names.ContainsKey(member);
	}

	/// <summary>
	/// The new name of a method, or null if it keeps its name.
	/// </summary>
	public Utf8String? Find(MethodDefinition method)
	{
		return names.TryGetValue(method, out (Utf8String? Space, Utf8String? Name) found) ? found.Name : null;
	}

	/// <summary>
	/// Sets the new name of a type.
	/// </summary>
	public void Set(TypeDefinition type, Utf8String? space, Utf8String? name)
	{
		names[type] = (space, name);
	}

	/// <summary>
	/// Sets the new name of a field.
	/// </summary>
	public void Set(FieldDefinition field, Utf8String? name)
	{
		names[field] = (null, name);
	}

	/// <summary>
	/// Sets the new name of a method.
	/// </summary>
	public void Set(MethodDefinition method, Utf8String? name)
	{
		names[method] = (null, name);
	}

	/// <summary>
	/// Gives a member the name of its counterpart. One without a counterpart gets a name that nothing else has.
	/// </summary>
	public void SetCounterpart(IMetadataMember member, IMetadataMember? counterpart)
	{
		names[member] = (member, counterpart) switch
		{
			(TypeDefinition, TypeDefinition other) => (other.Namespace, other.Name),
			(TypeDefinition type, _) => (type.Namespace, $"<unused>{type.Name}"),
			(_, INameProvider other) => (null, other.Name),
			_ => (null, $"<unused>{((INameProvider)member).Name}"),
		};
	}

	/// <summary>
	/// Renames the members and everything that refers to them.
	/// </summary>
	/// <param name="modules">All modules that can refer to them.</param>
	public void Apply(IReadOnlyCollection<ModuleDefinition> modules)
	{
		// References find their members by name, so all of them have to be followed before the first name changes.
		List<(TypeReference Reference, TypeDefinition Definition)> types = [];
		List<(MemberReference Reference, IMetadataMember Definition)> members = [];
		foreach (ModuleDefinition module in modules)
		{
			foreach (TypeReference reference in module.GetImportedTypeReferences())
			{
				if (reference.TryResolve(module.RuntimeContext, out TypeDefinition? definition) && names.ContainsKey(definition))
				{
					types.Add((reference, definition));
				}
			}
			foreach (MemberReference reference in module.GetImportedMemberReferences())
			{
				if (reference.TryResolve(module.RuntimeContext, out IMemberDefinition? definition) && definition is IMetadataMember member && names.ContainsKey(member))
				{
					members.Add((reference, member));
				}
			}
		}

		foreach ((IMetadataMember member, (Utf8String? space, Utf8String? name)) in names)
		{
			switch (member)
			{
				case TypeDefinition type:
					type.Namespace = space;
					type.Name = name;
					break;
				case MethodDefinition method:
					method.Name = name;
					break;
				case FieldDefinition field:
					field.Name = name;
					break;
			}
		}
		foreach ((TypeReference reference, TypeDefinition definition) in types)
		{
			reference.Namespace = definition.Namespace;
			reference.Name = definition.Name;
		}
		foreach ((MemberReference reference, IMetadataMember definition) in members)
		{
			reference.Name = names[definition].Name;
		}
	}
}
