using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Tells the members that C# source can name from the ones that only compilers name.
/// </summary>
internal static class SourceNames
{
	/// <summary>
	/// Whether source code could name a field.
	/// </summary>
	public static bool CanName(FieldDefinition field)
	{
		return !IsGenerated(field.Name) && GetGeneratedType(field.DeclaringType) is null;
	}

	/// <summary>
	/// Whether source code could call a method by its name, or with <c>new</c> or <c>base</c> for a constructor.
	/// </summary>
	/// <remarks>
	/// A dot in the name means an explicit implementation of an interface member, which can only be called through the interface. A
	/// finalizer can only be declared.
	/// </remarks>
	public static bool CanName(MethodDefinition method)
	{
		if (IsGenerated(method.Name) || GetGeneratedType(method.DeclaringType) is not null)
		{
			return false;
		}
		if (method.IsConstructor)
		{
			return !method.IsStatic;
		}
		bool isFinalizer = method.Name == "Finalize" && method.IsVirtual && method.Signature!.ParameterTypes.Count == 0;
		return !isFinalizer && !method.Name!.Value.Contains('.');
	}

	/// <summary>
	/// The outermost type, among a type and the ones around it, whose name a compiler made. Null if there is none.
	/// </summary>
	public static TypeDefinition? GetGeneratedType(TypeDefinition? type)
	{
		TypeDefinition? result = null;
		for (; type is not null; type = type.DeclaringType)
		{
			if (IsGenerated(type.Name))
			{
				result = type;
			}
		}
		return result;
	}

	/// <summary>
	/// Whether a type has the name that C# compilers give to a class for the variables of lambda expressions.
	/// </summary>
	public static bool IsClosure(ITypeDescriptor type)
	{
		return type.Name?.StartsWith("<>c__DisplayClass", StringComparison.Ordinal) is true;
	}

	/// <summary>
	/// Whether a class holds the variables of lambda expressions in the source of a method.
	/// </summary>
	/// <remarks>
	/// The name of the class has a number for the method, but the names of its own methods have the name of the method.
	/// </remarks>
	public static bool IsClosureOf(MethodDefinition method, TypeDefinition? type)
	{
		return type is not null
			&& IsClosure(type)
			&& IsMarked(type)
			&& type.DeclaringType is { } home
			&& home == GetSourceType(method.DeclaringType)
			&& GetSourceName(method) is { } name
			&& type.Methods.Any(m => IsLambdaName(m.Name, name));
	}

	/// <summary>
	/// The name of the field with the only object of a class for lambda expressions without variables. The names of the fields for their
	/// delegates begin with it.
	/// </summary>
	public const string LambdaObject = "<>9";

	/// <summary>
	/// Whether a type has the name that C# compilers give to a class for lambda expressions without variables: <c>&lt;&gt;c</c>, or with a
	/// number behind it if they are in a generic method.
	/// </summary>
	public static bool IsLambdaHolder(ITypeDescriptor type)
	{
		return type.Name is { } name && name.StartsWith("<>c", StringComparison.Ordinal)
			&& (name.Length == 3 || (name.StartsWith("<>c__", StringComparison.Ordinal) && name.Length > 5 && char.IsAsciiDigit(name[5])));
	}

	/// <summary>
	/// Whether a class holds the lambda expressions without variables in the source of a method.
	/// </summary>
	public static bool IsLambdaHolderOf(MethodDefinition method, TypeDefinition? type)
	{
		return type is not null
			&& IsLambdaHolder(type)
			&& IsMarked(type)
			&& type.DeclaringType is { } home
			&& home == GetSourceType(method.DeclaringType)
			&& GetSourceName(method) is { } name
			&& type.Methods.Any(m => IsLambdaName(m.Name, name));
	}

	/// <summary>
	/// Whether the names of a field and a method say that the field is for the delegate of the method: <c>&lt;&gt;9__1_0</c> and
	/// <c>&lt;Run&gt;b__1_0</c>.
	/// </summary>
	public static bool IsCacheFor(string? field, string? lambda)
	{
		const string Prefix = LambdaObject + "__";
		return field?.StartsWith(Prefix, StringComparison.Ordinal) is true
			&& lambda?.LastIndexOf(">b__", StringComparison.Ordinal) is > 0 and int end
			&& field.AsSpan(Prefix.Length).SequenceEqual(lambda.AsSpan(end + 4));
	}

