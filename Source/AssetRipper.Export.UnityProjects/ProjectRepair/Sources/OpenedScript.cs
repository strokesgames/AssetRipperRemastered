using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

/// <summary>
/// A script of the project as the syntax tree of the decompiler, in which every name knows what it means.
/// </summary>
/// <param name="assembly">The name of the assembly.</param>
/// <param name="relativePath">The file, relative to the project and with the separator <c>/</c>.</param>
/// <param name="tree">The content.</param>
/// <param name="formatting">How the export formats scripts.</param>
internal sealed class OpenedScript(string assembly, string relativePath, SyntaxTree tree, CSharpFormattingOptions formatting)
{
	/// <summary>
	/// The name of the assembly.
	/// </summary>
	public string Assembly { get; } = assembly;

	/// <summary>
	/// The file, relative to the project and with the separator <c>/</c>.
	/// </summary>
	public string RelativePath { get; } = relativePath;

	/// <summary>
	/// The content. After a change, <see cref="Print"/> gives the new text.
	/// </summary>
	public SyntaxTree Tree { get; set; } = tree;

	/// <summary>
	/// What <see cref="Print"/> gave the last time. It is empty before that.
	/// </summary>
	public string Text { get; private set; } = "";

	/// <summary>
	/// Writes the tree the same way as the export and stores the positions in it.
	/// </summary>
	/// <returns>The text of the file.</returns>
	public string Print()
	{
		using StringWriter writer = new();
		TokenWriter tokens = TokenWriter.CreateWriterThatSetsLocationsInAST(writer, formatting.IndentationString);
		Tree.AcceptVisitor(new CSharpOutputVisitor(tokens, formatting));
		Text = writer.ToString();
		return Text;
	}

	/// <summary>
	/// Finds what is at a position in the text that <see cref="Print"/> gave last.
	/// </summary>
	/// <param name="line">The line, starting at 1.</param>
	/// <param name="column">The column, starting at 1. A tab is one column.</param>
	/// <returns>The innermost node, or null if the position is not inside of the code.</returns>
	public AstNode? Find(int line, int column)
	{
		// The tree itself has no position, only what is in it.
		TextLocation location = new(line, column);
		AstNode? found = null;
		AstNode? next = FindChild(Tree, location);
		while (next is not null)
		{
			found = next;
			next = FindChild(found, location);
		}
		return found;
	}

	/// <remarks>
	/// The compiler reports something that is missing directly behind the last thing that is there.
	/// </remarks>
	private static AstNode? FindChild(AstNode node, TextLocation location)
	{
		return node.Children.FirstOrDefault(child => child.Contains(location)) ?? node.Children.FirstOrDefault(child => child.IsInside(location));
	}
}
