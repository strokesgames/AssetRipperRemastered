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
/// <param name="InlinedLocals">The locals declared at the top of the function when the values marked for inlining are
/// written inside the expressions that read them (see <see cref="UsilInstruction.IsInlined"/>), or null when they are the
/// same as <paramref name="Locals"/>.</param>
/// <param name="InlinedDeclarations">The instructions that declare their destination in that form, or null when they are
/// the same as <paramref name="Declarations"/>.</param>
/// <remarks>
/// An inlined value has no statement of its own, so neither its write nor the read that takes it as an expression appears
/// in the text: a variable is declared where it is first written by a statement, and a variable that only inlined values
/// held is not declared at all. The writer falls back to writing every value as a statement when an expression cannot be
/// written exactly once, and then uses <paramref name="Locals"/> and <paramref name="Declarations"/>.
/// </remarks>
internal sealed record class HlslFunctionNaming(
	IReadOnlyList<UsilLocal> Locals,
	IReadOnlyDictionary<UsilInstruction, string> Declarations,
	bool InitializeResult,
	IReadOnlyList<UsilLocal>? InlinedLocals = null,
	IReadOnlyDictionary<UsilInstruction, string>? InlinedDeclarations = null)
{
	/// <summary>
	/// The locals declared at the top of the function, with or without inlined values.
	/// </summary>
	public IReadOnlyList<UsilLocal> GetLocals(bool inlined)
	{
		return inlined ? InlinedLocals ?? Locals : Locals;
	}

	/// <summary>
	/// The instructions that declare their destination where they first write it, with or without inlined values.
	/// </summary>
	public IReadOnlyDictionary<UsilInstruction, string> GetDeclarations(bool inlined)
	{
		return inlined ? InlinedDeclarations ?? Declarations : Declarations;
	}
}
