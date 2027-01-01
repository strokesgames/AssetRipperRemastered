using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Calls a constructor of the base type with default values, where C# wants such a call and the recovered code has none.
/// </summary>
/// <remarks>
/// If the constructor has its code, the call may only store values: they come first, and the code of the constructor stores the right ones
/// after them. If there is no code, nothing can be lost.
/// </remarks>
internal sealed class BaseConstructorRepair : IScriptRepair
{
	public string Name => "BaseConstructor";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS1729" or "CS7036";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetType(path[0]) is not { } type || type.Definition.Kind is not TypeKind.Class)
		{
			return null;
		}
		// The error is in the name of the constructor or of the type, not in a call somewhere in its code.
		return RepairNodes.GetDeclaration(path[0]) switch
		{
			ConstructorDeclaration { Initializer: null } constructor when !constructor.HasModifier(Modifiers.Static) && place.IsStartOf(constructor.NameToken) => AddCall(place, constructor, type.Definition),
			TypeDeclaration declaration when place.IsStartOf(declaration.NameToken) => AddConstructor(place, declaration, type.Definition),
			_ => null,
		};
	}

	private static RepairChange? AddCall(RepairPlace place, ConstructorDeclaration constructor, ITypeDefinition type)
	{
		IMethod? method = constructor.GetSymbol() as IMethod;
		bool hasCode = method is not null && !EmptiedBody.Is(constructor.Body) && place.Context.HasCode(method);
		if (BaseConstructorCall.Create(type, method, place.Context, hasCode) is not { } call)
		{
			return null;
		}
		constructor.Initializer = call;
		return new RepairChange(RepairEffect.CallsBaseConstructor, "The constructor calls one of its base type with default values, because C# wants a call.", RepairNodes.GetEntities(constructor));
	}

	/// <summary>
	/// The type has no constructor in its source: the linker removed it, or it is so empty that the decompiler does not write it.
	/// </summary>
	private static RepairChange? AddConstructor(RepairPlace place, TypeDeclaration declaration, ITypeDefinition type)
	{
		if (declaration.Members.Any(member => member is ConstructorDeclaration && !member.HasModifier(Modifiers.Static)))
		{
			return null;
		}
		IMethod? own = type.Methods.FirstOrDefault(method => method is { IsConstructor: true, IsStatic: false });
		if (own is { Parameters.Count: > 0 } || BaseConstructorCall.Create(type, own, place.Context, own is not null && place.Context.HasCode(own)) is not { } call)
		{
			return null;
		}
		ConstructorDeclaration constructor = new();
		constructor.Name = declaration.Name;
		constructor.Modifiers = own is not null
			? TypeSystemAstBuilder.ModifierFromAccessibility(own.Accessibility, true)
			: type.IsAbstract ? Modifiers.Protected : Modifiers.Public;
		constructor.Initializer = call;
		constructor.Body = new BlockStatement();
		declaration.Members.Add(constructor);
		if (own is null)
		{
			return new RepairChange(RepairEffect.AddsMember, "The type gets a constructor that calls one of its base type with default values. The game has none, because nothing creates such an object.", [type]);
		}
		constructor.AddAnnotation(new MemberResolveResult(null, own));
		return new RepairChange(RepairEffect.CallsBaseConstructor, "The constructor calls one of its base type with default values, because C# wants a call.", [own]);
	}
}
