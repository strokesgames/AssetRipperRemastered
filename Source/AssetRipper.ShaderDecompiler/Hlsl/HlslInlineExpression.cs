using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The HLSL expression of an inlined instruction (see <see cref="UsilInstruction.IsInlined"/>), as the writer wrote it at
/// the instruction's place, for the operand that reads it.
/// </summary>
/// <param name="text">The expression, as the instruction's writer would assign it.</param>
/// <param name="kind">The type of the expression.</param>
/// <param name="components">The destination components of the instruction, in the order of the expression's components.</param>
/// <param name="width">The number of components of the expression: 1 for a scalar that the assignment broadcasts.</param>
internal sealed class HlslInlineExpression(string text, UsilValueKind kind, int[] components, int width)
{
	/// <summary>
	/// The expression.
	/// </summary>
	public string Text { get; } = text;

	/// <summary>
	/// The type of the expression.
	/// </summary>
	public UsilValueKind Kind { get; } = kind;

	/// <summary>
	/// The destination components of the instruction, in the order of the expression's components.
	/// </summary>
	public int[] Components { get; } = components;

	/// <summary>
	/// The number of components of the expression.
	/// </summary>
	public int Width { get; } = width;

	/// <summary>
	/// How many times the expression was written. The writer checks that every inlined expression is written exactly
	/// once, otherwise it writes the function again without inlining.
	/// </summary>
	public int Writes { get; set; }

	/// <summary>
	/// Whether a read asked for a component the instruction does not write, which makes the function fall back to the
	/// form without inlining.
	/// </summary>
	public bool Invalid { get; set; }
}
