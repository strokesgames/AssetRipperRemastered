using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Gives a variable its first value, or makes it a reference that can only be read.
/// </summary>
/// <remarks>
/// All variables of a method begin with zeros, also those that C# wants a value for. A variable that is declared inside of a loop keeps its
/// value from one round to the next in IL, but <c>= default</c> would clear it in every round. So it is declared in front of the loop then.
/// If the decompiler has lost the real value, the variable gets that one again, see <see cref="LostValues"/>.
/// </remarks>
internal sealed class VariableRepair : IScriptRepair
{
	public string Name => "Variable";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0165" or "CS0177" or "CS0269" or "CS8329";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetDeclaration(path[0]) is not { } member || !TryRepair(place, path, member))
		{
			return null;
		}
		string description = place.Message.Code is "CS8329"
			? "A variable refers to something that can only be read."
			: $"{CompilerText.GetNames(place.Message.Text)[0]} has a value at the beginning.";
		return new RepairChange(RepairEffect.SameCode, description, RepairNodes.GetEntities(member));
	}

	private static bool TryRepair(RepairPlace place, IReadOnlyList<AstNode> path, EntityDeclaration member)
	{
		if (place.Message.Code is "CS8329")
		{
			return MakeReadOnly(path);
		}
		if (CompilerText.GetNames(place.Message.Text) is not [{ } name, ..])
		{
			return false;
		}
		return place.Message.Code is "CS0165" ? SetVariable(path, member, name) : SetParameter(path, member, name);
	}

	private static bool SetVariable(IReadOnlyList<AstNode> path, EntityDeclaration member, string name)
	{
		// Two variables can have the same name if none is inside of the block of the other, so the blocks around the error decide.
		VariableInitializer? variable = path.OfType<BlockStatement>()
			.SelectMany(block => block.Statements)
			.OfType<VariableDeclarationStatement>()
			.SelectMany(declaration => declaration.Variables)
			.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.Ordinal));
		if (variable is not { Initializer: null, Parent: VariableDeclarationStatement statement } || variable.GetILVariable() is not { } original)
		{
			return false;
		}
		if (LostValues.Find(original, member) is { } value)
		{
			variable.Initializer = (Expression)value.Clone();
			return true;
		}
		if (LostValues.IsLost(original))
		{
			return false;
		}
		if (statement.Ancestors.TakeWhile(node => node != member && node is not (LambdaExpression or AnonymousMethodExpression or LocalFunctionDeclarationStatement)).LastOrDefault(IsLoop) is not Statement loop
			|| original.CaptureScope is not null)
		{
			// Every round of a loop has its own variable if a function inside of the loop uses it.
			variable.Initializer = new DefaultValueExpression();
			return true;
		}
		if (loop.Parent is not BlockStatement block || statement.Variables.Count != 1 || CountNames(member, name) != 1)
		{
			return false;
		}
		block.Statements.InsertBefore(loop, new VariableDeclarationStatement(statement.Type.Detach(), name, new DefaultValueExpression()));
		statement.Remove();
		return true;
	}

	private static bool IsLoop(AstNode node)
	{
		// The decompiler only writes jumps that go forward.
		return node is ForStatement or ForeachStatement or WhileStatement or DoWhileStatement;
	}

	private static int CountNames(EntityDeclaration member, string name)
	{
		return member.Descendants.Count(node => node is VariableInitializer variable && string.Equals(variable.Name, name, StringComparison.Ordinal)
			|| node is SingleVariableDesignation designation && string.Equals(designation.Identifier, name, StringComparison.Ordinal)
			|| node is ParameterDeclaration parameter && string.Equals(parameter.Name, name, StringComparison.Ordinal));
	}

	/// <summary>
	/// The caller sees the values of an <c>out</c> parameter only after the method, or not at all.
	/// </summary>
	private static bool SetParameter(IReadOnlyList<AstNode> path, EntityDeclaration member, string name)
	{
		EntityDeclaration owner = path.OfType<MethodDeclaration>().FirstOrDefault(method => method.Parent is LocalFunctionDeclarationStatement) ?? member;
		if (owner.GetChild(Slots.Body) is not { } body || !owner.Children.OfType<ParameterDeclaration>().Any(p => p.ParameterModifier is ReferenceKind.Out && string.Equals(p.Name, name, StringComparison.Ordinal)))
		{
			return false;
		}
		if (body.Statements.FirstOrNull() is ExpressionStatement { Expression: AssignmentExpression { Left: IdentifierExpression left, Right: DefaultValueExpression { Type: null } } } && string.Equals(left.Identifier, name, StringComparison.Ordinal))
		{
			return false;
		}
		AssignmentExpression assignment = new(new IdentifierExpression(name), new DefaultValueExpression());
		body.Statements.InsertBefore(body.Statements.FirstOrNull(), new ExpressionStatement(assignment));
		return true;
	}

	/// <summary>
	/// <c>ref X x = ref Property;</c> becomes <c>ref readonly X x = ref Property;</c> if nobody may write to the property.
	/// </summary>
	private static bool MakeReadOnly(IReadOnlyList<AstNode> path)
	{
		if (path.OfType<VariableDeclarationStatement>().FirstOrDefault() is not { Type: ComposedType { HasRefSpecifier: true, HasReadOnlySpecifier: false } type })
		{
			return false;
		}
		type.HasReadOnlySpecifier = true;
		return true;
	}
}
