using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Takes a part of a declaration or a whole member out of a script and leaves it as a comment.
/// </summary>
internal static class CommentedCode
{
	/// <summary>
	/// How the export formats scripts.
	/// </summary>
	private static readonly CSharpFormattingOptions Formatting = new DecompilerSettings().CSharpFormattingOptions;

	/// <summary>
	/// The code of a node as the export writes it.
	/// </summary>
	public static string GetCode(AstNode node)
	{
		return node.ToString(Formatting);
	}

	/// <summary>
	/// Adds comments in front of a declaration.
	/// </summary>
	/// <param name="declaration">The declaration that stays.</param>
	/// <param name="reason">What does not compile.</param>
	/// <param name="message">The error.</param>
	/// <param name="code">The code that is gone.</param>
	public static void AddInFrontOf(EntityDeclaration declaration, string reason, CompilerMessage message, string code)
	{
		foreach (Comment comment in SourceComment.Create(reason, message, "The recovered code", code))
		{
			declaration.AddLeadingTrivia(comment);
		}
	}

	/// <summary>
	/// Removes a member of a type. Comments take its place.
	/// </summary>
	public static void Remove(EntityDeclaration member, CompilerMessage message)
	{
		TypeDeclaration type = (TypeDeclaration)member.Parent!;
		EntityDeclaration? next = member.NextSibling as EntityDeclaration;
		EntityDeclaration? previous = member.PrevSibling as EntityDeclaration;
		// The member can have comments itself, for example those of a member in front of it that is gone too.
		Trivia[] leading = [.. member.LeadingTrivia];
		Trivia[] trailing = [.. member.TrailingTrivia];
		foreach (Trivia trivia in leading.Concat(trailing))
		{
			trivia.Remove();
		}
		IReadOnlyList<Comment> comments = SourceComment.Create("The project does not compile with this member", message, "The recovered code", GetCode(member));
		member.Remove();

		List<Trivia> all = [.. leading, .. comments, .. trailing];
		if (next is not null)
		{
			all.Reverse();
			all.ForEach(next.PrependLeadingTrivia);
		}
		else if (previous is not null)
		{
			all.ForEach(previous.AddTrailingTrivia);
		}
		else
		{
			// The type is empty now, and nothing in it can have a comment.
			all.ForEach(type.AddLeadingTrivia);
		}
	}
}
