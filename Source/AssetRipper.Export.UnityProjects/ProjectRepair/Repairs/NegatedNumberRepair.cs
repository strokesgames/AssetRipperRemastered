using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.Scripts;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes <c>-x</c> where the decompiler wrote <c>0f - x</c>, see <see cref="NegatedNumberTransform"/>.
/// </summary>
/// <remarks>
/// For a zero these are two numbers, and C# has nothing against either of them. The export writes the scripts of IL2CPP games on Level 3 like
/// that already, but not those of other games.
/// </remarks>
internal sealed class NegatedNumberRepair : IScriptRepair
{
	public string Name => "NegatedNumber";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code) => code is CompilerMessage.NoError;

	public RepairChange? TryRepair(RepairPlace place)
	{
		return RepairNodes.GetDeclaration(place.Node) is { } declaration && NegatedNumberTransform.Run(declaration)
			? new RepairChange(RepairEffect.SameCode, "-x is written in place of 0 - x, which is another number if x is zero.", RepairNodes.GetEntities(declaration))
			: null;
	}
}
