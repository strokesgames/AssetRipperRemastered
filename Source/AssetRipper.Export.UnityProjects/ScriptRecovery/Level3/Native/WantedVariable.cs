namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A variable that a block should find when it starts.
/// </summary>
/// <remarks>
/// A place on the stack becomes a variable when its address is passed to a method for the first time. If that happens in a loop or in a
/// <c>try</c> block, the variable of the source is already there before.
/// </remarks>
/// <param name="Address">The address of the first instruction of the block.</param>
/// <param name="Variable">The place.</param>
internal sealed record WantedVariable(ulong Address, StackVariable Variable);
