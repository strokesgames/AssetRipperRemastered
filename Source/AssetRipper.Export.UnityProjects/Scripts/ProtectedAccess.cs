using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Decides whether the C# compiler rejects an access to a protected instance member with error CS1540,
/// and which class a cast of the receiver to makes it compile.
/// </summary>
/// <remarks>
/// C# only lets code in a class access a protected instance member of a base class through a reference whose type is
/// that class or derives from it. IL has no such rule. The IL post-processor of Netcode for GameObjects adds a static
/// <c>__rpc_handler_*</c> method to each <c>NetworkBehaviour</c> class for every RPC it declares, and that method sets
/// the protected field <c>NetworkBehaviour.__rpc_exec_stage</c> through its <c>NetworkBehaviour target</c> parameter.
/// <para>
/// The rules are the compiler's: the member is looked up from its original declaration, because the compiler ignores
/// overrides when it looks up a member; a <c>protected internal</c> member is only checked when the assembly cannot see
/// its internals; a <c>private protected</c> member only when it can. The access fails when some class around the code
/// derives from the class that declares the member, but the receiver's type does not derive from any such class.
/// </para>
/// <para>
/// A cast is only offered to a class around the code whose base classes include the receiver's type, so the cast is a
/// downcast that compiles, and only when no class between the two declares a member with the same name, so the access
/// still binds to the same member.
/// </para>
/// </remarks>
internal sealed class ProtectedAccess
{
	private const int MaxDepth = 256;

	private readonly IModule compiledModule;
	private readonly FriendAssemblies friends;

	/// <param name="compiledModule">The assembly the access is compiled into.</param>
	/// <param name="friends">Decides which assemblies can see the internals of others.</param>
	public ProtectedAccess(IModule compiledModule, FriendAssemblies friends)
	{
		this.compiledModule = compiledModule;
		this.friends = friends;
	}

	/// <summary>
	/// The class to cast the receiver of an access to so that the compiler accepts it.
	/// </summary>
	/// <param name="within">The innermost class whose code contains the access.</param>
	/// <param name="member">The field, property, method or event accessed.</param>
	/// <param name="reads">Whether the access reads the member. For a property, this uses its getter.</param>
	/// <param name="writes">Whether the access writes the member. For a property, this uses its setter.</param>
	/// <param name="receiverType">The static type of the receiver.</param>
	/// <returns>
	/// Null when the access compiles as it is, or when no cast to a class around the code makes it compile without changing the member it binds to.
	/// </returns>
	public ITypeDefinition? GetCastTarget(ITypeDefinition within, IMember member, bool reads, bool writes, IType receiverType)
	{
		IMember declaration = GetDeclaration(member);
		if (declaration.IsStatic
			|| declaration.DeclaringTypeDefinition is not { } declaringType
			|| receiverType.Kind is not TypeKind.Class
			|| receiverType.GetDefinition() is not { } receiver)
		{
			return null;
		}

		bool rejected = false;
		foreach (IMember checkedMember in GetCheckedMembers(declaration, reads, writes))
		{
			if (IsRejected(within, checkedMember, declaringType, receiver))
			{
				rejected = true;
				break;
			}
		}
		if (!rejected)
		{
			return null;
		}

		for (ITypeDefinition? current = within; current is not null; current = current.DeclaringTypeDefinition)
		{
			if (current.IsDerivedFrom(declaringType) && IsStrictBaseClass(receiverType, current))
			{
				return BindsToSameMember(current, receiver, declaration) ? current : null;
			}
		}
		return null;
	}

	/// <summary>
	/// The declaration the compiler finds when it looks the member up: the member itself, or the original virtual member it overrides.
	/// </summary>
	private static IMember GetDeclaration(IMember member)
	{
		IMember current = member.MemberDefinition;
		for (int depth = 0; depth < MaxDepth && current.IsOverride && InheritanceHelper.GetBaseMember(current) is { } overridden; depth++)
		{
			current = overridden.MemberDefinition;
		}
		return current;
	}

	/// <summary>
	/// The members whose accessibility the compiler checks: the accessors a property access uses, or the member itself.
	/// </summary>
	private static IEnumerable<IMember> GetCheckedMembers(IMember declaration, bool reads, bool writes)
	{
		if (declaration is not IProperty property)
		{
			yield return declaration;
			yield break;
		}
		if (reads && property.Getter is { } getter)
		{
			yield return getter;
		}
		if (writes && property.Setter is { } setter)
		{
			yield return setter;
		}
	}

	/// <summary>
	/// Whether the compiler rejects the access because of the type of its receiver.
	/// </summary>
	private bool IsRejected(ITypeDefinition within, IMember member, ITypeDefinition declaringType, ITypeDefinition receiver)
	{
		if (!IsCheckedThroughReceiver(member))
		{
			return false;
		}
		bool rejected = false;
		for (ITypeDefinition? current = within; current is not null; current = current.DeclaringTypeDefinition)
		{
			if (current.IsDerivedFrom(declaringType))
			{
				if (receiver.IsDerivedFrom(current))
				{
					return false;
				}
				rejected = true;
			}
		}
		return rejected;
	}

	/// <summary>
	/// Whether access to the member depends on the type of the receiver, which is the protected part of its accessibility.
	/// </summary>
	private bool IsCheckedThroughReceiver(IMember member)
	{
		if (member.ParentModule is not { } declaringModule)
		{
			return false;
		}
		return member.Accessibility switch
		{
			Accessibility.Protected => true,
			Accessibility.ProtectedOrInternal => !friends.HasInternalAccess(compiledModule, declaringModule),
			// Without internal access, the member is not accessible at all, and a cast does not help.
			Accessibility.ProtectedAndInternal => friends.HasInternalAccess(compiledModule, declaringModule),
			_ => false,
		};
	}

	/// <summary>
	/// Whether the type is a base class of the class, so a cast from it to the class is a downcast.
	/// </summary>
	public static bool IsStrictBaseClass(IType type, ITypeDefinition derived)
	{
		IType self = derived.AsParameterizedType();
		return type.Kind is TypeKind.Class
			&& !type.Equals(self)
			&& self.GetNonInterfaceBaseTypes().Any(baseType => baseType.Equals(type));
	}

	/// <summary>
	/// Whether looking the member's name up on the cast target finds the same member as on the receiver's type.
	/// </summary>
	/// <remarks>
	/// Any member with the same name declared between the two classes could hide the member or join its overloads,
	/// so the access is then left alone. An override of the member does not count, because lookup ignores overrides.
	/// </remarks>
	private static bool BindsToSameMember(ITypeDefinition target, ITypeDefinition receiver, IMember declaration)
	{
		bool indexer = declaration is IProperty { IsIndexer: true };
		ITypeDefinition? current = target;
		for (int depth = 0; current is not null && !current.Equals(receiver); depth++)
		{
			if (depth >= MaxDepth)
			{
				return false;
			}
			foreach (IMember other in current.Members)
			{
				bool sameName = indexer
					? other is IProperty { IsIndexer: true }
					: string.Equals(other.Name, declaration.Name, StringComparison.Ordinal);
				if (sameName && !(other.IsOverride && GetDeclaration(other).Equals(declaration)))
				{
					return false;
				}
			}
			if (!indexer && current.NestedTypes.Any(nested => string.Equals(nested.Name, declaration.Name, StringComparison.Ordinal)))
			{
				return false;
			}
			current = current.DirectBaseTypes.FirstOrDefault(baseType => baseType.Kind is TypeKind.Class)?.GetDefinition();
		}
		return current is not null;
	}
}
