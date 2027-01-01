using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Creates an object of a type parameter with <c>Activator.CreateInstance&lt;T&gt;()</c>, where C# only allows <c>new T</c> with a constraint.
/// </summary>
/// <remarks>
/// It is what the compiler makes of <c>new T()</c> anyway. The export does the same, except for objects that get values at the same time:
/// <c>T item = new T { Key = key };</c>. A constraint would change the type, and all types that use it.
/// </remarks>
internal sealed class CreateInstanceRepair : IScriptRepair
{
	public string Name => "CreateInstance";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0304";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath().OfType<ObjectCreateExpression>().FirstOrDefault() is not { Arguments.Count: 0 } creation || creation.Type.GetResolveResult().Type is not ITypeParameter type)
		{
			return null;
		}
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(creation);
		if (creation.Initializer is { } initializer && !StoreValues(creation, initializer))
		{
			return null;
		}
		MemberReferenceExpression method = new(new TypeReferenceExpression(TypeNames.CreateSystemType(nameof(Activator))), "CreateInstance", creation.Type.Detach());
		creation.ReplaceWith(new InvocationExpression(method));
		return new RepairChange(RepairEffect.SameCode, $"An object of the type parameter {type.Name} is created with Activator.CreateInstance.", entities);
	}

	/// <summary>
	/// Stores the values of a new object in statements of their own, one after the other as before.
	/// </summary>
	/// <returns>Whether that is possible. If not, nothing was changed.</returns>
	private static bool StoreValues(ObjectCreateExpression creation, ArrayInitializerExpression initializer)
	{
		if (!initializer.Elements.All(element => element is NamedExpression { Expression: not ArrayInitializerExpression }))
		{
			return false;
		}
		string name;
		BlockStatement block;
		Statement next;
		switch (creation.Parent)
		{
			case VariableInitializer { Parent: VariableDeclarationStatement { Variables.Count: 1, Parent: BlockStatement parent } declaration } variable:
				name = variable.Name;
				block = parent;
				next = declaration;
				break;
			case ReturnStatement { Parent: BlockStatement parent } statement:
				name = FindFreeName(statement);
				block = parent;
				next = new VariableDeclarationStatement((AstType)creation.Type.Clone(), name);
				block.Statements.InsertBefore(statement, next);
				creation.ReplaceWith(new IdentifierExpression(name));
				((VariableDeclarationStatement)next).Variables.First().Initializer = creation;
				break;
			default:
				return false;
		}
		foreach (NamedExpression element in initializer.Elements.Cast<NamedExpression>().ToList())
		{
			MemberReferenceExpression member = new(new IdentifierExpression(name), element.Name);
			ExpressionStatement assignment = new(new AssignmentExpression(member, element.Expression.Detach()));
			block.Statements.InsertAfter(next, assignment);
			next = assignment;
		}
		return true;
	}

	/// <summary>
	/// A name that nothing in the member has.
	/// </summary>
	private static string FindFreeName(AstNode node)
	{
		HashSet<string> names = [.. (RepairNodes.GetWholeMember(node) ?? node).DescendantsAndSelf.OfType<Identifier>().Select(identifier => identifier.Name)];
		string name = "item";
		for (int number = 2; names.Contains(name); number++)
		{
			name = $"item{number}";
		}
		return name;
	}
}