	/// <summary>
	/// Whether a type has the name that C# compilers give to the class for the states of an iterator or an async method.
	/// </summary>
	public static bool IsStateMachine(ITypeDescriptor type)
	{
		// The name of a generic instance ends with its arguments.
		string? name = type switch
		{
			TypeSpecification { Signature: { } signature } => signature.GetUnderlyingTypeDefOrRef()?.Name,
			TypeSignature signature => signature.GetUnderlyingTypeDefOrRef()?.Name,
			_ => type.Name,
		};
		return name?.StartsWith('<') is true && name.LastIndexOf('>') is > 1 and int end && name.AsSpan(end + 1).StartsWith("d", StringComparison.Ordinal);
	}

	/// <summary>
	/// The methods whose source is an iterator with its states in a class. There is one, unless overloads have the same name.
	/// </summary>
	public static IEnumerable<MethodDefinition> FindIterators(TypeDefinition type)
	{
		return IsStateMachine(type) && type.DeclaringType is { } home ? home.Methods.Where(m => IsIteratorOf(m, type)) : [];
	}

	/// <summary>
	/// Whether a class holds the states of a method whose source is an iterator.
	/// </summary>
	/// <remarks>
	/// The compiler puts such a class next to the method and names it after the method, with <c>-</c> for the dots of an explicit
	/// implementation. All that is left of the method itself is that it creates the object and fills in its arguments.
	/// </remarks>
	public static bool IsIteratorOf(MethodDefinition method, TypeDefinition? type)
	{
		return type is not null
			&& IsStateMachine(type)
			&& IsMarked(type)
			&& type.Interfaces.Any(i => i.Interface?.FullName == "System.Collections.IEnumerator")
			&& type.DeclaringType == method.DeclaringType
			&& method.Name?.Value is { } name
			&& type.Name!.Value.StartsWith($"<{name.Replace('.', '-')}>d", StringComparison.Ordinal);
	}

	/// <summary>
	/// Whether a method is a lambda expression in the source of another one.
	/// </summary>
	public static bool IsLambdaOf(MethodDefinition method, MethodDefinition lambda)
	{
		return lambda.DeclaringType is { } type
			&& GetSourceName(method) is { } name
			&& IsLambdaName(lambda.Name, name)
			&& (IsClosureOf(method, type) || IsLambdaHolderOf(method, type) || (IsMarked(lambda) && type == GetSourceType(method.DeclaringType)));
	}

	/// <summary>
	/// The type whose source has the code of a type that a compiler made, or the type itself.
	/// </summary>
	private static TypeDefinition? GetSourceType(TypeDefinition? type)
	{
		return GetGeneratedType(type) is { } generated ? generated.DeclaringType : type;
	}

	/// <summary>
	/// The name of the method whose source has the code of a method, which can be a lambda expression or a part of an iterator.
	/// </summary>
	private static string? GetSourceName(MethodDefinition method)
	{
		string? name = method.Name;
		string? made = name?.StartsWith('<') is true ? name : GetGeneratedType(method.DeclaringType)?.Name?.Value;
		if (made is null)
		{
			return name;
		}
		int end = made.LastIndexOf('>');
		return made.StartsWith('<') && end > 1 ? made[1..end] : null;
	}

	private static bool IsLambdaName(string? name, string source)
	{
		return name?.StartsWith($"<{source}>b__", StringComparison.Ordinal) is true;
	}

	private static bool IsMarked(IHasCustomAttribute member)
	{
		return member.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "CompilerGeneratedAttribute");
	}

	/// <summary>
	/// Whether a compiler made a name. It uses characters that no identifier can have, so that nothing in the source has the same name.
	/// </summary>
	private static bool IsGenerated(string? name)
	{
		return string.IsNullOrEmpty(name) || name.StartsWith('<') || name.Contains('$');
	}
}
