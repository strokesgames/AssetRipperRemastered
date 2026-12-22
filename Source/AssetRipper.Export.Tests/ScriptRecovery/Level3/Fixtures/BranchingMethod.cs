using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// A method whose meaning has several blocks, with its machine code.
/// </summary>
/// <param name="Sample">The meaning of the machine code and the IL.</param>
/// <param name="Assemble">Writes the machine code for the platform of a binary.</param>
internal sealed record BranchingMethod(ProofSample Sample, Action<Assembler, SampleBinary> Assemble);
