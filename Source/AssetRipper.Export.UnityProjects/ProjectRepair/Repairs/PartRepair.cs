using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using Attribute = ICSharpCode.Decompiler.CSharp.Syntax.Attribute;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Turns one attribute, or the first value of a field, into a comment.
/// </summary>
/// <remarks>
/// The constructors of the type store the first value of a field, so they do something else without it.
/// </remarks>
internal sealed class PartRepair : IScriptRepair
{
	/// <summary>
	/// The attributes that decide what Unity saves. Without them, a scene loses its values.
	/// </summary>
	private static readonly string[] SavingAttributes = ["UnityEngine.SerializeField", "UnityEngine.SerializeReference", "UnityEngine.Serialization.FormerlySerializedAsAttribute", "System.SerializableAttribute", "System.NonSerializedAttribute"];

	public string Name => "Part";

	public RepairLevel Level => RepairLevel.Part;

	public bool Handles(string code)
	{
		return true;
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetWholeMember(path[0]) is not { } member)
		{
			return null;
		}
		if (path.TakeWhile(node => node != member).OfType<Attribute>().LastOrDefault() is { Parent: AttributeSection section } attribute)
		{
			return RemoveAttribute(place, member, section, attribute);
		}
		return path.TakeWhile(node => node != member).LastOrDefault() switch
		{
			VariableInitializer { Initializer: { } value } variable when path.Contains(value) && member is FieldDeclaration && !member.HasModifier(Modifiers.Const) => RemoveValue(place, member, value, () => variable.Initializer = null),
			Expression value when member is PropertyDeclaration property && property.Initializer == value => RemoveValue(place, member, value, () => property.Initializer = null),
			_ => null,
		};
	}

	private static RepairChange? RemoveAttribute(RepairPlace place, EntityDeclaration member, AttributeSection section, Attribute attribute)
	{
		if (SavingAttributes.Contains(attribute.Type.GetResolveResult().Type.FullName, StringComparer.Ordinal))
		{
			return null;
		}
		string target = string.IsNullOrEmpty(section.AttributeTarget) ? "" : $"{section.AttributeTarget}: ";
		string code = $"[{target}{CommentedCode.GetCode(attribute)}]";
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(attribute);
		attribute.Remove();
		if (section.Attributes.Count == 0)
		{
			section.Remove();
		}
		CommentedCode.AddInFrontOf(member, "The project does not compile with this attribute", place.Message, code);
		return new RepairChange(RepairEffect.RemovesPart, $"The attribute {code} is only a comment now.", entities);
	}

	private static RepairChange? RemoveValue(RepairPlace place, EntityDeclaration member, Expression value, Action remove)
	{
		if (RepairNodes.GetEntity(member) is not IMember { DeclaringTypeDefinition: { } type } symbol)
		{
			return null;
		}
		string code = $"{TypeNames.Escape(symbol.Name)} = {CommentedCode.GetCode(value)}";
		remove();
		CommentedCode.AddInFrontOf(member, "The project does not compile with this first value", place.Message, code);
		return new RepairChange(RepairEffect.RemovesPart, $"The first value of {symbol.Name} is only a comment now.", [symbol, .. type.Methods.Where(method => method.IsConstructor && method.IsStatic == symbol.IsStatic && !method.MetadataToken.IsNil)]);
	}
}
