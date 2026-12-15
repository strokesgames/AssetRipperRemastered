using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// The declared accessibility of a property or indexer and of its accessors.
/// </summary>
/// <param name="Property">The accessibility of the property.</param>
/// <param name="Getter">The accessibility of the getter, or null when there is no getter.</param>
/// <param name="Setter">The accessibility of the setter, or null when there is no setter.</param>
internal readonly record struct PropertyAccessibility(Accessibility Property, Accessibility? Getter, Accessibility? Setter)
{
	/// <summary>
	/// Whether an override can be declared with these accessibilities in C#.
	/// </summary>
	/// <remarks>
	/// An accessor whose accessibility differs from the property's needs its own modifier. That modifier must be more
	/// restrictive than the property's, and only one of the two accessors can have one. An override may give its only accessor a modifier.
	/// </remarks>
	public bool CanBeDeclared
	{
		get
		{
			bool getterModifier = Getter is { } getter && getter != Property;
			bool setterModifier = Setter is { } setter && setter != Property;
			if (getterModifier && setterModifier)
			{
				return false;
			}
			return (!getterModifier || IsMoreRestrictive(Getter!.Value, Property))
				&& (!setterModifier || IsMoreRestrictive(Setter!.Value, Property));
		}
	}

	/// <summary>
	/// Whether an accessor with this accessibility is more restrictive than a property with the other, as the compiler decides it.
	/// </summary>
	/// <remarks>
	/// <c>protected</c> and <c>internal</c> do not restrict each other.
	/// </remarks>
	private static bool IsMoreRestrictive(Accessibility accessor, Accessibility property)
	{
		if (accessor is Accessibility.Protected && property is Accessibility.Internal)
		{
			return false;
		}
		return GetRank(accessor) < GetRank(property);
	}

	private static int GetRank(Accessibility accessibility)
	{
		return accessibility switch
		{
			Accessibility.Private => 1,
			Accessibility.ProtectedAndInternal => 2,
			Accessibility.Protected => 3,
			Accessibility.Internal => 4,
			Accessibility.ProtectedOrInternal => 5,
			Accessibility.Public => 6,
			_ => 0,
		};
	}
}
