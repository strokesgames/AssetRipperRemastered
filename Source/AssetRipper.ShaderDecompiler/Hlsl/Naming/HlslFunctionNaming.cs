using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// The readable names of one entry function's variables, as <see cref="UShaderFunctionToHlsl"/> writes them.
/// </summary>
/// <param name="Locals">The locals declared at the top of the function, in place of the program's own.</param>
/// <param name="Declarations">The instructions that declare their destination where they first write it, with its type,
/// such as <c>float3</c>.</param>
/// <param name="InitializeResult">Whether the result struct starts zeroed, because some outputs are written to its members
/// directly instead of through output registers that start at zero.</param>
internal sealed record class HlslFunctionNaming(
	IReadOnlyList<UsilLocal> Locals,
	IReadOnlyDictionary<UsilInstruction, string> Declarations,
	bool InitializeResult);
