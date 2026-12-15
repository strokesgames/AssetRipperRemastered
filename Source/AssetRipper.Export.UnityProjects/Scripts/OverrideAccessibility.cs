using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection;
using System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Decides the accessibility the C# compiler requires on the declaration of an override.
/// </summary>
/// <remarks>
/// C# requires an override to repeat the declared accessibility of the member it overrides, with one exception:
/// an override of a <c>protected internal</c> member from an assembly whose internals it cannot see is declared <c>protected</c>.
/// Anything else is error CS0507. IL has no such rule, and the IL post-processors of Netcode for GameObjects and Mirror
/// add overrides that copy the attributes of the base member, so the decompiler writes <c>protected internal override</c>
/// where the compiler only accepts <c>protected override</c>.
/// <para>
/// The overridden member is judged by what the compiler will see: its metadata, or, when it is itself an override
/// in an assembly exported as source, the accessibility this class gives it. Internal access follows the compiler's
/// rules for <see cref="System.Runtime.CompilerServices.InternalsVisibleToAttribute"/>, for an exported assembly that is not strong-named.
/// </para>
/// </remarks>
internal sealed class OverrideAccessibility
{
	private const string InternalsVisibleToAttribute = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";
	private const int MaxDepth = 256;

	private readonly Func<IModule, bool> isDecompiled;
	private readonly Dictionary<IMember, Accessibility> declared = [];
	private readonly Dictionary<IModule, HashSet<string>> friends = [];

	/// <param name="isDecompiled">Whether a module is exported as source decompiled with these rules.</param>
	public OverrideAccessibility(Func<IModule, bool> isDecompiled)
	{
		this.isDecompiled = isDecompiled;
	}

	/// <summary>
	/// The accessibility an override must be declared with, or null when it cannot be decided.
	/// </summary>
	/// <remarks>
	/// Null when the member overrides nothing the decompiler can find, or when the overridden member is not visible from the override.
	/// The compiler then reports another error or looks further up, and the declaration is best left as it is.
	/// </remarks>
	public Accessibility? GetRequiredAccessibility(IMember member)
	{
		return GetRequiredAccessibility(member.MemberDefinition, 0);
	}

	/// <summary>
	/// The accessibility to declare a property or indexer override and its accessors with.
	/// </summary>
	/// <remarks>
	/// When the required accessibilities cannot be written in C#, because an accessor would be more accessible than its property
	/// or both accessors would need their own modifier, the accessibility from metadata is kept.
	/// </remarks>
	public PropertyAccessibility GetPropertyAccessibility(IProperty property)
	{
		return GetPropertyAccessibility((IProperty)property.MemberDefinition, 0);
	}

	/// <summary>
	/// Whether an assembly can see the internals of another, as the compiler decides it for an assembly that is not strong-named.
	/// </summary>
	public bool HasInternalAccess(IModule wanting, IModule granting)
	{
		if (wanting == granting || string.Equals(wanting.AssemblyName, granting.AssemblyName, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (!friends.TryGetValue(granting, out HashSet<string>? names))
		{
			names = new(StringComparer.OrdinalIgnoreCase);
			foreach (IAttribute attribute in granting.GetAssemblyAttributes())
			{
				if (attribute.AttributeType.FullName == InternalsVisibleToAttribute
					&& attribute.FixedArguments.Length == 1
					&& attribute.FixedArguments[0].Value is string friend
					&& TryGetFriendName(friend, out string? name))
				{
					names.Add(name);
				}
			}
			friends.Add(granting, names);
		}
		return names.Contains(wanting.AssemblyName);
	}

	/// <summary>
	/// The assembly name an <see cref="System.Runtime.CompilerServices.InternalsVisibleToAttribute"/> grants access to,
	/// if an assembly that is not strong-named can use it.
	/// </summary>
	/// <remarks>
	/// The compiler ignores a value that is not a valid assembly name. A value with a full public key only matches
	/// an assembly signed with that key, which an exported Unity project does not have. A public key token is not
	/// a public key, so the compiler does not hold it against an unsigned assembly.
	/// </remarks>
	internal static bool TryGetFriendName(string value, [NotNullWhen(true)] out string? name)
	{
		if (AssemblyNameInfo.TryParse(value.AsSpan(), out AssemblyNameInfo? info)
			&& info.Name.Length > 0
			&& ((info.Flags & AssemblyNameFlags.PublicKey) == 0 || info.PublicKeyOrToken.IsDefaultOrEmpty))
		{
			name = info.Name;
			return true;
		}
		name = null;
		return false;
	}

	private Accessibility? GetRequiredAccessibility(IMember member, int depth)
	{
		IMember? overridden = InheritanceHelper.GetBaseMember(member)?.MemberDefinition;
		if (overridden is null || member.ParentModule is not { } module || overridden.ParentModule is not { } overriddenModule)
		{
			return null;
		}
		Accessibility accessibility = GetDeclaredAccessibility(overridden, depth + 1);
		bool internalAccess = HasInternalAccess(module, overriddenModule);
		return accessibility switch
		{
			Accessibility.Public or Accessibility.Protected => accessibility,
			Accessibility.ProtectedOrInternal => internalAccess ? Accessibility.ProtectedOrInternal : Accessibility.Protected,
			Accessibility.Internal or Accessibility.ProtectedAndInternal when internalAccess => accessibility,
			_ => null,
		};
	}

	/// <summary>
	/// The accessibility the compiler sees on the declaration of a member.
	/// </summary>
	private Accessibility GetDeclaredAccessibility(IMember member, int depth)
	{
		if (declared.TryGetValue(member, out Accessibility cached))
		{
			return cached;
		}
		Accessibility result = member.Accessibility;
		if (depth < MaxDepth && member.IsOverride && member.ParentModule is { } module && isDecompiled(module))
		{
			if (member is IMethod { AccessorOwner: IProperty owner } accessor)
			{
				// An accessor is declared together with its property.
				IProperty ownerDefinition = (IProperty)owner.MemberDefinition;
				PropertyAccessibility property = GetPropertyAccessibility(ownerDefinition, depth);
				if (accessor.Equals(ownerDefinition.Getter))
				{
					result = property.Getter ?? result;
				}
				else if (accessor.Equals(ownerDefinition.Setter))
				{
					result = property.Setter ?? result;
				}
			}
			else if (member is IProperty property)
			{
				result = GetPropertyAccessibility(property, depth).Property;
			}
			else
			{
				result = GetRequiredAccessibility(member, depth) ?? result;
			}
		}
		declared[member] = result;
		return result;
	}

	private PropertyAccessibility GetPropertyAccessibility(IProperty property, int depth)
	{
		PropertyAccessibility original = new(property.Accessibility, property.Getter?.Accessibility, property.Setter?.Accessibility);
		if (!property.IsOverride)
		{
			return original;
		}
		Accessibility own = GetRequiredAccessibility(property, depth) ?? property.Accessibility;
		Accessibility? getter = property.Getter is { } get ? GetRequiredAccessibility(get.MemberDefinition, depth) ?? get.Accessibility : null;
		Accessibility? setter = property.Setter is { } set ? GetRequiredAccessibility(set.MemberDefinition, depth) ?? set.Accessibility : null;
		PropertyAccessibility required = new(own, getter, setter);
		return required.CanBeDeclared ? required : original;
	}
}
