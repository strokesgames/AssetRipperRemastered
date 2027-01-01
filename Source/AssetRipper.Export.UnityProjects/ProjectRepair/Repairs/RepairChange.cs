using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// What a repair has changed.
/// </summary>
/// <param name="Effect">What that does to the code of the game.</param>
/// <param name="Description">One sentence for the report.</param>
/// <param name="Members">The members whose code changed. There is at least one if the change takes code away.</param>
internal sealed record RepairChange(RepairEffect Effect, string Description, IReadOnlyList<IEntity> Members);
