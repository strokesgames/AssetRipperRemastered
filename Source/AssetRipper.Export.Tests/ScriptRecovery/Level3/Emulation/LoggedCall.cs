namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A call that left the code of the game.
/// </summary>
/// <param name="Name">What was called.</param>
/// <param name="Arguments">The arguments. For one that is passed by reference, this is the value that is there.</param>
/// <param name="Types">Their types.</param>
/// <param name="State">What the memory of the game was like at that moment. Two runs with the same objects at the same places have the same number.</param>
internal sealed record LoggedCall(string Name, byte[][] Arguments, WitnessType[] Types, ulong State);
