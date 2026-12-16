using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Casts the receiver of a protected member access in a static member to the enclosing class, where the C# compiler would otherwise report error CS1540.
/// </summary>
/// <remarks>
/// The usual case is a static RPC handler that Netcode for GameObjects added to a game class, which writes
/// <c>target.__rpc_exec_stage</c> through a <c>NetworkBehaviour</c> parameter and becomes <c>((Player)target).__rpc_exec_stage</c>.
/// Netcode only calls the handler with an instance of the class that declares it, and the handler casts the receiver
/// to that class to call the RPC anyway, so the cast does not change what the code does. A null receiver still throws
/// <see cref="NullReferenceException"/> at the access, because a cast lets null through.
/// <para>
/// Only accesses in static members are changed, and only when <see cref="ProtectedAccess"/> decides that the compiler
/// rejects them and that the cast makes them compile without changing the member they bind to.
/// Fields, properties, indexers, methods and events are handled.
/// </para>
/// </remarks>
internal sealed class ProtectedAccessTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		ProtectedAccess rules = new(context.TypeSystem.MainModule, new FriendAssemblies());
		// Replacing a receiver changes the tree, so the accesses are collected first.
		foreach (Expression access in rootNode.Descendants.Where(node => node is MemberReferenceExpression or IndexerExpression).Cast<Expression>().ToList())
		{
			Rewrite(access, rules, context);
		}
	}

	private static void Rewrite(Expression access, ProtectedAccess rules, TransformContext context)
	{
		Expression? receiver = access switch
		{
			MemberReferenceExpression memberReference => memberReference.Target,
			IndexerExpression indexer => indexer.Target,
			_ => null,
		};
		if (receiver is UnaryOperatorExpression { Operator: UnaryOperatorType.NullConditional } nullConditional)
		{
			// The cast goes inside a null-conditional access: a cast lets null through, so "?." still sees it.
			receiver = nullConditional.Expression;
		}
		if (receiver is null or ThisReferenceExpression or BaseReferenceExpression or TypeReferenceExpression)
		{
			return;
		}
		if (GetEnclosingMember(access) is not { IsStatic: true, DeclaringTypeDefinition: { } within } enclosingMember
			|| GetAccessedMember(access) is not { } member)
		{
			return;
		}
		ResolveResult receiverResult = receiver.GetResolveResult();
		if (receiverResult.IsError)
		{
			return;
		}
		(bool reads, bool writes) = GetUse(access);
		if (rules.GetCastTarget(within, member, reads, writes, receiverResult.Type) is not { } target)
		{
			return;
		}
		if (ShadowsTypeParameter(target, enclosingMember))
		{
			// The cast would name the class with type arguments that mean the method's type parameters instead.
			return;
		}
		IType targetType = target.AsParameterizedType();
		if (receiver is CastExpression existingCast)
		{
			// The decompiler casts a receiver whose type does not give access to the member, usually up to the class
			// that declares it. Only the type of the object before that cast tells whether it can be an instance of the
			// enclosing class: a cast from a sibling class would always fail. Replacing the cast is the same as casting
			// its result, because the enclosing class derives from the class the decompiler cast to.
			ResolveResult operandResult = existingCast.Expression.GetResolveResult();
			if (operandResult.IsError
				|| existingCast.GetResolveResult() is ConversionResolveResult { Conversion.IsUserDefined: true }
				|| !ProtectedAccess.IsStrictBaseClass(operandResult.Type, target))
			{
				return;
			}
			existingCast.Type = CreateTypeSyntax(targetType, target, within, enclosingMember, context.Settings);
			existingCast.RemoveAnnotations<ResolveResult>();
			existingCast.AddAnnotation(new ConversionResolveResult(targetType, operandResult, Conversion.ExplicitReferenceConversion));
			return;
		}
		AstType castType = CreateTypeSyntax(targetType, target, within, enclosingMember, context.Settings);
		receiver.ReplaceWith(expression =>
		{
			CastExpression cast = new(castType, expression);
			cast.AddAnnotation(new ConversionResolveResult(targetType, receiverResult, Conversion.ExplicitReferenceConversion));
			return cast;
		});
	}

	/// <summary>
	/// Whether a type parameter of the method has the name of a type parameter of the class.
	/// </summary>
	private static bool ShadowsTypeParameter(ITypeDefinition target, IMember enclosingMember)
	{
		return enclosingMember is IMethod method
			&& method.TypeParameters.Any(parameter => target.TypeParameters.Any(other => string.Equals(parameter.Name, other.Name, StringComparison.Ordinal)));
	}

	/// <summary>
	/// The member whose code contains the node, or null when the decompiler did not record it.
	/// </summary>
	private static IMember? GetEnclosingMember(AstNode node)
	{
		return node.Ancestors.OfType<EntityDeclaration>().FirstOrDefault()?.GetSymbol() as IMember;
	}

	/// <summary>
	/// The member an access refers to. A method call records its method on the invocation.
	/// </summary>
	private static IMember? GetAccessedMember(Expression access)
	{
		if (access.GetSymbol() is IMember member)
		{
			return member;
		}
		if (access.Parent is InvocationExpression invocation && invocation.Target == access)
		{
			return invocation.GetSymbol() as IMember;
		}
		return null;
	}

	/// <summary>
	/// Whether the access reads the member, writes it, or both, which decides the property accessors it uses.
	/// </summary>
	private static (bool Reads, bool Writes) GetUse(Expression access)
	{
		return access.Parent switch
		{
			AssignmentExpression assignment when assignment.Left == access => (assignment.Operator is not AssignmentOperatorType.Assign, true),
			UnaryOperatorExpression
			{
				Operator: UnaryOperatorType.Increment or UnaryOperatorType.Decrement or UnaryOperatorType.PostIncrement or UnaryOperatorType.PostDecrement,
			} => (true, true),
			_ => (true, false),
		};
	}

	/// <summary>
	/// The syntax for the cast's type, written the way the decompiler writes other type names.
	/// </summary>
	/// <remarks>
	/// The class is named by its short name, which inside its own code means the class itself, unless a type parameter
	/// or a nested type of a class around the code has the same name. The name is then written in full.
	/// </remarks>
	private static AstType CreateTypeSyntax(IType type, ITypeDefinition target, ITypeDefinition within, IMember enclosingMember, DecompilerSettings settings)
	{
		TypeSystemAstBuilder builder = new();
		if (settings.AlwaysUseGlobal || IsShortNameAmbiguous(target, within, enclosingMember))
		{
			builder.AlwaysUseGlobal = true;
		}
		else if (settings.UsingDeclarations)
		{
			builder.AlwaysUseShortTypeNames = true;
		}
		return builder.ConvertType(type);
	}

	/// <summary>
	/// Whether the short name of the class could mean something else in the code that contains the access.
	/// </summary>
	private static bool IsShortNameAmbiguous(ITypeDefinition target, ITypeDefinition within, IMember enclosingMember)
	{
		string name = target.Name;
		if (enclosingMember is IMethod method && method.TypeParameters.Any(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal)))
		{
			return true;
		}
		for (ITypeDefinition? current = within; current is not null; current = current.DeclaringTypeDefinition)
		{
			if (current.TypeParameters.Any(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal)))
			{
				return true;
			}
			bool found = false;
			foreach (ITypeDefinition type in current.GetAllBaseTypeDefinitions())
			{
				foreach (ITypeDefinition nested in type.NestedTypes)
				{
					if (string.Equals(nested.Name, name, StringComparison.Ordinal))
					{
						if (!nested.Equals(target))
						{
							return true;
						}
						found = true;
					}
				}
			}
			if (found)
			{
				// Lookup finds the class among the nested types of the class that declares it, which ends the search.
				return false;
			}
		}
		return false;
	}
}
