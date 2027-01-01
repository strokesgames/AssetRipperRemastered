using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// A file that the repair changes, with copies from before each round in which it changed.
/// </summary>
internal sealed class FileHistory
{
	private readonly List<Copy> copies;

	/// <param name="path">The file, relative to the project.</param>
	/// <param name="assembly">The assembly that it belongs to, or null for a file of the whole project.</param>
	/// <param name="script">The script, or null for a file that is no script.</param>
	/// <param name="text">The content of a file that is no script. It is empty if there was no such file.</param>
	public FileHistory(string path, string? assembly, OpenedScript? script, string text)
	{
		Path = path;
		Assembly = assembly;
		Script = script;
		Text = text;
		copies = [];
	}

	/// <summary>
	/// The file, relative to the project.
	/// </summary>
	public string Path { get; }

	/// <summary>
	/// The assembly that it belongs to, or null for a file of the whole project.
	/// </summary>
	public string? Assembly { get; }

	/// <summary>
	/// The script, or null for a file that is no script.
	/// </summary>
	public OpenedScript? Script { get; }

	/// <summary>
	/// The content now.
	/// </summary>
	public string Text { get; private set; }

	/// <summary>
	/// Keeps the content from before a round, unless something of that round is kept already.
	/// </summary>
	/// <param name="round">The round.</param>
	/// <param name="before">What <see cref="Save"/> gave before the change.</param>
	public void Keep(int round, SavedFile before)
	{
		if (copies.Count == 0 || copies[^1].Round < round)
		{
			copies.Add(new Copy(round, before.Tree, before.Text));
		}
	}

	/// <summary>
	/// Takes over the changes: the tree is printed, or the text of a file that is no script is replaced.
	/// </summary>
	/// <param name="text">The new text of a file that is no script.</param>
	public void Update(string? text = null)
	{
		Text = Script?.Print() ?? text ?? Text;
	}

	/// <summary>
	/// Goes back to how the file was before a round. If it has not changed since then, it stays as it is.
	/// </summary>
	public void ReturnTo(int round)
	{
		int index = copies.FindIndex(copy => copy.Round >= round);
		if (index >= 0)
		{
			Copy copy = copies[index];
			copies.RemoveRange(index, copies.Count - index);
			SetContent(copy.Tree, copy.Text);
		}
	}

	/// <summary>
	/// Remembers the content and all copies.
	/// </summary>
	public SavedFile Save() => new(CloneTree(), Text, [.. copies]);

	/// <summary>
	/// Goes back to what <see cref="Save"/> gave.
	/// </summary>
	public void Restore(SavedFile saved)
	{
		copies.Clear();
		copies.AddRange(saved.Copies);
		SetContent(saved.Tree, saved.Text);
	}

	private SyntaxTree? CloneTree() => (SyntaxTree?)Script?.Tree.Clone();

	private void SetContent(SyntaxTree? tree, string text)
	{
		Text = text;
		if (Script is not null && tree is not null)
		{
			// The copy stays as it is, because a saved state can have it too.
			Script.Tree = (SyntaxTree)tree.Clone();
			Script.Print();
		}
	}

	/// <param name="Round">The round after which the content was another one.</param>
	/// <param name="Tree">The content of a script. Nobody changes it.</param>
	/// <param name="Text">The content as text.</param>
	internal sealed record Copy(int Round, SyntaxTree? Tree, string Text);

	/// <param name="Tree">The content of a script. Nobody changes it.</param>
	/// <param name="Text">The content as text.</param>
	/// <param name="Copies">The copies from before each round.</param>
	internal sealed record SavedFile(SyntaxTree? Tree, string Text, IReadOnlyList<Copy> Copies);
}
