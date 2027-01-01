using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Marks a body in the syntax tree that <see cref="EmptyBodyRepair"/> has made.
/// </summary>
internal sealed class EmptiedBody
{
	private static readonly EmptiedBody Mark = new();

	private EmptiedBody()
	{
	}

	/// <summary>
	/// Marks a body.
	/// </summary>
	public static void Set(BlockStatement body)
	{
		body.AddAnnotation(Mark);
	}

	/// <summary>
	/// Whether a body is empty because of a repair.
	/// </summary>
	public static bool Is(BlockStatement? body)
	{
		return body?.Annotation<EmptiedBody>() is not null;
	}
}
