using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Turns a member into a comment, if nothing needs it.
/// </summary>
/// <remarks>
/// Scenes and assets are worth more than a project without errors. So a field that Unity saves, a method that an asset calls and everything
/// that other code uses stays, also if the error stays with it. The same is true for whole types.
/// <para>
/// An override and a member that an interface asks for stay too. Without an override the code still compiles, but the method of the base type
/// runs instead, and nobody would notice.
/// </para>
/// </remarks>
internal sealed class MemberRepair : IScriptRepair
{
	public string Name => "Member";

	public RepairLevel Level => RepairLevel.Member;

	public bool Handles(string code)
	{
		return true;
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath() is not [{ } node, ..]
			|| RepairNodes.GetWholeMember(node) is not { Parent: TypeDeclaration { ClassType: not ClassType.Enum } } member
			|| member is TypeDeclaration or DelegateDeclaration
			|| RepairNodes.GetEntity(member) is not IMember symbol)
		{
			return null;
		}
		IEntity[] parts = [symbol, .. GetAccessors(symbol)];
		if (IsCalledThroughBase(symbol)
			|| parts.Any(place.Context.IsUsed)
			|| parts.OfType<IMethod>().Any(place.Context.IsCalledByAssets)
			|| symbol is IField field && place.Context.IsSavedByUnity(field))
		{
			return null;
		}
		CommentedCode.Remove(member, place.Message);
		return new RepairChange(RepairEffect.RemovesMember, "The member is only a comment now. No other code of the game uses it.", parts);
	}

	/// <summary>
	/// Whether a member is called through a base type or an interface, where nothing names the member itself.
	/// </summary>
	/// <remarks>
	/// A base type that nobody knows can be an interface with this member.
	/// </remarks>
	private static bool IsCalledThroughBase(IMember member)
	{
		return member.IsOverride
			|| member.IsExplicitInterfaceImplementation
			|| member is not IField && member.DeclaringTypeDefinition is { } type && type.GetAllBaseTypes().Any(baseType => baseType.Kind is TypeKind.Unknown
				|| baseType.Kind is TypeKind.Interface && baseType.GetMembers(other => string.Equals(other.Name, member.Name, StringComparison.Ordinal)).Any());
	}

	private static IEnumerable<IMethod> GetAccessors(IMember member)
	{
		return member switch
		{
			IProperty property => new[] { property.Getter, property.Setter }.OfType<IMethod>(),
			IEvent @event => new[] { @event.AddAccessor, @event.RemoveAccessor }.OfType<IMethod>(),
			_ => [],
		};
	}
}
