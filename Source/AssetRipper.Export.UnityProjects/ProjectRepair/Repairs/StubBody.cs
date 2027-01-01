using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes bodies that do nothing and that are safe to call, for methods without code.
/// </summary>
/// <remarks>
/// A method that returns nothing useful returns its default value. That is fine for most methods, but an iterator should yield nothing and
/// a task should be complete:
/// <list type="bullet">
/// <item><c>IEnumerator</c> and <c>IEnumerable</c> methods get <c>yield break;</c>, so coroutines such as <c>IEnumerator Start()</c> do nothing.</item>
/// <item><c>Task</c> methods return <c>Task.CompletedTask</c>, and <c>Task&lt;T&gt;</c> methods <c>Task.FromResult(default(T))</c>.</item>
/// </list>
/// </remarks>
internal static class StubBody
{
	/// <summary>
	/// Writes a body.
	/// </summary>
	/// <param name="method">The method, accessor or constructor.</param>
	/// <param name="parameters">Its parameters as they are declared.</param>
	/// <param name="clearsStructure">Whether it is a constructor that has to give all fields of a structure a value.</param>
	public static BlockStatement Create(IMethod method, IEnumerable<ParameterDeclaration> parameters, bool clearsStructure)
	{
		BlockStatement body = new();
		if (clearsStructure)
		{
			body.Add(new AssignmentExpression(new ThisReferenceExpression(), new DefaultValueExpression()));
		}
		foreach (ParameterDeclaration parameter in parameters.Where(p => p.ParameterModifier is ReferenceKind.Out && p.Name is not null))
		{
			body.Add(new AssignmentExpression(new IdentifierExpression(parameter.Name!), new DefaultValueExpression()));
		}
		if (method.IsConstructor || method.ReturnType.Kind is TypeKind.Void)
		{
			return body;
		}
		if (method.ReturnType.Kind is TypeKind.ByReference)
		{
			// There is nothing that the reference could point to.
			body.Add(new ThrowStatement(new NullReferenceExpression()));
		}
		else
		{
			body.Add(TryCreateSafeReturn(method) ?? new ReturnStatement(new DefaultValueExpression()));
		}
		return body;
	}

	/// <summary>
	/// The statement for a method whose default value is not safe to use.
	/// </summary>
	/// <returns>The statement, or null if the default value is fine.</returns>
	public static Statement? TryCreateSafeReturn(IMethod method)
	{
		IType returnType = method.ReturnType;
		if (CanBeIterator(method) && (returnType.IsKnownType(KnownTypeCode.IEnumerator)
			|| returnType.IsKnownType(KnownTypeCode.IEnumerable)
			|| returnType.IsKnownType(KnownTypeCode.IEnumeratorOfT)
			|| returnType.IsKnownType(KnownTypeCode.IEnumerableOfT)))
		{
			return new YieldBreakStatement();
		}
		// Fully qualified names, so the new code compiles whether or not the file has using declarations.
		if (returnType.IsKnownType(KnownTypeCode.Task))
		{
			return new ReturnStatement(new MemberReferenceExpression(new TypeReferenceExpression(TypeNames.Create(returnType)), "CompletedTask"));
		}
		if (returnType.IsKnownType(KnownTypeCode.TaskOfT) && returnType.TypeArguments.Count == 1)
		{
			IType task = method.Compilation.FindType(KnownTypeCode.Task);
			IType result = returnType.TypeArguments[0];
			MemberReferenceExpression fromResult = new(new TypeReferenceExpression(TypeNames.Create(task)), "FromResult", TypeNames.Create(result));
			return new ReturnStatement(new InvocationExpression(fromResult, new DefaultValueExpression(TypeNames.Create(result))));
		}
		return null;
	}

	/// <summary>
	/// Iterators cannot have ref, in or out parameters, pointers or ref structs.
	/// </summary>
	private static bool CanBeIterator(IMethod method)
	{
		return !method.Parameters.Any(p => p.ReferenceKind != ReferenceKind.None
			|| p.Type.Kind is TypeKind.Pointer or TypeKind.FunctionPointer || p.Type.IsByRefLike);
	}
}
