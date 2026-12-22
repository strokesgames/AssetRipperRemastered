using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// A short piece of code to compare with the processor.
/// </summary>
/// <param name="Assemble">Writes the instructions.</param>
/// <param name="UndefinedFlags">
/// The flags that the manual leaves undefined for at least some inputs, as letters: <c>C</c>arry, <c>P</c>arity, <c>Z</c>ero,
/// <c>S</c>ign and <c>O</c>verflow.
/// </param>
/// <param name="IsFloat">Whether it computes floating-point numbers, so that results may differ in the bits of a "not a number".</param>
internal sealed record InstructionSample(Action<Assembler> Assemble, string UndefinedFlags, bool IsFloat);
