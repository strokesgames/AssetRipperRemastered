using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Marks a statement or member, so that it can be recognized when the compiler reports something there again.
/// </summary>
/// <remarks>
/// Lines move when a file changes, and a copy of a syntax tree has other nodes. A mark is an annotation, and all copies of a node share
/// its annotations.
/// </remarks>
internal sealed class PlaceMark
{
	/// <summary>
	/// The mark of a node. It gets one if it has none.
	/// </summary>
	public static PlaceMark Of(AstNode node)
	{
		PlaceMark? mark = node.Annotation<PlaceMark>();
		if (mark is null)
		{
			mark = new();
			node.AddAnnotation(mark);
		}
		return mark;
	}
}
