using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Compares a recovered body with the original one from a Mono build of the same source.
/// </summary>
/// <remarks>
/// Produced by the proof part and used only for validation. It evaluates both bodies to terms with the evaluator of the checker, and
/// members of the two builds are matched by their full signatures, not by name alone.
/// </remarks>
internal interface IBodyComparer
{
	/// <summary>
	/// Compares two bodies of one method.
	/// </summary>
	/// <param name="method">The method, whose types belong to the recovered build.</param>
	/// <param name="recovered">The recovered body.</param>
	/// <param name="original">The original body.</param>
	/// <param name="detail">What differs or could not be decided, or null.</param>
	BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, out string? detail);
}
