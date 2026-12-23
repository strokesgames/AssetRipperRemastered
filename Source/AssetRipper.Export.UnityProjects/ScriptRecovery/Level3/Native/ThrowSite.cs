namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A call that throws or can throw, in code that is not a part of the meaning of the method.
/// </summary>
/// <param name="Call">The call.</param>
/// <param name="State">The state right before it.</param>
internal sealed record ThrowSite(NativeInstruction Call, NativeState State);
