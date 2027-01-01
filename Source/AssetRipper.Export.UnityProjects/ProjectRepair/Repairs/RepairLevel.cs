namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// How much a repair changes, the gentlest first. A level is only used if the ones before it do not help.
/// </summary>
internal enum RepairLevel
{
	/// <summary>
	/// The assembly may use something that it could not see before. No script changes.
	/// </summary>
	Reference,
	/// <summary>
	/// The same code is written in another way.
	/// </summary>
	Spelling,
	/// <summary>
	/// A type or a member is declared in another way, or a missing member is added.
	/// </summary>
	Declaration,
	/// <summary>
	/// The body of one method is only left as a comment.
	/// </summary>
	Body,
	/// <summary>
	/// An attribute or the first value of a field is only left as a comment.
	/// </summary>
	Part,
	/// <summary>
	/// A member is only left as a comment.
	/// </summary>
	Member,
}
