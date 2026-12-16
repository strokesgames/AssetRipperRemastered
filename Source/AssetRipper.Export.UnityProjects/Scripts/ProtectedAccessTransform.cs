using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.IL;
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
/// to that class to call the RPC anyway, so for every call Netcode makes the cast does not change what the code does.
/// A null receiver still throws <see cref="NullReferenceException"/> at the access, because a cast lets null through.
/// <para>
/// Only accesses in static members are changed, and only when <see cref="ProtectedAccess"/> decides that the compiler
/// rejects them and that the cast makes them compile without changing the member they bind to.
/// Fields, properties, indexers, methods (called or converted to a delegate) and events are handled.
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
		if (receiver is CastExpression existingCast && !CanBeInstanceOf(existingCast, target))
		{
			return;
		}
		IType targetType = target.AsParameterizedType();
		AstType castType = CreateTypeSyntax(targetType, target, within, enclosingMember, context.Settings);
		receiver.ReplaceWith(expression =>
		{
			CastExpression cast = new(castType, expression);
			cast.AddAnnotation(new ConversionResolveResult(targetType, receiverResult, Conversion.ExplicitReferenceConversion));
			return cast;
		});
	}

	/// <summary>
	/// Whether the object a cast receives can be an instance of the class.
	/// </summary>
	/// <remarks>
	/// The decompiler casts a receiver whose type does not give access to the member, usually up to the class that
	/// declares it. Only the type before that cast tells what the object can be: an object of a sibling class can never
	/// be an instance of the enclosing class, so a cast to it would always fail. The type is compared with its type
	/// arguments, because a <c>G&lt;string&gt;</c> is never an instance of a class that derives from <c>G&lt;int&gt;</c>.
	/// The decompiler's cast is kept inside the new one, because it can be a conversion operator that runs code.
	/// </remarks>
	private static bool CanBeInstanceOf(CastExpression cast, ITypeDefinition target)
	{
		ResolveResult operand = cast.Expression.GetResolveResult();
		return !operand.IsError
			&& operand.Type.Kind is TypeKind.Class
			&& target.AsParameterizedType().GetNonInterfaceBaseTypes().Any(baseType => baseType.Equals(operand.Type));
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
		return GetDelegateMethod(access);
	}

	/// <summary>
	/// The method a method group names when it creates a delegate, as in <c>Action action = target.Touch;</c>.
	/// </summary>
	/// <remarks>
	/// The decompiler cannot resolve a method group of a method that is not accessible through the receiver, so it does
	/// not record the method as the symbol of the access. It keeps the instruction that creates the delegate on the
	/// access instead, which names the method.
	/// </remarks>
	private static IMethod? GetDelegateMethod(Expression access)
	{
		if (access is not MemberReferenceExpression)
		{
			return null;
		}
		if (access.Annotation<LdVirtDelegate>() is { } virtualDelegate)
		{
			return virtualDelegate.Method;
		}
		if (access.Annotation<NewObj>() is { Method.DeclaringType.Kind: TypeKind.Delegate, Arguments.Count: 2 } construction)
		{
			return construction.Arguments[1] switch
			{
				LdFtn function => function.Method,
				LdVirtFtn virtualFunction => virtualFunction.Method,
				_ => null,
			};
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
