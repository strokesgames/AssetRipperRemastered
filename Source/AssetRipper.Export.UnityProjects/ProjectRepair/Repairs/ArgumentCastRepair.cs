using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Casts arguments to the types of the parameters, so that the compiler finds the method that the game calls.
/// </summary>
/// <remarks>
/// The class library of the editor has overloads that the linker removed from the game. <c>new SortedDictionary&lt;string, int&gt;(null)</c>
/// can mean two constructors then, and <c>SetRenderTarget(null)</c> is no longer enough to choose between a texture and a text.
/// Sometimes the compiler chooses one without a word: <c>Random.Range(low, high)</c> means whole numbers if the arguments are some, also in a game
/// that only has the method for <see cref="float"/>. Only the comparison of the methods notices that.
/// </remarks>
internal sealed class ArgumentCastRepair : IScriptRepair
{
	public string Name => "ArgumentCast";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is CompilerMessage.NoError or "CS0034" or "CS0037" or "CS0121" or "CS1503" or "CS9342";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0)
		{
			return null;
		}
		return place.Message.Code switch
		{
			"CS0121" => CastArguments(path, CallArguments.IsCall),
			"CS0034" or "CS9342" => CastArguments(path, CallArguments.IsOperator),
			CompilerMessage.NoError => HasOtherOverload(path[0], place.Context) ? CastArguments(path, CallArguments.IsCall) : null,
			_ => CastOneArgument(place, path),
		};
	}

	/// <summary>
	/// Whether the editor has another method with the same name and as many parameters, but other types, and the arguments fit it better.
	/// </summary>
	private static bool HasOtherOverload(AstNode call, IRepairContext context)
	{
		if (call is not (InvocationExpression or ObjectCreateExpression) || CallArguments.GetMethod(call) is not IMethod { DeclaringTypeDefinition: { } owner } method
			|| !CallArguments.Get(call).Any(argument => !TypeNames.AreSame(TypeCasts.GetType(argument.Argument), argument.Type)))
		{
			return false;
		}
		return context.FindEditorType(owner.FullTypeName) is { } editorType
			&& editorType.GetMethods(other => string.Equals(other.Name, method.Name, StringComparison.Ordinal) && other.Parameters.Count == method.Parameters.Count, GetMemberOptions.IgnoreInheritedMembers)
				.Concat(method.IsConstructor ? editorType.Methods.Where(other => other.IsConstructor && !other.IsStatic && other.Parameters.Count == method.Parameters.Count) : [])
				.Any(other => !other.Parameters.Select(parameter => parameter.Type.ReflectionName).SequenceEqual(method.Parameters.Select(parameter => parameter.Type.ReflectionName)));
	}

	/// <summary>
	/// The call is ambiguous, so all its arguments get their types.
	/// </summary>
	private static RepairChange? CastArguments(IReadOnlyList<AstNode> path, Func<AstNode, bool> isCall)
	{
		AstNode? call = path.TakeWhile(node => node is not (Statement or EntityDeclaration)).FirstOrDefault(isCall);
		if (call is null || CallArguments.GetMethod(call) is not { } method)
		{
			return null;
		}
		int count = 0;
		// The compiler says the same about every such call in a member, and an error is only handled once.
		foreach (AstNode other in FindSimilarCalls(call, method))
		{
			count += CallArguments.Get(other).ToList().Count(argument => TypeCasts.TryCast(argument.Argument, argument.Type));
		}
		return count == 0 ? null : CreateChange(call, method);
	}

	private static RepairChange? CastOneArgument(RepairPlace place, IReadOnlyList<AstNode> path)
	{
		foreach (AstNode call in path.Where(CallArguments.IsCall))
		{
			List<(Expression Argument, IType Type)> arguments = [.. CallArguments.Get(call)];
			int index = arguments.FindIndex(argument => path.Contains(argument.Argument));
			if (index < 0)
			{
				// The error is in the name of the method.
				continue;
			}
			if (!place.IsStartOf(arguments[index].Argument))
			{
				return null;
			}
			IParameterizedMember method = CallArguments.GetMethod(call)!;
			Type kind = arguments[index].Argument.GetType();
			int count = 0;
			foreach (AstNode other in FindSimilarCalls(call, method))
			{
				List<(Expression Argument, IType Type)> others = [.. CallArguments.Get(other)];
				if (index < others.Count && (other == call || others[index].Argument.GetType() == kind) && TypeCasts.TryCast(others[index].Argument, others[index].Type))
				{
					count++;
				}
			}
			return count == 0 ? null : CreateChange(call, method);
		}
		return null;
	}

	private static List<AstNode> FindSimilarCalls(AstNode call, IParameterizedMember method)
	{
		AstNode around = (AstNode?)RepairNodes.GetDeclaration(call) ?? call;
		return [.. around.DescendantsAndSelf.Where(node => node == call || node.GetType() == call.GetType() && Equals(CallArguments.GetMethod(node), method))];
	}

	private static RepairChange CreateChange(AstNode call, IParameterizedMember method)
	{
		return new RepairChange(RepairEffect.SameCode, $"The arguments for {method.DeclaringType.Name}.{method.Name} are cast to the types that the method wants.", RepairNodes.GetEntities(call));
	}
}
