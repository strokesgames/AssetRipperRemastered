using AsmResolver.DotNet;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// A property or an event, with the methods that do its work.
/// </summary>
internal sealed class AccessorOwner
{
	private AccessorOwner(TypeDefinition type, IMemberDefinition member, IReadOnlyList<(MethodDefinition Method, string Prefix)> accessors)
	{
		Type = type;
		Member = member;
		Accessors = accessors;
	}

	/// <summary>
	/// The type that declares it.
	/// </summary>
	public TypeDefinition Type { get; }

	/// <summary>
	/// The <see cref="PropertyDefinition"/> or the <see cref="EventDefinition"/>.
	/// </summary>
	public IMemberDefinition Member { get; }

	/// <summary>
	/// The accessors, the getter or <c>add</c> first, with what C# writes before the name of the member, as in <c>get_Count</c>.
	/// </summary>
	public IReadOnlyList<(MethodDefinition Method, string Prefix)> Accessors { get; }

	/// <summary>
	/// Whether it is a property with parameters.
	/// </summary>
	public bool IsIndexer => Member is PropertyDefinition
		&& Accessors.Any(a => a.Method.Signature is { } signature && signature.ParameterTypes.Count > (a.Prefix == "set_" ? 1 : 0));

	/// <summary>
	/// The properties and events of a type that have an accessor.
	/// </summary>
	public static IEnumerable<AccessorOwner> GetAll(TypeDefinition type)
	{
		foreach (PropertyDefinition property in type.Properties)
		{
			if (Create(type, property, (property.GetMethod, "get_"), (property.SetMethod, "set_")) is { } owner)
			{
				yield return owner;
			}
		}
		foreach (EventDefinition @event in type.Events)
		{
			if (Create(type, @event, (@event.AddMethod, "add_"), (@event.RemoveMethod, "remove_"), (@event.FireMethod, "raise_")) is { } owner)
			{
				yield return owner;
			}
		}
	}

	/// <summary>
	/// Whether the member and its accessors have this name.
	/// </summary>
	public bool HasName(string? name)
	{
		return Member.Name == name && Accessors.All(a => a.Method.Name == $"{a.Prefix}{name}");
	}

	private static AccessorOwner? Create(TypeDefinition type, IMemberDefinition member, params (MethodDefinition? Method, string Prefix)[] accessors)
	{
		List<(MethodDefinition Method, string Prefix)> present = [];
		foreach ((MethodDefinition? method, string prefix) in accessors)
		{
			if (method?.Name is not null)
			{
				present.Add((method, prefix));
			}
		}
		return present.Count == 0 || member.Name is null ? null : new AccessorOwner(type, member, present);
	}
}
