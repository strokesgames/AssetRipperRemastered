using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// The arguments of a call, a constructor call, an indexer or an operator, each with the type of the parameter that it is for.
/// </summary>
/// <remarks>
/// The syntax tree knows which method the code of the game calls. The compiler has to find it again, and can choose another one or none
/// if the class library of the editor has more methods with this name than the game.
/// </remarks>
internal static class CallArguments
{
	/// <summary>
	/// Whether a node calls something with arguments.
	/// </summary>
	public static bool IsCall(AstNode node)
	{
		return node is InvocationExpression or ObjectCreateExpression or IndexerExpression or ConstructorInitializer
			|| IsOperator(node);
	}

	/// <summary>
	/// Whether a node calls an operator that is a method, such as the one that adds two <c>Vector3</c>.
	/// </summary>
	public static bool IsOperator(AstNode node)
	{
		return node is BinaryOperatorExpression or UnaryOperatorExpression or AssignmentExpression { Operator: not AssignmentOperatorType.Assign }
			&& GetMethod(node) is IMethod { IsOperator: true };
	}

	/// <summary>
	/// The method or indexer that a node calls, or null.
	/// </summary>
	public static IParameterizedMember? GetMethod(AstNode call)
	{
		return call.GetResolveResult() switch
		{
			OperatorResolveResult { UserDefinedOperatorMethod: { } method } => method,
			InvocationResolveResult invocation => invocation.Member,
			MemberResolveResult { Member: IParameterizedMember member } => member,
			_ => null,
		};
	}

	/// <summary>
	/// The arguments with the types of their parameters. A direction such as <c>ref</c> and a name are not a part of an argument.
	/// </summary>
	/// <returns>The pairs. Arguments with a direction are left out, because they have the right type or cannot get it by a cast.</returns>
	public static IEnumerable<(Expression Argument, IType Type)> Get(AstNode call)
	{
		if (GetMethod(call) is not { } method)
		{
			yield break;
		}
		if (IsOperator(call))
		{
			Expression?[] operands = call switch
			{
				BinaryOperatorExpression binary => [binary.Left, binary.Right],
				UnaryOperatorExpression unary => [unary.Expression],
				// The left side of an assignment is a variable, which cannot be cast.
				AssignmentExpression assignment => [null, assignment.Right],
				_ => [],
			};
			for (int i = 0; i < operands.Length && i < method.Parameters.Count; i++)
			{
				if (operands[i] is { } operand)
				{
					yield return (operand, method.Parameters[i].Type);
				}
			}
			yield break;
		}

		CSharpInvocationResolveResult? result = call.GetResolveResult() as CSharpInvocationResolveResult;
		// The object in front of an extension method is its first argument.
		int offset = result is { IsExtensionMethodInvocation: true } && !IsCalledWithItsClass(call) ? 1 : 0;
		int index = 0;
		foreach (Expression argument in GetArguments(call))
		{
			int position = index + offset;
			index++;
			(Expression value, IParameter? parameter) = argument is NamedArgumentExpression named
				? (named.Expression, method.Parameters.FirstOrDefault(p => string.Equals(p.Name, named.Name, StringComparison.Ordinal)))
				: (argument, GetParameter(method, position, result?.IsExpandedForm ?? false));
			if (parameter is null || value is DirectionExpression || parameter.ReferenceKind is not (ReferenceKind.None or ReferenceKind.In))
			{
				continue;
			}
			IType type = parameter.Type.UnwrapByRef();
			if (result is { IsExpandedForm: true } && parameter.IsParams && type is ArrayType array)
			{
				type = array.ElementType;
			}
			yield return (value, type);
		}
	}

	private static IEnumerable<Expression> GetArguments(AstNode call)
	{
		return call switch
		{
			InvocationExpression invocation => invocation.Arguments,
			ObjectCreateExpression creation => creation.Arguments,
			IndexerExpression indexer => indexer.Arguments,
			ConstructorInitializer initializer => initializer.Arguments,
			_ => [],
		};
	}

	private static bool IsCalledWithItsClass(AstNode call)
	{
		return call is InvocationExpression { Target: MemberReferenceExpression { Target: TypeReferenceExpression } or IdentifierExpression };
	}

	private static IParameter? GetParameter(IParameterizedMember method, int position, bool isExpanded)
	{
		int last = method.Parameters.Count - 1;
		return position <= last ? method.Parameters[position] : isExpanded && last >= 0 ? method.Parameters[last] : null;
	}
}
