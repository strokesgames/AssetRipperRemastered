using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Empties the body of one method, accessor or constructor. The code and the error stay as comments.
/// </summary>
internal sealed class EmptyBodyRepair : IScriptRepair
{
	public string Name => "EmptyBody";

	public RepairLevel Level => RepairLevel.Body;

	public bool Handles(string code)
	{
		return true;
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetDeclaration(path[0]) is not { } declaration)
		{
			return null;
		}
		// The node directly below the declaration tells if the error is in the code or in the declaration itself.
		AstNode? part = path.TakeWhile(node => node != declaration).LastOrDefault();
		return part is Expression && declaration is (PropertyDeclaration { ExpressionBody: not null } or IndexerDeclaration { ExpressionBody: not null })
			? EmptyArrow(place, declaration, part)
			: EmptyBlock(place, declaration, part);
	}

	/// <summary>
	/// The errors that are about a body if the compiler reports them at the name of the method.
	/// </summary>
	private static bool IsAboutBody(string code)
	{
		return code is "CS0161" or "CS0171" or "CS0177" or "CS0843" or "CS1624" or "CS1729" or "CS7036";
	}

	private static RepairChange? EmptyBlock(RepairPlace place, EntityDeclaration declaration, AstNode? part)
	{
		if (declaration.GetChild(Slots.Body) is not BlockStatement body || EmptiedBody.Is(body) || declaration.GetSymbol() is not IMethod method)
		{
			return null;
		}
		ConstructorDeclaration? constructor = declaration as ConstructorDeclaration;
		bool isInCall = part is not null && part == constructor?.Initializer;
		if (part != body && !isInCall && !(part is null or Identifier && IsAboutBody(place.Message.Code)))
		{
			return null;
		}

		string code = CommentedCode.GetCode(body);
		if (constructor is not null && (isInCall || constructor.Initializer is null))
		{
			if (constructor.Initializer is { } call)
			{
				code = $"{CommentedCode.GetCode(call)}\n{code}";
			}
			constructor.Initializer = !constructor.HasModifier(Modifiers.Static) && method.DeclaringTypeDefinition is { } type && BaseConstructorCall.IsNeeded(type)
				? BaseConstructorCall.Create(type, method, place.Context, false)
				: null;
		}
		bool clearsStructure = constructor is { Initializer: null } && !constructor.HasModifier(Modifiers.Static) && method.DeclaringTypeDefinition is { Kind: TypeKind.Struct };
		BlockStatement stub = StubBody.Create(method, declaration.Children.OfType<ParameterDeclaration>(), clearsStructure);
		// Without an await, the method returns its task itself.
		declaration.Modifiers &= ~Modifiers.Async;
		body.ReplaceWith(Finish(place, stub, code));
		return CreateChange(method);
	}

	private static RepairChange? EmptyArrow(RepairPlace place, EntityDeclaration declaration, AstNode value)
	{
		if ((declaration.GetSymbol() as IProperty)?.Getter is not { } method)
		{
			return null;
		}
		string code = CommentedCode.GetCode(value);
		Accessor getter = RepairNodes.ExpandArrow(declaration)!;
		getter.Body = Finish(place, StubBody.Create(method, [], false), code);
		return CreateChange(method);
	}

	private static BlockStatement Finish(RepairPlace place, BlockStatement stub, string code)
	{
		if (stub.Statements.Count == 0)
		{
			// It is not written if it has comments.
			stub.Add(new EmptyStatement());
		}
		Statement first = stub.Statements.First();
		foreach (Comment comment in SourceComment.Create("The project does not compile with this body", place.Message, "The recovered code", code))
		{
			first.AddLeadingTrivia(comment);
		}
		EmptiedBody.Set(stub);
		return stub;
	}

	private static RepairChange CreateChange(IMethod method)
	{
		return new RepairChange(RepairEffect.EmptiesBody, "The body was replaced by an empty one. The recovered code is in a comment.", [method]);
	}
}
