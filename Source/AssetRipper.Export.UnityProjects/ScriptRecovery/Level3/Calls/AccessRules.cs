using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using AssemblyNameInfo = System.Reflection.Metadata.AssemblyNameInfo;
using AssemblyNameFlags = System.Reflection.AssemblyNameFlags;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// The accessibility rules of C#, applied to metadata.
/// </summary>
/// <remarks>
/// <para>
/// The code of a method can name what its type and all types around it can name. Unlike IL, C# has a rule for the object of a
/// protected instance member: it must be of the accessing type or of a type derived from it.
/// </para>
/// <para>
/// Internal members of another assembly count only if that assembly names this one as a friend without a public key, because an
/// exported project is not signed.
/// </para>
/// </remarks>
internal sealed class AccessRules : IAccessRules
{
	private const string FriendAttribute = "InternalsVisibleToAttribute";

	private readonly ManagedModel model;
	private readonly ConcurrentDictionary<AssemblyDefinition, HashSet<string>> friends = new();

	public AccessRules(ManagedModel model)
	{
		this.model = model;
	}

	/// <inheritdoc/>
	public bool CanAccess(ManagedMethod from, ManagedType type)
	{
		return (type.ElementType is null || CanAccess(from, type.ElementType))
			&& CanAccessAll(from, type.GenericArguments)
			&& (type.Definition is null || CanAccess(from.Definition.DeclaringType!, type.Definition));
	}

	/// <inheritdoc/>
	public bool CanAccess(ManagedMethod from, ManagedField field, ManagedType? receiver)
	{
		Visibility visibility = (Visibility)(field.Definition.Attributes & FieldAttributes.FieldAccessMask);
		return CanAccess(from, field.Owner)
			&& IsVisible(from.Definition.DeclaringType!, field.Definition.DeclaringType!, visibility, receiver);
	}

