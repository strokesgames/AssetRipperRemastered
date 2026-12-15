namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// The sub-programs of one pass for the selected platform, and the variants built from them.
/// </summary>
/// <param name="SubPrograms">Every distinct sub-program found for the platform.</param>
/// <param name="Variants">The keyword variants, each pairing the stages that belong together.</param>
internal sealed record class ShaderPassPrograms(IReadOnlyList<ShaderSubProgramReference> SubPrograms, IReadOnlyList<ShaderPassVariant> Variants);
