using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// The part of the code that can see a member of a type.
/// </summary>
/// <remarks>
/// A member is only seen where every type around it is seen too, so this is a list of limits. C# calls it the accessibility domain.
/// </remarks>
internal readonly struct AccessDomain
{
	private readonly List<(MethodAttributes Access, TypeDefinition Type)> limits;

	/// <param name="access">The access of the member, for example <see cref="MethodAttributes.Family"/>.</param>
	/// <param name="type">The type that declares the member.</param>
	public AccessDomain(MethodAttributes access, TypeDefinition type)
	{
		limits = [(access, type)];
		for (TypeDefinition current = type; ;)
		{
			if (current.DeclaringType is not { } parent)
			{
				limits.Add((current.IsPublic ? MethodAttributes.Public : MethodAttributes.Assembly, current));
				break;
			}
			limits.Add((GetAccess(current), parent));
			current = parent;
		}
	}

	/// <summary>
	/// The access of a type inside of another one.
	/// </summary>
	public static MethodAttributes GetAccess(TypeDefinition nestedType)
	{
		return (nestedType.Attributes & TypeAttributes.VisibilityMask) switch
		{
			TypeAttributes.NestedPublic => MethodAttributes.Public,
			TypeAttributes.NestedFamilyOrAssembly => MethodAttributes.FamilyOrAssembly,
			TypeAttributes.NestedFamily => MethodAttributes.Family,
			TypeAttributes.NestedAssembly => MethodAttributes.Assembly,
			TypeAttributes.NestedFamilyAndAssembly => MethodAttributes.FamilyAndAssembly,
			_ => MethodAttributes.Private,
		};
	}

	/// <summary>
	/// Whether everybody who sees this member can also see something else that a type declares with this access.
	/// </summary>
	/// <param name="access">The access of the other member.</param>
	/// <param name="type">The type that declares the other member, or the type itself if nothing is around it.</param>
	/// <param name="context">Finds the base types.</param>
	public bool IsWithin(MethodAttributes access, TypeDefinition type, RuntimeContext? context)
	{
		return access switch
		{
			MethodAttributes.Public => true,
			MethodAttributes.FamilyOrAssembly => IsWithinAssembly(type) || IsWithinFamily(type, context)
				|| limits.Any(limit => limit.Access is MethodAttributes.FamilyOrAssembly && IsSameAssembly(limit.Type, type) && IsInFamily(limit.Type, type, context)),
			MethodAttributes.Assembly => IsWithinAssembly(type),
			MethodAttributes.Family => IsWithinFamily(type, context),
			MethodAttributes.FamilyAndAssembly => IsWithinAssembly(type) && IsWithinFamily(type, context),
			_ => limits.Any(limit => limit.Access is MethodAttributes.Private or MethodAttributes.CompilerControlled && IsInside(limit.Type, type)),
		};
	}

	private bool IsWithinAssembly(TypeDefinition type)
	{
		return limits.Any(limit => limit.Access is not (MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamilyOrAssembly) && IsSameAssembly(limit.Type, type));
	}

	private bool IsWithinFamily(TypeDefinition type, RuntimeContext? context)
	{
		return limits.Any(limit => limit.Access is not (MethodAttributes.Public or MethodAttributes.Assembly or MethodAttributes.FamilyOrAssembly) && IsInFamily(limit.Type, type, context));
	}

	private static bool IsSameAssembly(TypeDefinition left, TypeDefinition right)
	{
		return left.DeclaringModule?.Assembly == right.DeclaringModule?.Assembly;
	}

	private static bool IsInside(TypeDefinition inner, TypeDefinition outer)
	{
		for (TypeDefinition? current = inner; current is not null; current = current.DeclaringType)
		{
			if (current == outer)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a type, or one around it, is the other type or derives from it.
	/// </summary>
	private static bool IsInFamily(TypeDefinition inner, TypeDefinition type, RuntimeContext? context)
	{
		HashSet<TypeDefinition> visited = new(ReferenceEqualityComparer.Instance);
		for (TypeDefinition? outer = inner; outer is not null; outer = outer.DeclaringType)
		{
			for (TypeDefinition? current = outer; current is not null && visited.Add(current);)
			{
				if (current == type)
				{
					return true;
				}
				current = current.BaseType is { } baseType && baseType.TryResolve(context, out TypeDefinition? definition) ? definition : null;
			}
		}
		return false;
	}
}
