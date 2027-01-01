using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Removes a base type that only exists in a player, such as <c>System.__Il2CppComObject</c>.
/// </summary>
/// <remarks>
/// IL2CPP gives every class of a COM library this base type. In the source, the class has none.
/// </remarks>
internal sealed class PlayerTypeRepair : IScriptRepair
{
	private const string PlayerTypePrefix = "__Il2Cpp";

	public string Name => "PlayerType";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return code is "CS0234" or "CS0246";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath().OfType<AstType>().LastOrDefault() is not { Parent: TypeDeclaration type } baseType || !type.BaseTypes.Contains(baseType))
		{
			return null;
		}
		string name = baseType.GetResolveResult().Type.Name;
		if (!name.StartsWith(PlayerTypePrefix, StringComparison.Ordinal))
		{
			return null;
		}
		baseType.Remove();
		return new RepairChange(RepairEffect.SameCode, $"The base type {name} is gone, because only a player has it.", RepairNodes.GetEntities(type));
	}
}
