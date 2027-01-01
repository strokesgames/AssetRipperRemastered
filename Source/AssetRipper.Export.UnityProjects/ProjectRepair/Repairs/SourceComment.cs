using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.CSharp.Syntax;
using System.Buffers;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Turns text into comments, for code that a repair takes out of a script.
/// </summary>
/// <remarks>
/// For C#, five characters end a line, and with it a comment: CR, LF, U+0085, U+2028 and U+2029. A name or text in a game can have the
/// last three, and what comes behind such a character would be code. So every line gets its own comment.
/// </remarks>
internal static class SourceComment
{
	/// <summary>
	/// How much of a message of the compiler is shown. Some repeat a type with all its arguments several times.
	/// </summary>
	private const int MaximumMessageLength = 300;

	private static readonly SearchValues<char> LineEnds = SearchValues.Create("\r\n\u0085\u2028\u2029");

	/// <summary>
	/// The comments for code that is no longer there.
	/// </summary>
	/// <param name="reason">What does not compile, such as <c>The project does not compile with this body</c>.</param>
	/// <param name="message">The error.</param>
	/// <param name="title">What the code is, such as <c>The recovered code</c>.</param>
	/// <param name="code">The code.</param>
	public static IReadOnlyList<Comment> Create(string reason, CompilerMessage message, string title, string code)
	{
		return [.. Create($"{reason}: {message.Code}: {Cut(message.Text)}"), .. Create($"{title}:"), .. Create(code.TrimEnd())];
	}

	/// <summary>
	/// One comment for each line of a text.
	/// </summary>
	public static IEnumerable<Comment> Create(string text)
	{
		int start = 0;
		while (true)
		{
			int length = text.AsSpan(start).IndexOfAny(LineEnds);
			string line = length < 0 ? text[start..] : text.Substring(start, length);
			// The text begins with a space, because three slashes would begin a comment for documentation.
			yield return new Comment(line.Length == 0 ? "" : $" {line}");
			if (length < 0)
			{
				yield break;
			}
			start += length;
			start += text[start] is '\r' && start + 1 < text.Length && text[start + 1] is '\n' ? 2 : 1;
		}
	}

	private static string Cut(string message)
	{
		if (message.Length <= MaximumMessageLength)
		{
			return message;
		}
		int length = char.IsHighSurrogate(message[MaximumMessageLength - 1]) ? MaximumMessageLength - 1 : MaximumMessageLength;
		return $"{message[..length]}...";
	}
}
