using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Tells the compiler to use a library of the editor's class library that Unity does not use by itself, such as <c>Mono.Security.dll</c>.
/// </summary>
/// <remarks>
/// A game that was made with such a library had it among its assets, or the same <c>csc.rsp</c> that this repair writes.
/// </remarks>
internal sealed class FrameworkLibraryRepair : IScriptRepair
{
	public string Name => "FrameworkLibrary";

	public RepairLevel Level => RepairLevel.Reference;

	public bool Handles(string code)
	{
		return code is "CS0103" or "CS0234" or "CS0246";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		string? wanted = path.OfType<UsingDeclaration>().FirstOrDefault()?.Namespace ?? RepairNodes.GetTypeName(path)?.Type.FullName;
		if (wanted is null || place.Context.FindLibrary(wanted) is not { } library)
		{
			return null;
		}
		string? description = ProjectReferences.Add(place.Context, place.Script.Assembly, library, true);
		return description is null ? null : new RepairChange(RepairEffect.SameCode, description, []);
	}
}
