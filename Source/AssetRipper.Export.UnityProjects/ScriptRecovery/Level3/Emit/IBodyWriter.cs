namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes the IL of a plan.
/// </summary>
/// <remarks>
/// Produced and consumed by the emission part. The writer makes no decisions; it knows which instructions compute a term.
/// </remarks>
internal interface IBodyWriter
{
	/// <summary>
	/// Writes a body and the witness for it.
	/// </summary>
	GeneratedBody Write(BodyPlan plan);
}
