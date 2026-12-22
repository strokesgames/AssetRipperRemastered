namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A native function whose role is proven.
/// </summary>
/// <param name="Address">The address that is called, which may be a jump to the function itself.</param>
/// <param name="Role">What the function does.</param>
/// <param name="NeverReturns">
/// Whether the function certainly does not return, which is proven on its own from the code of the function. A role alone does not
/// imply it, because a wrong role would then hide the code behind the call.
/// </param>
internal sealed record RuntimeHelper(ulong Address, HelperRole Role, bool NeverReturns);
