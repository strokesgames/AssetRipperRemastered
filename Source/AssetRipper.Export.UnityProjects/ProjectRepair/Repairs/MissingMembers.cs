using ICSharpCode.Decompiler.CSharp.Resolver;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Finds the member of a base type or interface that a type does not have, and what it has in its place.
/// </summary>
internal static class MissingMembers
{
	private static readonly string[] AccessorEndings = [".get", ".set", ".add", ".remove"];

	/// <summary>
	/// Finds the member that a message of the compiler names.
	/// </summary>
	/// <param name="type">The type that does not have the member.</param>
	/// <param name="name">The member as the compiler writes it.</param>
	/// <param name="isClass">Whether it is an abstract member of a base class and not one of an interface.</param>
	/// <param name="context">What is known about the editor.</param>
	/// <returns>The member, or null if it is not known or not certain.</returns>
	public static BaseMember? Find(ITypeDefinition type, string name, bool isClass, IRepairContext context)
	{
		string? ending = AccessorEndings.FirstOrDefault(end => name.EndsWith(end, StringComparison.Ordinal));
		string wanted = ending is null ? name : name[..^ending.Length];
		List<BaseMember> members = [];
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (BaseMember member in GetMembers(type, isClass, context))
		{
			if (string.Equals(member.Name, wanted, StringComparison.Ordinal))
			{
				return member;
			}
			if (names.Add(member.Name))
			{
				members.Add(member);
			}
		}
		// The compiler may write a type in another way, for example with its namespace.
		string shortName = GetShortName(wanted);
		return members.Where(member => string.Equals(GetShortName(member.Name), shortName, StringComparison.Ordinal) || shortName.EndsWith($".{GetShortName(member.Name)}", StringComparison.Ordinal)).ToList() is [{ } only] ? only : null;
	}

	/// <summary>
	/// The members of the base types or interfaces of a type. Those of the class library and of Unity are the ones of the editor.
	/// </summary>
	private static IEnumerable<BaseMember> GetMembers(ITypeDefinition type, bool isClass, IRepairContext context)
	{
		IType[] baseTypes = [.. type.GetAllBaseTypes().Where(baseType => baseType.GetDefinition() is { } definition && !definition.Equals(type))];
		BaseMember[] inGame = [.. baseTypes.SelectMany(baseType => GetMembers(baseType, TypeWriter.Plain.ForMembersOf(baseType), isClass))];
		HashSet<string> names = inGame.Select(member => member.Name).ToHashSet(StringComparer.Ordinal);
		foreach (IType baseType in baseTypes)
		{
			if (context.FindEditorType(baseType.GetDefinition()!.FullTypeName) is not { } editorType)
			{
				continue;
			}
			// The linker removes members and also base types.
			TypeWriter types = TypeWriter.Plain.ForMembersOf(baseType);
			foreach (IType part in editorType.GetAllBaseTypes().Where(part => part.GetDefinition() is not null))
			{
				foreach (BaseMember member in GetMembers(part, Equals(part.GetDefinition(), editorType) ? types : types.ForMembersOf(part), isClass))
				{
					yield return names.Contains(member.Name) ? member : member with { IsInGame = false };
				}
			}
		}
		foreach (BaseMember member in inGame)
		{
			yield return member;
		}
	}

	private static IEnumerable<BaseMember> GetMembers(IType type, TypeWriter types, bool isClass)
	{
		return GetMembers(type.GetDefinition()!, isClass).Select(member => new BaseMember(member, types, true));
	}

	private static IEnumerable<IMember> GetMembers(ITypeDefinition type, bool isClass)
	{
		return type.Kind is TypeKind.Interface == isClass ? [] : type.Members.Where(member => member is not IField && (isClass ? member.IsAbstract : !member.IsStatic));
	}

	/// <summary>
	/// The name with the number of parameters, but without their types.
	/// </summary>
	private static string GetShortName(string name)
	{
		int depth = 0;
		int start = name.Length;
		int count = 0;
		for (int i = name.Length - 1; i >= 0; i--)
		{
			char letter = name[i];
			if (letter is ')' or ']' or '>')
			{
				depth++;
			}
			else if (letter is '(' or '[' or '<')
			{
				depth--;
				if (depth == 0)
				{
					start = i;
				}
			}
			else if (depth == 1 && letter is ',')
			{
				count++;
			}
			else if (depth == 0 && letter is '.')
			{
				bool isEmpty = start >= name.Length - 2;
				return $"{name[..start]}/{(isEmpty ? 0 : count + 1)}";
			}
		}
		return name;
	}

	/// <summary>
	/// Finds the method of a type that does what a method of an interface asks for.
	/// </summary>
	/// <remarks>
	/// The metadata can say that a method with another name belongs to the interface, which C# cannot say. A method with the right name
	/// does not count for C# if it is not public or returns another type.
	/// </remarks>
	/// <param name="type">The type.</param>
	/// <param name="wanted">The member of the interface.</param>
	/// <param name="method">The member itself or one of its accessors.</param>
	/// <returns>The method or accessor, or null if there is none that code of the type can call by its name.</returns>
	public static IMethod? FindImplementation(ITypeDefinition type, BaseMember wanted, IMethod method)
	{
		MemberLookup lookup = new(type, type.ParentModule);
		string owner = wanted.Types.GetName(method.DeclaringTypeDefinition!.AsParameterizedType());
		return GetOwnMethods(type).FirstOrDefault(own => own.ExplicitlyImplementedInterfaceMembers.Any(other => string.Equals(other.Name, method.Name, StringComparison.Ordinal)
				&& string.Equals(CompilerNames.GetType(other.DeclaringType), owner, StringComparison.Ordinal))
				&& wanted.HasSameParameters(method, own))
			?? type.GetNonInterfaceBaseTypes().Reverse().SelectMany(GetOwnMethods).FirstOrDefault(own => string.Equals(own.Name, method.Name, StringComparison.Ordinal)
				&& wanted.HasSameParameters(method, own)
				&& lookup.IsAccessible(own, true));

		static IEnumerable<IMethod> GetOwnMethods(IType type)
		{
			return type.GetMethods(null, GetMemberOptions.IgnoreInheritedMembers).Concat(type.GetAccessors(null, GetMemberOptions.IgnoreInheritedMembers))
				.Where(method => !method.IsStatic && !method.IsConstructor && !(method.AccessorOwner ?? method).IsExplicitInterfaceImplementation);
		}
	}
}
