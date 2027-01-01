using ICSharpCode.Decompiler.TypeSystem;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes members like the messages of the compiler, such as <c>IDictionary&lt;string, object&gt;.this[string]</c>.
/// </summary>
/// <remarks>
/// The message is all that says which member is missing. Types have no namespace in it, so two different members can have the same text.
/// </remarks>
internal static class CompilerNames
{
	/// <summary>
	/// Writes a method, property, indexer or event with its type.
	/// </summary>
	/// <param name="member">The member as it is declared.</param>
	/// <param name="getArgument">Gives the name of the type argument for a type parameter, or null if the parameter keeps its name.</param>
	public static string Get(IMember member, Func<ITypeParameter, string?> getArgument)
	{
		StringBuilder text = new();
		AppendType(text, member.DeclaringTypeDefinition?.AsParameterizedType() ?? member.DeclaringType, getArgument);
		text.Append('.');
		if (member is IProperty { IsIndexer: true } indexer)
		{
			text.Append("this");
			AppendParameters(text, indexer.Parameters, '[', ']', getArgument);
			return text.ToString();
		}
		text.Append(TypeNames.Escape(member.Name));
		if (member is IMethod method)
		{
			AppendList(text, method.TypeParameters.Select(parameter => parameter.Name));
			AppendParameters(text, method.Parameters, '(', ')', getArgument);
		}
		return text.ToString();
	}

	/// <summary>
	/// Writes a type.
	/// </summary>
	public static string GetType(IType type)
	{
		return GetType(type, _ => null);
	}

	/// <summary>
	/// Writes a type with other types in the place of its type parameters.
	/// </summary>
	public static string GetType(IType type, Func<ITypeParameter, string?> getArgument)
	{
		StringBuilder text = new();
		AppendType(text, type, getArgument);
		return text.ToString();
	}

	private static void AppendParameters(StringBuilder text, IReadOnlyList<IParameter> parameters, char start, char end, Func<ITypeParameter, string?> getArgument)
	{
		text.Append(start);
		for (int i = 0; i < parameters.Count; i++)
		{
			text.Append(i == 0 ? "" : ", ");
			text.Append(parameters[i].IsParams ? "params " : "");
			text.Append(parameters[i].ReferenceKind switch
			{
				ReferenceKind.Ref => "ref ",
				ReferenceKind.Out => "out ",
				ReferenceKind.In => "in ",
				_ => "",
			});
			AppendType(text, parameters[i].Type.UnwrapByRef(), getArgument);
		}
		text.Append(end);
	}

	private static void AppendType(StringBuilder text, IType type, Func<ITypeParameter, string?> getArgument)
	{
		switch (type)
		{
			case ArrayType array:
				AppendArray(text, array, getArgument);
				break;
			case PointerType pointer:
				AppendType(text, pointer.ElementType, getArgument);
				text.Append('*');
				break;
			case TupleType tuple:
				AppendTuple(text, tuple, getArgument);
				break;
			case ByReferenceType reference:
				AppendType(text, reference.ElementType, getArgument);
				break;
			default:
				AppendNamedType(text, type, getArgument);
				break;
		}
	}

	/// <summary>
	/// The first brackets belong to the outer array: <c>int[][,]</c> is an array of <c>int[,]</c>.
	/// </summary>
	private static void AppendArray(StringBuilder text, ArrayType array, Func<ITypeParameter, string?> getArgument)
	{
		IType element = array;
		StringBuilder brackets = new();
		while (element is ArrayType inner)
		{
			brackets.Append('[').Append(inner.Dimensions == 1 ? "" : string.Join(',', Enumerable.Repeat("*", inner.Dimensions))).Append(']');
			element = inner.ElementType;
		}
		AppendType(text, element, getArgument);
		text.Append(brackets);
	}

	private static void AppendTuple(StringBuilder text, TupleType tuple, Func<ITypeParameter, string?> getArgument)
	{
		text.Append('(');
		for (int i = 0; i < tuple.ElementTypes.Length; i++)
		{
			text.Append(i == 0 ? "" : ", ");
			AppendType(text, tuple.ElementTypes[i], getArgument);
			text.Append(tuple.ElementNames[i] is { } name ? $" {name}" : "");
		}
		text.Append(')');
	}

	private static void AppendNamedType(StringBuilder text, IType type, Func<ITypeParameter, string?> getArgument)
	{
		if (type is ITypeParameter parameter && getArgument(parameter) is { } replacement)
		{
			text.Append(replacement);
			return;
		}
		if (type.IsKnownType(KnownTypeCode.NullableOfT) && type.TypeArguments.Count == 1)
		{
			AppendType(text, type.TypeArguments[0], getArgument);
			text.Append('?');
			return;
		}
		if (GetKeyword(type) is { } keyword)
		{
			text.Append(keyword);
			return;
		}
		int outerCount = 0;
		if (type.DeclaringType is { } outer && type.Kind is not TypeKind.TypeParameter)
		{
			AppendType(text, outer, getArgument);
			text.Append('.');
			outerCount = outer.TypeParameterCount;
		}
		text.Append(TypeNames.Escape(type.Name));
		// A nested type repeats the type arguments of the type around it.
		AppendList(text, type.TypeArguments.Skip(outerCount).Select(argument => GetType(argument, getArgument)));
	}

	private static void AppendList(StringBuilder text, IEnumerable<string> names)
	{
		string list = string.Join(", ", names);
		if (list.Length > 0)
		{
			text.Append('<').Append(list).Append('>');
		}
	}

	private static string? GetKeyword(IType type)
	{
		return type.Kind is TypeKind.Dynamic ? "dynamic" : KnownTypeReference.GetCSharpNameByTypeCode(type.GetDefinition()?.KnownTypeCode ?? KnownTypeCode.None);
	}
}
