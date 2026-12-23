namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A <c>try</c> block or one of its handlers, as something that contains instructions.
/// </summary>
/// <param name="Region">The number of the <c>try</c> block.</param>
/// <param name="Clause">The number of the handler, or <see cref="Block"/> for the block itself.</param>
internal readonly record struct IlPart(int Region, int Clause)
{
	/// <summary>
	/// Stands for the <c>try</c> block.
	/// </summary>
	public const int Block = -1;

	/// <summary>
	/// Whether it is the <c>try</c> block and not a handler.
	/// </summary>
	public bool IsBlock => Clause == Block;
}