	/// <inheritdoc/>
	public bool CanAccess(ManagedMethod from, ManagedMethod method, ManagedType? receiver)
	{
		Visibility visibility = (Visibility)(method.Definition.Attributes & MethodAttributes.MemberAccessMask);
		return CanAccess(from, method.Owner)
			&& CanAccessAll(from, method.GenericArguments)
			&& IsVisible(from.Definition.DeclaringType!, method.Definition.DeclaringType!, visibility, receiver);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The methods of a generated class may use the fields of that class. A method may use the class for the variables of its lambda
	/// expressions, because the source has the variables themselves, and an iterator the class for its states. An accessor may use the
	/// field that the compiler made for its property. The field behind an event has the name of the event, which means the field only
	/// inside the type.
	/// </remarks>
	public bool IsCompilerGenerated(ManagedMethod from, ManagedField field)
	{
		TypeDefinition owner = field.Definition.DeclaringType!;
		if (owner.Events.Any(e => e.Name == field.Definition.Name) && !IsInside(from.Definition.DeclaringType!, owner))
		{
			return true;
		}
		return !SourceNames.CanName(field.Definition)
			&& !AreInOneGeneratedType(from.Definition, owner)
			&& !SourceNames.IsClosureOf(from.Definition, owner)
			&& !SourceNames.IsIteratorOf(from.Definition, owner)
			&& !IsAccessorOf(from.Definition, field.Definition);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The methods of a generated class may call each other.
	/// </remarks>
	public bool IsCompilerGenerated(ManagedMethod from, ManagedMethod method)
	{
		return !SourceNames.CanName(method.Definition)
			&& !AreInOneGeneratedType(from.Definition, method.Definition.DeclaringType)
			// A destructor calls that of the base class without saying so. FinalizerRules looks whether the body is one.
			&& !(FinalizerRules.IsFinalizer(from.Definition) && FinalizerRules.IsFinalizer(method.Definition) && from != method)
			&& !(method.IsInstanceConstructor
				&& (SourceNames.IsClosureOf(from.Definition, method.Definition.DeclaringType) || SourceNames.IsIteratorOf(from.Definition, method.Definition.DeclaringType)));
	}

	/// <inheritdoc/>
	public bool IsLambda(ManagedMethod from, ManagedMethod method)
	{
		return SourceNames.IsLambdaOf(from.Definition, method.Definition);
	}

	/// <inheritdoc/>
	public bool IsLambdaCache(ManagedMethod from, ManagedField field)
	{
		return field.IsStatic
			&& field.Definition.Name?.Value.StartsWith(SourceNames.LambdaObject, StringComparison.Ordinal) is true
			&& SourceNames.IsLambdaHolderOf(from.Definition, field.Definition.DeclaringType);
	}

	private bool CanAccessAll(ManagedMethod from, ImmutableArray<ManagedType> types)
	{
		foreach (ManagedType type in types)
		{
			if (!CanAccess(from, type))
			{
				return false;
			}
		}
		return true;
	}

	private static bool AreInOneGeneratedType(MethodDefinition from, TypeDefinition? type)
	{
		return SourceNames.GetGeneratedType(type) is { } generated && SourceNames.GetGeneratedType(from.DeclaringType) == generated;
	}

	private static bool IsAccessorOf(MethodDefinition from, FieldDefinition field)
	{
		if (from.DeclaringType != field.DeclaringType)
		{
			return false;
		}
		// The name says it if the property itself is gone, and the property if the accessor has another name.
		return (from.Name?.Value is { } name
				&& (name.StartsWith("get_", StringComparison.Ordinal) || name.StartsWith("set_", StringComparison.Ordinal))
				&& field.Name == $"<{name[4..]}>k__BackingField")
			|| AutoProperties.FindAccessor(field, false) == from
			|| AutoProperties.FindAccessor(field, true) == from;
	}

	private bool CanAccess(TypeDefinition from, TypeDefinition type)
	{
		if (type.DeclaringType is not { } outer)
		{
			return type.IsPublic || HasInternalAccess(from, type);
		}
		Visibility visibility = (type.Attributes & TypeAttributes.VisibilityMask) switch
		{
			TypeAttributes.NestedPublic => Visibility.Public,
			TypeAttributes.NestedPrivate => Visibility.Private,
			TypeAttributes.NestedAssembly => Visibility.Assembly,
			TypeAttributes.NestedFamily => Visibility.Family,
			TypeAttributes.NestedFamilyOrAssembly => Visibility.FamilyOrAssembly,
			TypeAttributes.NestedFamilyAndAssembly => Visibility.FamilyAndAssembly,
			_ => Visibility.None,
		};
		return CanAccess(from, outer) && IsVisible(from, outer, visibility, null);
	}

	/// <summary>
	/// Whether the code of a type can use a member of another one.
	/// </summary>
	/// <param name="from">The type whose code it is.</param>
	/// <param name="owner">The type that declares the member.</param>
	/// <param name="visibility">The declared accessibility of the member.</param>
	/// <param name="receiver">The static type of the object, or null for static members and types.</param>
	private bool IsVisible(TypeDefinition from, TypeDefinition owner, Visibility visibility, ManagedType? receiver)
	{
		return visibility switch
		{
			Visibility.Public => true,
			Visibility.Private => IsInside(from, owner),
			Visibility.Assembly => HasInternalAccess(from, owner),
			Visibility.Family => HasFamilyAccess(from, owner, receiver),
			Visibility.FamilyOrAssembly => HasInternalAccess(from, owner) || HasFamilyAccess(from, owner, receiver),
			Visibility.FamilyAndAssembly => HasInternalAccess(from, owner) && HasFamilyAccess(from, owner, receiver),
			_ => false,
		};
	}

	/// <summary>
	/// Whether a type is another one or is nested in it. Code of a nested type can use the private members of the types around it.
	/// </summary>
	private static bool IsInside(TypeDefinition type, TypeDefinition outer)
	{
		for (TypeDefinition? current = type; current is not null; current = current.DeclaringType)
		{
			if (current == outer)
			{
				return true;
			}
		}
		return false;
	}

	private bool HasFamilyAccess(TypeDefinition from, TypeDefinition owner, ManagedType? receiver)
	{
		while (receiver is { Parameter: not null })
		{
			// A value of a generic parameter has the members of the class in its constraints.
			receiver = model.GetBaseType(receiver);
		}
		if (IsInside(from, owner))
		{
			return true;
		}
		for (TypeDefinition? current = from; current is not null; current = current.DeclaringType)
		{
			if (IsDerivedFrom(current, owner) && (receiver is null || (receiver.Definition is { } type && IsDerivedFrom(type, current))))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a type is another one or derives from it.
	/// </summary>
	private bool IsDerivedFrom(TypeDefinition type, TypeDefinition baseType)
	{
		TypeDefinition? current = type;
		while (current is not null)
		{
			if (current == baseType)
			{
				return true;
			}
			current = current.BaseType is { } next && next.TryResolve(model.Context, out TypeDefinition? definition) ? definition : null;
		}
		return false;
	}

	private bool HasInternalAccess(TypeDefinition from, TypeDefinition owner)
	{
		if (from.DeclaringModule == owner.DeclaringModule)
		{
			return true;
		}
		return owner.DeclaringModule?.Assembly is { } granting
			&& from.DeclaringModule?.Assembly?.Name?.Value is { } wanting
			&& friends.GetOrAdd(granting, FindFriends).Contains(wanting);
	}

	private static HashSet<string> FindFriends(AssemblyDefinition assembly)
	{
		HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
		foreach (CustomAttribute attribute in assembly.CustomAttributes)
		{
			if (attribute.Constructor?.DeclaringType is { Namespace.Value: "System.Runtime.CompilerServices", Name.Value: FriendAttribute }
				&& attribute.Signature is { FixedArguments: [{ Element: { } value }] }
				&& AssemblyNameInfo.TryParse(value.ToString(), out AssemblyNameInfo? info)
				&& ((info.Flags & AssemblyNameFlags.PublicKey) == 0 || info.PublicKeyOrToken.IsDefaultOrEmpty))
			{
				names.Add(info.Name);
			}
		}
		return names;
	}

	/// <summary>
	/// Who can use a member. The numbers are those of the metadata of fields and methods.
	/// </summary>
	private enum Visibility
	{
		/// <summary>Nobody, because it can only be referenced from its own module by its number.</summary>
		None = 0,
		Private = 1,
		FamilyAndAssembly = 2,
		Assembly = 3,
		Family = 4,
		FamilyOrAssembly = 5,
		Public = 6,
	}
}
