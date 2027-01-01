using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Resolver;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes <c>(object)a != (object)b</c> where the game only asks if two references are the same.
/// </summary>
/// <remarks>
/// The decompiler writes <c>a != b</c> for that if the type has no such operator in the game. But the linker removes operators that nothing
/// calls. The real library of the editor still has them, and <see cref="MissingMemberRepair"/> has to add <c>!=</c> beside <c>==</c>. Then the
/// compiler calls the operator without a word, and an object that says that it equals null is a real one. Only the comparison of the methods notices it.
/// </remarks>
internal sealed class ReferenceComparisonRepair : IScriptRepair
{
	private static readonly string[] Operators = ["op_Equality", "op_Inequality"];

	public string Name => "ReferenceComparison";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code) => code is CompilerMessage.NoError;

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (RepairNodes.GetDeclaration(place.Node) is not { } declaration || place.GetPath().Count == 0)
		{
			return null;
		}
		List<BinaryOperatorExpression> comparisons = [.. declaration.Descendants.OfType<BinaryOperatorExpression>().Where(comparison => IsHijacked(comparison, place.Context))];
		if (comparisons.Count == 0)
		{
			return null;
		}
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(comparisons);
		foreach (BinaryOperatorExpression comparison in comparisons)
		{
			foreach (Expression? operand in (Expression?[])[comparison.Left, comparison.Right])
			{
				if (operand is not (null or NullReferenceExpression))
				{
					RepairNodes.Wrap(operand, TypeCasts.CastToObject);
				}
			}
		}
		return new RepairChange(RepairEffect.SameCode, "Two references are compared as objects, because the game does not call an operator there.", entities);
	}

	/// <summary>
	/// Whether the game compares references and the compiler finds an operator for one of them.
	/// </summary>
	private static bool IsHijacked(BinaryOperatorExpression comparison, IRepairContext context)
	{
		return comparison.Operator is BinaryOperatorType.Equality or BinaryOperatorType.InEquality
			&& CallArguments.GetMethod(comparison) is null
			&& (HasOperator(comparison.Left, context) || HasOperator(comparison.Right, context));
	}

	private static bool HasOperator(Expression? operand, IRepairContext context)
	{
		return operand is not null && TypeCasts.GetType(operand) is { } type && TypeNames.IsObject(type) && type.GetNonInterfaceBaseTypes().Select(baseType => baseType.GetDefinition()).OfType<ITypeDefinition>()
			// The game can lack a base type that only has the operator.
			.Any(definition => DeclaresOperator(definition) || context.FindEditorType(definition.FullTypeName) is { } editorType
				&& editorType.GetNonInterfaceBaseTypes().Select(baseType => baseType.GetDefinition()).OfType<ITypeDefinition>().Any(DeclaresOperator));
	}

	private static bool DeclaresOperator(ITypeDefinition type)
	{
		return type.Methods.Any(method => method.IsOperator && Operators.Contains(method.Name, StringComparer.Ordinal));
	}
}
