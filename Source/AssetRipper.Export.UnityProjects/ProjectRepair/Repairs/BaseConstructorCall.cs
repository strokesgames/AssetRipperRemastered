using ICSharpCode.Decompiler.CSharp.Resolver;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes the call of a constructor of the base type with default values.
/// </summary>
/// <remarks>
/// The machine code often has the code of the base constructor inside of the derived one. The recovered body then stores the fields of the
/// base type itself, and nothing in it says that there was a call. C# still wants one.
/// </remarks>
internal static class BaseConstructorCall
{
	/// <summary>
	/// Whether the constructors of a type have to say which constructor of the base type they call.
	/// </summary>
	public static bool IsNeeded(ITypeDefinition type)
	{
		return type.Kind is TypeKind.Class && GetConstructors(type) is { Count: > 0 } constructors && constructors.All(constructor => constructor.Parameters.Count > 0);
	}

	/// <summary>
	/// Writes the call.
	/// </summary>
	/// <param name="type">The derived type.</param>
	/// <param name="own">The constructor that gets the call, or null if the type has none.</param>
	/// <param name="context">What is known about the game.</param>
	/// <param name="onlyPlain">Whether the call has to be one that can do no harm, because the body has the code of the game.</param>
	/// <returns>The call, or null if there is no constructor for it.</returns>
	public static ConstructorInitializer? Create(ITypeDefinition type, IMethod? own, IRepairContext context, bool onlyPlain)
	{
		HashSet<string> known = [.. own?.Parameters.Select(parameter => parameter.Type.ReflectionName) ?? []];
		IMethod? target = GetConstructors(type)
			.Where(constructor => constructor.Parameters.All(parameter => parameter.ReferenceKind is ReferenceKind.None && TypeNames.CanName(parameter.Type)))
			.Select(constructor => (Method: constructor, IsPlain: context.IsPlainConstructor(constructor)))
			.Where(constructor => constructor.IsPlain || !onlyPlain)
			// The parameters of the derived constructor are often handed on, so they are a hint which constructor the game calls.
			.OrderByDescending(constructor => constructor.IsPlain)
			.ThenByDescending(constructor => constructor.Method.Parameters.All(parameter => known.Contains(parameter.Type.ReflectionName)))
			.ThenBy(constructor => constructor.Method.Parameters.Count)
			.Select(constructor => constructor.Method)
			.FirstOrDefault();
		return target is null
			? null
			: new ConstructorInitializer(ConstructorInitializerType.Base, target.Parameters.Select(parameter => new DefaultValueExpression(TypeNames.Create(parameter.Type))));
	}

	/// <summary>
	/// The constructors of the base type that the type may call.
	/// </summary>
	private static List<IMethod> GetConstructors(ITypeDefinition type)
	{
		if (type.DirectBaseTypes.FirstOrDefault(baseType => baseType.Kind is TypeKind.Class) is not { } parent || type.ParentModule is null)
		{
			return [];
		}
		MemberLookup lookup = new(type, type.ParentModule);
		return [.. parent.GetConstructors(constructor => !constructor.IsStatic && lookup.IsAccessible(constructor, true))];
	}
}
