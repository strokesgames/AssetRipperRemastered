using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// How a piece of IL ended.
/// </summary>
/// <param name="Kind">The way it ended.</param>
/// <param name="Value">The return value with the width of the return type, the exception object, or null.</param>
/// <param name="Instruction">The index of the instruction that ended it, or of the cut point that was reached.</param>
internal sealed record IlExit(IlExitKind Kind, Term? Value, int Instruction)
{
	/// <summary>
	/// Where an exception goes, or null if it leaves the method.
	/// </summary>
	public ExceptionWay? Way { get; init; }
}
