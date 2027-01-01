using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// All repairs that are in effect, in the order in which they were made.
/// </summary>
internal sealed class ChangeList
{
	private List<ScriptChange> changes = [];

	/// <summary>
	/// The repairs.
	/// </summary>
	public IReadOnlyList<ScriptChange> All => changes;

	/// <summary>
	/// Adds repairs that were made now.
	/// </summary>
	public void Add(IEnumerable<ScriptChange> added) => changes.AddRange(added);

	/// <summary>
	/// Forgets the repairs of a file, because it goes back to the text from before a round.
	/// </summary>
	public void RemoveSince(string target, int round) => changes.RemoveAll(change => change.Target == target && change.Round >= round);

	/// <summary>
	/// Replaces everything.
	/// </summary>
	public void Reset(IEnumerable<ScriptChange> all) => changes = [.. all];

	/// <summary>
	/// Finds the repair that was made because of an error which is still there.
	/// </summary>
	/// <param name="key">The place of the error now.</param>
	/// <param name="message">The error. Its line can be another one than before.</param>
	/// <param name="member">The member or file at this place.</param>
	/// <returns>The repair, or null if the error is new.</returns>
	public ScriptChange? FindUseless(PlaceKey key, CompilerMessage message, AstNode member)
	{
		return changes.FindLast(change => change.Message.Code == message.Code && change.Message.Text == message.Text && IsAt(change, key, member));
	}

	/// <summary>
	/// Finds the last gentle repair at a statement.
	/// </summary>
	/// <param name="key">The place of an error in the statement.</param>
	/// <param name="member">The member at this place.</param>
	public ScriptChange? FindGentle(PlaceKey key, AstNode member)
	{
		return key.Statement is null ? null : changes.FindLast(change => change.Level is RepairLevel.Spelling && change.Place.Statement is not null && IsAt(change, key, member));
	}

	private static bool IsAt(ScriptChange change, PlaceKey key, AstNode member)
	{
		return change.Place.File == key.File
			&& change.Place.Member == key.Member
			&& (change.Place.Statement == key.Statement || change.Place.Statement is not null && !HasMark(member, change.Place.Statement));
	}

	/// <summary>
	/// Whether a node has a mark somewhere. A repair can replace a statement, and then only the member is left to recognize the place.
	/// </summary>
	private static bool HasMark(AstNode node, PlaceMark mark)
	{
		return node.DescendantsAndSelf.Any(descendant => descendant.Annotation<PlaceMark>() == mark);
	}
}
