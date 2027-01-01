using AssetRipper.Export.UnityProjects.Scripts;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes members that the game does not have, because C# wants them.
/// </summary>
/// <remarks>
/// The linker removed them because nothing calls them, so they throw. If the type has a method that does the same under another name, the
/// new member calls this method.
/// </remarks>
internal static class MemberStubs
{
	/// <summary>
	/// Writes the member of an interface as an explicit implementation, which cannot change what other code calls.
	/// </summary>
	/// <param name="type">The type that gets the member.</param>
	/// <param name="wanted">The member of the interface.</param>
	/// <param name="forwards">Whether the new member calls one that the type has.</param>
	public static EntityDeclaration Implement(ITypeDefinition type, BaseMember wanted, out bool forwards)
	{
		IMember member = wanted.Member;
		EntityDeclaration declaration = Convert(wanted);
		declaration.Modifiers = Modifiers.None;
		AstType owner = wanted.Types.Write(member.DeclaringTypeDefinition!.AsParameterizedType());
		bool hasForward = false;
		switch (declaration)
		{
			case MethodDeclaration method:
				method.PrivateImplementationType = owner;
				method.Body = CreateBody((IMethod)member);
				break;
			case PropertyDeclaration property:
				property.PrivateImplementationType = owner;
				SetBodies(property.Getter, property.Setter, ((IProperty)member).Getter, ((IProperty)member).Setter);
				break;
			case IndexerDeclaration indexer:
				indexer.PrivateImplementationType = owner;
				SetBodies(indexer.Getter, indexer.Setter, ((IProperty)member).Getter, ((IProperty)member).Setter);
				break;
			case CustomEventDeclaration @event:
				@event.PrivateImplementationType = owner;
				SetBodies(@event.AddAccessor, @event.RemoveAccessor, ((IEvent)member).AddAccessor, ((IEvent)member).RemoveAccessor);
				break;
		}
		forwards = hasForward;
		return declaration;

		void SetBodies(Accessor? first, Accessor? second, IMethod? firstMethod, IMethod? secondMethod)
		{
			foreach ((Accessor? accessor, IMethod? method) in new[] { (first, firstMethod), (second, secondMethod) })
			{
				if (accessor is not null && method is not null)
				{
					accessor.Modifiers = Modifiers.None;
					accessor.Body = CreateBody(method);
				}
			}
		}

		BlockStatement CreateBody(IMethod method)
		{
			BlockStatement? body = MissingMembers.FindImplementation(type, wanted, method) is { } own ? TryForward(own, wanted, method) : null;
			hasForward |= body is not null;
			return body ?? Throw();
		}
	}

	/// <summary>
	/// Writes the override of an abstract member.
	/// </summary>
	public static EntityDeclaration Override(ITypeDefinition type, BaseMember wanted)
	{
		EntityDeclaration declaration = Convert(wanted);
		declaration.Modifiers = GetAccess(type, wanted.Member) | Modifiers.Override;
		foreach (Accessor accessor in declaration.Children.OfType<Accessor>())
		{
			if (accessor.Modifiers is not Modifiers.None && GetAccessor(wanted.Member, accessor.Kind) is { } method)
			{
				accessor.Modifiers = GetAccess(type, method);
			}
			accessor.Body = Throw();
		}
		if (declaration is MethodDeclaration methodDeclaration)
		{
			methodDeclaration.Body = Throw();
		}
		return declaration;
	}

	/// <summary>
	/// The access that an override needs. Another assembly only sees the first half of <c>protected internal</c>.
	/// </summary>
	public static Modifiers GetAccess(ITypeDefinition type, IMember wanted)
	{
		bool isProtected = wanted.Accessibility is Accessibility.ProtectedOrInternal
			&& !(type.ParentModule is { } module && wanted.ParentModule is { } other && new FriendAssemblies().HasInternalAccess(module, other));
		return TypeSystemAstBuilder.ModifierFromAccessibility(isProtected ? Accessibility.Protected : wanted.Accessibility, true);
	}

	/// <summary>
	/// The accessor of a property or event, or null.
	/// </summary>
	public static IMethod? GetAccessor(IMember member, AccessorKind kind)
	{
		return (member, kind) switch
		{
			(IProperty property, AccessorKind.Getter) => property.Getter,
			(IProperty property, AccessorKind.Setter or AccessorKind.Init) => property.Setter,
			(IEvent @event, AccessorKind.Adder) => @event.AddAccessor,
			(IEvent @event, AccessorKind.Remover) => @event.RemoveAccessor,
			_ => null,
		};
	}

