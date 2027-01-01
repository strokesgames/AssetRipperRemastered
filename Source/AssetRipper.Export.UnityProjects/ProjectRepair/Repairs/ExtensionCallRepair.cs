using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Calls an extension method with its class: <c>Extensions.Open(door)</c> and not <c>door.Open()</c>.
/// </summary>
/// <remarks>
/// <para>
/// Another class of the editor's libraries can have an extension method with the same name. The compiled code is the same in both forms.
/// </para>
/// <para>
/// A type of the editor can also have a method of its own with that name, which it did not have when the game was built, such as
/// <c>Queue&lt;T&gt;.TryDequeue</c>. C# then calls that one and says nothing. Only the comparison of the methods notices it.
/// </para>
/// </remarks>
internal sealed class ExtensionCallRepair : IScriptRepair
{
	public string Name => "ExtensionCall";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is CompilerMessage.NoError or "CS0121" or "CS1061" or "CS1501" or "CS1929";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath().OfType<InvocationExpression>().FirstOrDefault() is not { } call || GetMethod(call) is not { } method)
		{
			return null;
		}
		if (place.Message.Code is CompilerMessage.NoError && !IsHiddenInEditor(call, method, place.Context))
		{
			return null;
		}
		if (place.Message.Code is "CS0121" && CompilerText.GetNames(place.Message.Text) is { Count: > 0 } names
			&& names.All(name => IsMethodOf(name, method.DeclaringType)))
		{
			// The class has several methods that fit, so its name does not help.
			return null;
		}
		AstNode around = (AstNode?)RepairNodes.GetDeclaration(call) ?? call;
		foreach (InvocationExpression other in around.DescendantsAndSelf.OfType<InvocationExpression>().Where(node => method.Equals(GetMethod(node))).ToList())
		{
			CallWithClass(other, method);
		}
		return new RepairChange(RepairEffect.SameCode, $"The extension method {method.Name} is called with its class {method.DeclaringType.Name}.", RepairNodes.GetEntities(call));
	}

	/// <summary>
	/// Whether the type in front of the dot has a method of its own with the same name in the editor. C# prefers that one.
	/// </summary>
	private static bool IsHiddenInEditor(InvocationExpression call, IMethod method, IRepairContext context)
	{
		IType self = ((MemberReferenceExpression)call.Target).Target.GetResolveResult().Type;
		// The base types are the ones of the game, and only some of them are in the editor. The methods include the inherited ones.
		return (self.Kind is TypeKind.Interface ? self.GetAllBaseTypes() : self.GetNonInterfaceBaseTypes())
			.Select(type => type.GetDefinition() is { } definition ? context.FindEditorType(definition.FullTypeName) : null)
			.OfType<ITypeDefinition>()
			.Any(type => type.GetMethods(own => !own.IsStatic && own.Accessibility is Accessibility.Public && string.Equals(own.Name, method.Name, StringComparison.Ordinal)).Any());
	}

	/// <summary>
	/// Whether a method in a message, such as <c>Extensions.Open(Door, int)</c>, belongs to a class. Some compilers also write the namespace.
	/// </summary>
	private static bool IsMethodOf(string name, IType type)
	{
		string path = name.Split('(')[0];
		return CompilerText.IsSameType(path[..Math.Max(path.LastIndexOf('.'), 0)], CompilerNames.GetType(type));
	}

	/// <summary>
	/// The extension method that a call uses in the short form, or null.
	/// </summary>
	private static IMethod? GetMethod(InvocationExpression call)
	{
		// The object in front of "?." is only evaluated once, so it cannot simply become an argument.
		return call.Target is MemberReferenceExpression { Target: not (TypeReferenceExpression or BaseReferenceExpression or UnaryOperatorExpression { Operator: UnaryOperatorType.NullConditional }) }
			&& call.GetSymbol() is IMethod { IsExtensionMethod: true, IsStatic: true, Parameters.Count: > 0 } method
			&& TypeNames.CanName(method.DeclaringType)
			? method
			: null;
	}

	private static void CallWithClass(InvocationExpression call, IMethod method)
	{
		MemberReferenceExpression target = (MemberReferenceExpression)call.Target;
		Expression self = target.Target;
		self.Remove();
		target.Target = new TypeReferenceExpression(TypeNames.Create(method.DeclaringType));
		Expression argument = method.Parameters[0].ReferenceKind switch
		{
			ReferenceKind.Ref => new DirectionExpression(FieldDirection.Ref, self),
			_ => self,
		};
		call.Arguments.InsertBefore(call.Arguments.FirstOrNull(), argument);
	}
}
