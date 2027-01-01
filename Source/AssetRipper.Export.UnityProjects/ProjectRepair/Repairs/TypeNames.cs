using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes types with their full names, such as <c>global::UnityEngine.Vector3</c>, which mean the same everywhere.
/// </summary>
/// <remarks>
/// A game can have names that C# does not allow. The export writes <c>Door_002EHandle</c> for <c>Door.Handle</c>, and so does this class.
/// </remarks>
internal static class TypeNames
{
	/// <summary>
	/// What the names of the types that the compiler makes for <c>new { ... }</c> begin with.
	/// </summary>
	private const string AnonymousTypePrefix = "<>f__AnonymousType";

	/// <summary>
	/// Writes a type. Like all others in the syntax tree, the name knows what it means, for a repair that comes later.
	/// </summary>
	public static AstType Create(IType type)
	{
		TypeSystemAstBuilder builder = new();
		builder.AlwaysUseGlobal = true;
		builder.AddResolveResultAnnotations = true;
		return Escape(builder.ConvertType(type));
	}

	/// <summary>
	/// Writes a type without <c>global::</c>, for the lines at the beginning of a file.
	/// </summary>
	public static AstType CreateForAlias(IType type)
	{
		return Escape(new TypeSystemAstBuilder().ConvertType(type));
	}

	/// <summary>
	/// Writes a type of the namespace <c>System</c> that the game may not have.
	/// </summary>
	public static AstType CreateSystemType(string name)
	{
		MemberType @namespace = new(new SimpleType("global"), nameof(System));
		@namespace.IsDoubleColon = true;
		return new MemberType(@namespace, name);
	}

	/// <summary>
	/// Replaces the letters in all names that C# does not allow, like the export.
	/// </summary>
	public static T Escape<T>(T node) where T : AstNode
	{
		// The transform does not look at the context.
		new EscapeInvalidIdentifiers().Run(node, null!);
		return node;
	}

	/// <summary>
	/// Replaces the letters in a name that C# does not allow, like the export.
	/// </summary>
	public static string Escape(string name)
	{
		return name.Length == 0 ? name : Escape(Identifier.Create(name)).Name;
	}

	/// <summary>
	/// Whether code can name a type and everything in it. It cannot name an anonymous type or one that nobody knows.
	/// </summary>
	public static bool CanName(IType type)
	{
		return Find(type, IsNameless) is null;
	}

	/// <summary>
	/// Whether two types are the same for the code that runs. One can come from the game and the other from the editor.
	/// </summary>
	public static bool AreSame(IType first, IType second)
	{
		return string.Equals(first.ReflectionName, second.ReflectionName, StringComparison.Ordinal);
	}

	/// <summary>
	/// Whether a type is an anonymous type or made of one.
	/// </summary>
	public static bool HasAnonymousType(IType type)
	{
		return Find(type, IsAnonymousType) is not null;
	}

	/// <summary>
	/// Whether a value of the type is an object or null, so that a cast to another such type leaves the value as it is.
	/// </summary>
	public static bool IsObject(IType type)
	{
		return type.IsReferenceType is true && type.Kind is not (TypeKind.Null or TypeKind.Unknown or TypeKind.None);
	}

	private static bool IsNameless(IType type)
	{
		return type.Kind is TypeKind.Unknown or TypeKind.None or TypeKind.Null or TypeKind.Other or TypeKind.UnboundTypeArgument
			|| IsAnonymousType(type);
	}

	private static bool IsAnonymousType(IType type)
	{
		return type.GetDefinition() is { } definition && definition.Name.StartsWith(AnonymousTypePrefix, StringComparison.Ordinal);
	}

	private static IType? Find(IType type, Func<IType, bool> condition)
	{
		Finder finder = new(condition);
		type.AcceptVisitor(finder);
		return finder.Found;
	}

	private sealed class Finder(Func<IType, bool> condition) : TypeVisitor
	{
		public IType? Found { get; private set; }

		public override IType VisitTypeDefinition(ITypeDefinition type)
		{
			Look(type);
			return base.VisitTypeDefinition(type);
		}

		public override IType VisitOtherType(IType type)
		{
			Look(type);
			return base.VisitOtherType(type);
		}

		private void Look(IType type)
		{
			if (condition(type))
			{
				Found ??= type;
			}
		}
	}
}