	/// <summary>
	/// A body that throws.
	/// </summary>
	public static BlockStatement Throw()
	{
		return new BlockStatement(new ThrowStatement(new ObjectCreateExpression(TypeNames.CreateSystemType(nameof(NotImplementedException)))));
	}

	private static EntityDeclaration Convert(BaseMember member)
	{
		EntityDeclaration declaration = member.Types.Write(member.Member);
		if (declaration is MethodDeclaration method)
		{
			// They come from the base type, and C# does not allow to repeat them.
			method.Constraints.Clear();
		}
		foreach (ParameterDeclaration parameter in declaration.Children.OfType<ParameterDeclaration>())
		{
			parameter.DefaultExpression = null;
		}
		return declaration;
	}

	/// <summary>
	/// Writes a body that calls a method of the type.
	/// </summary>
	/// <returns>The body, or null if the method returns something else.</returns>
	private static BlockStatement? TryForward(IMethod own, BaseMember member, IMethod wanted)
	{
		bool returnsNothing = wanted.ReturnType.Kind is TypeKind.Void;
		if (!returnsNothing && !ReturnsSubtype(own.ReturnType, member, wanted.ReturnType) || wanted.ReturnType.Kind is TypeKind.ByReference)
		{
			return null;
		}
		Expression[] arguments = [.. wanted.Parameters.Select(CreateArgument)];
		Expression call;
		// A property with parameters that is no indexer does not exist in C#, so its accessors are written as methods.
		if (own.AccessorOwner is null || own.AccessorOwner is IProperty property && property.IsParameterizedProperty())
		{
			MemberReferenceExpression target = new(new ThisReferenceExpression(), TypeNames.Escape(own.Name), wanted.TypeParameters.Select(parameter => new SimpleType(TypeNames.Escape(parameter.Name))));
			call = new InvocationExpression(target, arguments);
		}
		else
		{
			bool isIndexer = own.AccessorOwner is IProperty { IsIndexer: true };
			int count = returnsNothing ? arguments.Length - 1 : arguments.Length;
			if (count > 0 && !isIndexer)
			{
				return null;
			}
			Expression target = isIndexer
				? new IndexerExpression(new ThisReferenceExpression(), arguments.Take(count))
				: new MemberReferenceExpression(new ThisReferenceExpression(), TypeNames.Escape(own.AccessorOwner.Name));
			AssignmentOperatorType assignment = own.AccessorKind switch
			{
				System.Reflection.MethodSemanticsAttributes.Adder => AssignmentOperatorType.Add,
				System.Reflection.MethodSemanticsAttributes.Remover => AssignmentOperatorType.Subtract,
				_ => AssignmentOperatorType.Assign,
			};
			call = returnsNothing ? new AssignmentExpression(target, assignment, arguments[^1]) : target;
		}
		return returnsNothing ? new BlockStatement(new ExpressionStatement(call)) : new BlockStatement(new ReturnStatement(call));
	}

	private static Expression CreateArgument(IParameter parameter, int index)
	{
		// The last parameter of a setter always has the name "value" in C#, whatever the metadata says.
		string name = parameter.Owner is IMethod { AccessorKind: not (System.Reflection.MethodSemanticsAttributes.Getter or 0) } owner && index == owner.Parameters.Count - 1
			? "value"
			: TypeNames.Escape(parameter.Name);
		IdentifierExpression argument = new(name);
		return parameter.ReferenceKind switch
		{
			ReferenceKind.Ref => new DirectionExpression(FieldDirection.Ref, argument),
			ReferenceKind.Out => new DirectionExpression(FieldDirection.Out, argument),
			ReferenceKind.In => new DirectionExpression(FieldDirection.In, argument),
			_ => argument,
		};
	}

	/// <summary>
	/// Whether C# turns what a method returns into the type that is wanted, without a sign of it in the compiled code.
	/// </summary>
	private static bool ReturnsSubtype(IType type, BaseMember member, IType wanted)
	{
		return member.IsSameType(wanted, type)
			|| TypeNames.IsObject(type) && (wanted.IsKnownType(KnownTypeCode.Object) || type.GetAllBaseTypes().Any(baseType => TypeNames.IsObject(baseType) && member.IsSameType(wanted, baseType)));
	}
}
