using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Adds a member that a base type or interface asks for, or says that an existing member is meant.
/// </summary>
/// <remarks>
/// The linker removes the members that nothing calls, also if an interface has them. An obfuscator gives a member another name than the one
/// it implements. An interface gets an explicit implementation, so nothing that worked before calls another method.
/// </remarks>
internal sealed class MissingMemberRepair : IScriptRepair
{
	public string Name => "MissingMember";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return code is "CS0216" or "CS0470" or "CS0534" or "CS0535" or "CS0736" or "CS0737" or "CS0738" or "CS8152";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetType(path[0]) is not { } type)
		{
			return null;
		}
		if (place.Message.Code is "CS0216")
		{
			return RepairNodes.GetDeclaration(path[0]) is OperatorDeclaration declaration ? AddOppositeOperator(type.Declaration, type.Definition, declaration) : null;
		}
		bool isClass = place.Message.Code is "CS0534";
		if (CompilerText.GetNames(place.Message.Text) is not [_, { } name, ..] || MissingMembers.Find(type.Definition, name, isClass, place.Context) is not { } wanted)
		{
			return null;
		}
		AddedMember mark = new(wanted.Name);
		if (type.Declaration.Members.Any(member => mark.Equals(member.Annotation<AddedMember>())))
		{
			// The compiler complains about each accessor, and one property has both.
			return null;
		}
		return isClass ? Override(type.Declaration, type.Definition, wanted, mark) : Implement(type.Declaration, type.Definition, wanted, mark);
	}

	private static RepairChange Implement(TypeDeclaration declaration, ITypeDefinition type, BaseMember wanted, AddedMember mark)
	{
		EntityDeclaration added = MemberStubs.Implement(type, wanted, out bool forwards);
		added.AddAnnotation(mark);
		declaration.Members.Add(added);
		return new RepairChange(RepairEffect.AddsMember, forwards ? $"{mark.Member} is added and calls the member of the type that does the same." : DescribeStub(wanted), [type]);
	}

	private static string DescribeStub(BaseMember wanted)
	{
		return wanted.IsInGame
			? $"{wanted.Name} is added and throws. The game asks for it, but no code for it could be found in the type."
			: $"{wanted.Name} is added and throws. The game does not have it, because nothing calls it.";
	}

	private static RepairChange? Override(TypeDeclaration declaration, ITypeDefinition type, BaseMember wanted, AddedMember mark)
	{
		EntityDeclaration? own = declaration.Members.FirstOrDefault(member => RepairNodes.GetEntity(member) is IMember entity
			&& entity.SymbolKind == wanted.Member.SymbolKind
			&& !entity.IsStatic
			&& !entity.IsExplicitInterfaceImplementation
			&& string.Equals(entity.Name, wanted.Member.Name, StringComparison.Ordinal)
			&& wanted.HasSameParameters(entity));
		if (own is null)
		{
			EntityDeclaration added = MemberStubs.Override(type, wanted);
			added.AddAnnotation(mark);
			declaration.Members.Add(added);
			return new RepairChange(RepairEffect.AddsMember, DescribeStub(wanted), [type]);
		}
		if (own.HasModifier(Modifiers.Override))
		{
			return AddAccessors(own, type, wanted, mark);
		}
		IMember existing = (IMember)RepairNodes.GetEntity(own)!;
		if (!wanted.IsSameType(wanted.Member.ReturnType, existing.ReturnType))
		{
			return null;
		}
		// Only this method can be meant: a type that lacks an abstract method cannot be loaded.
		own.Modifiers = (own.Modifiers & ~(Modifiers.New | Modifiers.Virtual | Modifiers.VisibilityMask)) | MemberStubs.GetAccess(type, wanted.Member) | Modifiers.Override;
		return new RepairChange(RepairEffect.SameCode, $"{existing.Name} is an override of {mark.Member}.", [existing]);
	}

	/// <summary>
	/// The linker can also remove one of the two accessors of a property.
	/// </summary>
	private static RepairChange? AddAccessors(EntityDeclaration own, ITypeDefinition type, BaseMember wanted, AddedMember mark)
	{
		if (own is not (PropertyDeclaration or IndexerDeclaration))
		{
			return null;
		}
		bool isArrow = own is PropertyDeclaration { ExpressionBody: not null } or IndexerDeclaration { ExpressionBody: not null };
		AccessorKind[] kinds = [.. own.Children.OfType<Accessor>().Select(accessor => accessor.Kind)];
		bool needsGetter = MemberStubs.GetAccessor(wanted.Member, AccessorKind.Getter) is not null && !isArrow && !kinds.Contains(AccessorKind.Getter);
		bool needsSetter = MemberStubs.GetAccessor(wanted.Member, AccessorKind.Setter) is not null && !kinds.Contains(AccessorKind.Setter);
		if (!needsGetter && !needsSetter)
		{
			return null;
		}
		RepairNodes.ExpandArrow(own);
		if (needsGetter)
		{
			Accessor getter = Create(AccessorKind.Getter);
			if (own is IndexerDeclaration indexer)
			{
				indexer.Getter = getter;
			}
			else
			{
				((PropertyDeclaration)own).Getter = getter;
			}
		}
		if (needsSetter)
		{
			Accessor setter = Create(AccessorKind.Setter);
			if (own is IndexerDeclaration indexer)
			{
				indexer.Setter = setter;
			}
			else
			{
				((PropertyDeclaration)own).Setter = setter;
			}
		}
		return new RepairChange(RepairEffect.AddsMember, $"{mark.Member} gets the accessor that the game does not have, because nothing calls it.", [type]);

		Accessor Create(AccessorKind kind)
		{
			IMethod method = MemberStubs.GetAccessor(wanted.Member, kind)!;
			Accessor added = new(kind);
			// C# does not allow an accessor with a body beside one without.
			added.Body = own.Children.OfType<Accessor>().Any(accessor => accessor.Body is null) ? null : MemberStubs.Throw();
			if (method.Accessibility != wanted.Member.Accessibility)
			{
				added.Modifiers = MemberStubs.GetAccess(type, method);
			}
			return added;
		}
	}

	/// <summary>
	/// C# only allows <c>==</c> and <c>!=</c> together, and some other operators too.
	/// </summary>
	private static RepairChange? AddOppositeOperator(TypeDeclaration declaration, ITypeDefinition type, OperatorDeclaration own)
	{
		if (own.GetSymbol() is not IMethod method || GetOpposite(own.OperatorType) is not { } opposite)
		{
			return null;
		}
		string[] names = [.. own.Parameters.Select(parameter => parameter.Name ?? "")];
		if (declaration.Members.OfType<OperatorDeclaration>().Any(member => member.OperatorType == opposite && member.Parameters.Select(p => p.Type?.ToString()).SequenceEqual(own.Parameters.Select(p => p.Type?.ToString()))))
		{
			return null;
		}
		bool isBoolean = method.ReturnType.IsKnownType(KnownTypeCode.Boolean);
		OperatorDeclaration added = new();
		added.Modifiers = own.Modifiers;
		added.ReturnType = (AstType)own.ReturnType.Clone();
		added.OperatorType = opposite;
		foreach (ParameterDeclaration parameter in own.Parameters)
		{
			added.Parameters.Add(parameter.Clone());
		}
		added.Body = own.OperatorType switch
		{
			OperatorType.Equality when isBoolean => Return(Not(new BinaryOperatorExpression(new IdentifierExpression(names[0]), BinaryOperatorType.Equality, new IdentifierExpression(names[1])))),
			OperatorType.Inequality when isBoolean => Return(Not(new BinaryOperatorExpression(new IdentifierExpression(names[0]), BinaryOperatorType.InEquality, new IdentifierExpression(names[1])))),
			OperatorType.LessThan => Exchange(BinaryOperatorType.LessThan),
			OperatorType.GreaterThan => Exchange(BinaryOperatorType.GreaterThan),
			OperatorType.LessThanOrEqual => Exchange(BinaryOperatorType.LessThanOrEqual),
			OperatorType.GreaterThanOrEqual => Exchange(BinaryOperatorType.GreaterThanOrEqual),
			OperatorType.True => Return(new ConditionalExpression(new IdentifierExpression(names[0]), new PrimitiveExpression(false), new PrimitiveExpression(true))),
			_ => MemberStubs.Throw(),
		};
		declaration.Members.InsertAfter(own, added);
		return new RepairChange(RepairEffect.AddsMember, $"The operator {OperatorDeclaration.GetToken(opposite)} is added, because C# only allows it together with {OperatorDeclaration.GetToken(own.OperatorType)}.", [type]);

		BlockStatement Exchange(BinaryOperatorType operation)
		{
			// a < b is the same as b > a, if both parameters have the same type.
			return TypeNames.AreSame(method.Parameters[0].Type, method.Parameters[1].Type)
				? Return(new BinaryOperatorExpression(new IdentifierExpression(names[1]), operation, new IdentifierExpression(names[0])))
				: MemberStubs.Throw();
		}

		static BlockStatement Return(Expression value)
		{
			return new BlockStatement(new ReturnStatement(value));
		}

		static Expression Not(Expression value)
		{
			return new UnaryOperatorExpression(UnaryOperatorType.Not, new ParenthesizedExpression(value));
		}
	}

	private static OperatorType? GetOpposite(OperatorType type)
	{
		return type switch
		{
			OperatorType.Equality => OperatorType.Inequality,
			OperatorType.Inequality => OperatorType.Equality,
			OperatorType.LessThan => OperatorType.GreaterThan,
			OperatorType.GreaterThan => OperatorType.LessThan,
			OperatorType.LessThanOrEqual => OperatorType.GreaterThanOrEqual,
			OperatorType.GreaterThanOrEqual => OperatorType.LessThanOrEqual,
			OperatorType.True => OperatorType.False,
			OperatorType.False => OperatorType.True,
			_ => null,
		};
	}
}
