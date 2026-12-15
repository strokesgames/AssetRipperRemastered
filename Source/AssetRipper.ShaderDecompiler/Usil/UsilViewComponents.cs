namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// What the uses of a typed unordered access view show about its component count.
/// </summary>
/// <param name="Evidence">The strongest kind of use.</param>
/// <param name="Count">The largest component count the uses show, from 1 to 4, or 0 when there are none.</param>
internal readonly record struct UsilViewComponents(UsilViewComponentEvidence Evidence, int Count)
{
	/// <summary>
	/// The component count to declare.
	/// </summary>
	public int DeclaredCount => Evidence switch
	{
		UsilViewComponentEvidence.Stores => Math.Clamp(Count, 1, 4),
		UsilViewComponentEvidence.Loads => Count == 1 ? 1 : 4,
		UsilViewComponentEvidence.EqualConstants => 1,
		_ => 4,
	};

	/// <summary>
	/// The evidence of two sets of uses together.
	/// </summary>
	public static UsilViewComponents Combine(UsilViewComponents first, UsilViewComponents second)
	{
		return new UsilViewComponents(first.Evidence > second.Evidence ? first.Evidence : second.Evidence, Math.Max(first.Count, second.Count));
	}
}
