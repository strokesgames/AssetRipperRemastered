using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Import.Structure.Assembly.Managers;
using System.Runtime.CompilerServices;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// New names for types and members of the loaded assemblies.
/// </summary>
/// <remarks>
/// References find what they refer to by name, so all of them have to be followed before the first name changes.
/// </remarks>
internal sealed class MemberRenames
{
	/// <summary>
	/// The managers whose assemblies got new names, which are not the names in their files any more.
	/// </summary>
	private static readonly ConditionalWeakTable<IAssemblyManager, object> Renamed = [];

	private readonly Dictionary<IMetadataMember, (string OldName, string NewName)> names = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Whether something in the assemblies of a manager got a new name through <see cref="Apply"/>.
	/// </summary>
	public static bool WereApplied(IAssemblyManager manager)
	{
		return Renamed.TryGetValue(manager, out _);
	}

	/// <summary>
	/// The number of types and members that get another name.
	/// </summary>
	public int Count => names.Count;

	/// <summary>
	/// Whether a type or a member already has a new name.
	/// </summary>
	public bool Contains(IMemberDefinition member)
	{
		return names.ContainsKey(member);
	}

	/// <summary>
	/// The new name of a type or a member, or its present one if it keeps it.
	/// </summary>
	public string? GetName(IMemberDefinition member)
	{
		return names.TryGetValue(member, out (string OldName, string NewName) name) ? name.NewName : member.Name;
	}

	/// <summary>
	/// Sets the new name of a type, method, field, property or event. A name that is the present one changes nothing.
	/// </summary>
	public void Set(IMemberDefinition member, string name)
	{
		if (member.Name is { } oldName && oldName != name)
		{
			names[member] = (oldName, name);
		}
		else
		{
			names.Remove(member);
		}
	}

	/// <summary>
	/// Changes the names of the types and members, and of everything that refers to them.
	/// </summary>
	public void Apply(IAssemblyManager manager)
	{
		if (names.Count == 0)
		{
			return;
		}

		Renamed.AddOrUpdate(manager, manager);
		NamedReferences references = NamedReferences.Find(manager, names.Values.Select(name => name.OldName).ToHashSet(StringComparer.Ordinal));
		RuntimeContext? context = manager.RuntimeContext;
		List<Action> changes = [];
		foreach (TypeReference reference in references.Types)
		{
			if (reference.TryResolve(context, out TypeDefinition? type) && names.TryGetValue(type, out (string OldName, string NewName) name))
			{
				changes.Add(() => reference.Name = name.NewName);
			}
		}
		foreach (ExportedType reference in references.ForwardedTypes)
		{
			if (reference.TryResolve(context, out TypeDefinition? type) && names.TryGetValue(type, out (string OldName, string NewName) name))
			{
				changes.Add(() => reference.Name = name.NewName);
			}
		}
		foreach (MemberReference reference in references.Members)
		{
			if (reference.TryResolve(context, out IMemberDefinition? member) && names.TryGetValue(member, out (string OldName, string NewName) name))
			{
				changes.Add(() => reference.Name = name.NewName);
			}
		}
		foreach (CustomAttribute attribute in references.Attributes)
		{
			foreach (CustomAttributeNamedArgument argument in attribute.Signature!.NamedArguments)
			{
				if (AttributeMembers.Find(attribute, argument, context) is { } member && names.TryGetValue(member, out (string OldName, string NewName) name))
				{
					changes.Add(() => argument.MemberName = name.NewName);
				}
			}
		}

		foreach ((IMetadataMember member, (string oldName, string newName)) in names)
		{
			Rename(member, oldName, newName);
		}
		foreach (Action change in changes)
		{
			change.Invoke();
		}
		manager.ClearStreamCache();
	}

	private static void Rename(IMetadataMember member, string oldName, string newName)
	{
		switch (member)
		{
			case TypeDefinition type:
				type.Name = newName;
				break;
			case MethodDefinition method:
				method.Name = newName;
				break;
			case FieldDefinition field:
				field.Name = newName;
				break;
			case EventDefinition @event:
				@event.Name = newName;
				break;
			case PropertyDefinition property:
				property.Name = newName;
				RenameDefaultMember(property.DeclaringType, oldName, newName);
				break;
		}
	}

	/// <summary>
	/// An attribute of the type names its indexers.
	/// </summary>
	private static void RenameDefaultMember(TypeDefinition? type, string oldName, string newName)
	{
		foreach (CustomAttribute attribute in type?.CustomAttributes ?? [])
		{
			if (attribute.IsType("System.Reflection", "DefaultMemberAttribute")
				&& AttributeMembers.TryRead(attribute) is { FixedArguments: [{ Element: { } element } argument] } signature
				&& element.ToString() == oldName)
			{
				signature.FixedArguments[0] = new CustomAttributeArgument(argument.ArgumentType, newName);
			}
		}
	}
}
