using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Knows the methods whose machine code does nothing, or only returns a constant.
/// </summary>
internal interface IConstantFunctions
{
	/// <summary>
	/// Whether a method does nothing at all but return, with or without a constant.
	/// </summary>
	bool IsConstant(ManagedMethod method);
}
