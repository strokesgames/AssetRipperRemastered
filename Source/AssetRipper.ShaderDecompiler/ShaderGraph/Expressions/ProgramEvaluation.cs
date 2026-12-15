using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// What a program computes, as expressions of its inputs: the value of every output register lane and the conditions under
/// which it discards the fragment.
/// </summary>
/// <param name="program">The evaluated program.</param>
internal sealed class ProgramEvaluation(UShaderProgram program)
{
	/// <summary>
	/// The evaluated program.
	/// </summary>
	public UShaderProgram Program { get; } = program;

	/// <summary>
	/// The output registers by number; a lane is null when the program never writes it.
	/// </summary>
	public Dictionary<int, SgExpression?[]> Outputs { get; } = [];

	/// <summary>
	/// The conditions under which the program discards; null means unconditionally.
	/// </summary>
	public List<SgExpression?> Discards { get; } = [];

	/// <summary>
	/// Whether the program returns early under a condition, which makes the outputs written later conditional.
	/// </summary>
	public bool HasConditionalReturn { get; set; }

	/// <summary>
	/// Whether the program has instructions the converter could not translate.
	/// </summary>
	public bool HasUnsupportedInstructions { get; set; }

	/// <summary>
	/// The lanes of the output with the semantic <paramref name="semanticName"/> and index <paramref name="semanticIndex"/>, or null.
	/// </summary>
	public SgExpression?[]? GetOutput(string semanticName, int semanticIndex)
	{
		foreach (UsilInputOutput output in Program.Outputs)
		{
			if (string.Equals(output.SemanticName, semanticName, StringComparison.OrdinalIgnoreCase) && output.SemanticIndex == semanticIndex
				&& output.Register >= 0 && Outputs.TryGetValue(output.Register, out SgExpression?[]? lanes))
			{
				SgExpression?[] result = new SgExpression?[output.ComponentCount];
				int first = output.FirstComponent;
				for (int i = 0; i < result.Length; i++)
				{
					result[i] = lanes[first + i];
				}
				return result;
			}
		}
		return null;
	}
}
