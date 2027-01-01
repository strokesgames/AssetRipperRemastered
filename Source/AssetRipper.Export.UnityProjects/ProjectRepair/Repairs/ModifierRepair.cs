using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using Attribute = ICSharpCode.Decompiler.CSharp.Syntax.Attribute;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Changes a modifier that forbids what the code of the game does: the access of a type, <c>readonly</c>, <c>override</c> or unsafe code.
/// </summary>
/// <remarks>
/// They only mean something to the compiler. An obfuscator, the native compiler and a newer editor all lead to such errors.
/// </remarks>
internal sealed class ModifierRepair : IScriptRepair
{
	private const string Obsolete = "Obsolete";
	private const string NonSerialized = "NonSerialized";
	private const string UnityObject = "UnityEngine.Object";

	public string Name => "Modifier";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return IsAccessCode(code) || code is "CS0115" or "CS0191" or "CS0192" or "CS0198" or "CS0199" or "CS0227" or "CS0619" or "CS1648" or "CS1649" or "CS1650" or "CS1651" or "CS8340" or "CS8341";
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
			"CS0115" => RemoveOverride(place, path[0]),
			"CS0227" => ProjectReferences.AllowUnsafeCode(place.Context, place.Script.Assembly) is { } description ? new RepairChange(RepairEffect.SameCode, description, []) : null,
			"CS0619" => MarkAsObsolete(path[0]),
			"CS8340" or "CS8341" => RemoveReadOnlyFromType(path[0]),
			{ } code when IsAccessCode(code) => WidenAccess(place, path[0]),
			_ => RemoveReadOnlyFromField(place, path),
		};
	}

	/// <summary>
	/// The errors about something that is less accessible than what uses it.
	/// </summary>
	private static bool IsAccessCode(string code)
	{
		return code.Length == 6 && code.StartsWith("CS00", StringComparison.Ordinal) && string.CompareOrdinal(code, "CS0050") >= 0 && string.CompareOrdinal(code, "CS0061") <= 0;
	}

	/// <summary>
	/// The type becomes as visible as the member that shows it. If it is declared in another file, nothing is changed.
	/// </summary>
	private static RepairChange? WidenAccess(RepairPlace place, AstNode node)
	{
		if (RepairNodes.GetWholeMember(node) is not { } member || CompilerText.GetNames(place.Message.Text) is not [{ } hidden, ..])
		{
			return null;
		}
		Modifiers wanted = GetVisibility(member);
		IEnumerable<AstNode> header = member is TypeDeclaration type ? type.BaseTypes : member.Children.Where(child => child is AstType or ParameterDeclaration);
		foreach (ITypeDefinition definition in header.SelectMany(child => child.DescendantsAndSelf).OfType<AstType>().Select(written => written.GetResolveResult().Type.GetDefinition()).OfType<ITypeDefinition>().Distinct())
		{
			if (!CompilerText.IsSameType(hidden, CompilerNames.GetType(definition)))
			{
				continue;
			}
			EntityDeclaration? declaration = place.Script.Tree.Descendants.OfType<EntityDeclaration>().FirstOrDefault(d => d is TypeDeclaration or DelegateDeclaration && definition.Equals(d.GetSymbol()));
			if (declaration is null || declaration.HasModifier(Modifiers.Public) || GetVisibility(declaration) == wanted)
			{
				return null;
			}
			declaration.Modifiers = (declaration.Modifiers & ~Modifiers.VisibilityMask) | wanted;
			return new RepairChange(RepairEffect.SameCode, $"{definition.Name} is as visible as {member.Name}, which shows it.", RepairNodes.GetEntities(declaration));
		}
		return null;
	}

	private static Modifiers GetVisibility(EntityDeclaration declaration)
	{
		Modifiers visibility = declaration.Modifiers & Modifiers.VisibilityMask;
		// Members of interfaces have no modifier and are public.
		return visibility is not Modifiers.None ? visibility : declaration.Parent is TypeDeclaration { ClassType: ClassType.Interface } ? Modifiers.Public : Modifiers.Private;
	}

	/// <summary>
	/// The native compiler puts code of a constructor into other methods, and then those write the field.
	/// </summary>
	private static RepairChange? RemoveReadOnlyFromField(RepairPlace place, IReadOnlyList<AstNode> path)
	{
		IField? field = path.TakeWhile(node => node is not Statement).OfType<Expression>()
			.SelectMany(expression => expression.DescendantsAndSelf.OfType<Expression>())
			.Select(expression => expression.GetSymbol())
			.OfType<IField>()
			.FirstOrDefault(symbol => symbol.IsReadOnly);
		if (field is null || place.Script.Tree.Descendants.OfType<FieldDeclaration>().FirstOrDefault(d => field.MemberDefinition.Equals(d.GetSymbol())) is not { } declaration || !declaration.HasModifier(Modifiers.Readonly))
		{
			return null;
		}
		declaration.Modifiers &= ~Modifiers.Readonly;
		string text = $"The field {field.Name} is no longer readonly, because code outside of a constructor stores a value in it.";
		if (IsOfferedToUnity(field.MemberDefinition))
		{
			declaration.Attributes.Add(new AttributeSection(new Attribute(TypeNames.CreateSystemType(NonSerialized))));
			text += " Unity does not save readonly fields, so it is marked as one that is not saved. Other programs that save objects leave it out now too.";
		}
		return new RepairChange(RepairEffect.SameCode, text, [field.MemberDefinition]);
	}

	/// <summary>
	/// Whether Unity would save a field if it was not readonly. A field without a value would then get an object, and a copy of the component would
	/// get a copy of the value.
	/// </summary>
	/// <remarks>
	/// Unity only saves the fields of its own objects and of types that are marked as serializable. Everywhere else the attribute would only
	/// change what other programs see.
	/// </remarks>
	private static bool IsOfferedToUnity(IEntity field)
	{
		return !field.IsStatic
			&& field.DeclaringTypeDefinition is { } owner
			&& (owner.HasAttribute(KnownAttribute.Serializable) || owner.GetNonInterfaceBaseTypes().Any(type => type.FullName == UnityObject))
			&& !field.HasAttribute(KnownAttribute.NonSerialized)
			&& (field.Accessibility is Accessibility.Public || field.GetAttributes().Any(attribute => attribute.AttributeType is { Namespace: "UnityEngine", Name: "SerializeField" or "SerializeReference" }));
	}

	private static RepairChange? RemoveReadOnlyFromType(AstNode node)
	{
		if (RepairNodes.GetType(node) is not { } type || !type.Declaration.HasModifier(Modifiers.Readonly))
		{
			return null;
		}
		type.Declaration.Modifiers &= ~Modifiers.Readonly;
		return new RepairChange(RepairEffect.SameCode, $"The structure {type.Definition.Name} is no longer readonly, because one of its members can change.", [type.Definition]);
	}

	/// <summary>
	/// C# allows everything obsolete inside of something that is obsolete itself. The code still does what it did in the game.
	/// </summary>
	private static RepairChange? MarkAsObsolete(AstNode node)
	{
		if (RepairNodes.GetWholeMember(node) is not { } member || member.Attributes.SelectMany(section => section.Attributes).Any(attribute => attribute.Type.ToString().Contains(Obsolete, StringComparison.Ordinal)))
		{
			return null;
		}
		member.Attributes.Add(new AttributeSection(new Attribute(TypeNames.CreateSystemType(Obsolete))));
		return new RepairChange(RepairEffect.SameCode, $"{member.Name} is marked as obsolete, because it uses something that the editor calls obsolete.", RepairNodes.GetEntities(member));
	}

	/// <summary>
	/// Whether a type or one of its base types has a member with the same name and as many parameters.
	/// </summary>
	private static bool HasMember(ITypeDefinition type, IMember member)
	{
		return type.GetMembers(other => string.Equals(other.Name, member.Name, StringComparison.Ordinal))
			.Any(other => (other as IParameterizedMember)?.Parameters.Count == (member as IParameterizedMember)?.Parameters.Count);
	}

	/// <summary>
	/// The method overrides one of Unity that the version of the editor does not have.
	/// </summary>
	/// <remarks>
	/// If the base method is in a script of the game, something else is wrong, and without <c>override</c> nobody would call this method.
	/// </remarks>
	private static RepairChange? RemoveOverride(RepairPlace place, AstNode node)
	{
		if (RepairNodes.GetWholeMember(node) is not { } declaration || !declaration.HasModifier(Modifiers.Override) || RepairNodes.GetEntity(declaration) is not IMember member)
		{
			return null;
		}
		if (InheritanceHelper.GetBaseMember(member) is { } overridden
			&& (overridden.DeclaringTypeDefinition is not { } owner
				|| place.Context.FindEditorType(owner.FullTypeName) is not { } editorType
				|| HasMember(editorType, member)))
		{
			return null;
		}
		bool isSealed = declaration.HasModifier(Modifiers.Sealed) || member.DeclaringTypeDefinition is { IsSealed: true };
		declaration.Modifiers = (declaration.Modifiers & ~(Modifiers.Override | Modifiers.Sealed)) | (isSealed ? Modifiers.None : Modifiers.Virtual);
		return new RepairChange(RepairEffect.SameCode, $"{member.Name} no longer overrides a member of the base type, because the editor does not have it.", [member]);
	}
}
