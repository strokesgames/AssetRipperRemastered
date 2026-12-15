using System.Text;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// One USIL instruction: an operation, an optional destination and its sources.
/// </summary>
internal sealed class UsilInstruction
{
	/// <summary>
	/// The operation.
	/// </summary>
	public UsilInstructionType InstructionType { get; set; }

	/// <summary>
	/// The destination, or null for instructions without one.
	/// </summary>
	public UsilOperand? DestOperand { get; set; }

	/// <summary>
	/// The sources.
	/// </summary>
	public List<UsilOperand> SrcOperands { get; set; } = [];

	/// <summary>
	/// Whether the result is clamped to [0, 1].
	/// </summary>
	public bool Saturate { get; set; }

	/// <summary>
	/// Whether the instruction is written commented out.
	/// </summary>
	public bool Commented { get; set; }

	/// <summary>
	/// Whether the operation works on integers.
	/// </summary>
	public bool IsIntVariant { get; set; }

	/// <summary>
	/// Whether the integer operation is unsigned.
	/// </summary>
	public bool IsIntUnsigned { get; set; }

	/// <summary>
	/// The signed texel offset of sampling and load instructions, or null.
	/// </summary>
	public int[]? TexelOffset { get; set; }

	/// <summary>
	/// Whether a sample reads a normal map that the program expects in RGB form, so that the texel goes through
	/// <see cref="Hlsl.NormalMapUnpacking"/>.
	/// </summary>
	public bool ConvertsNormalMapToRgb { get; set; }

	/// <summary>
	/// The function an <see cref="UsilInstructionType.Intrinsic"/> or <see cref="UsilInstructionType.UavAtomic"/>
	/// instruction calls.
	/// </summary>
	public UsilIntrinsic? Intrinsic { get; set; }

	/// <summary>
	/// Whether an <see cref="UsilInstructionType.IfTrue"/> or <see cref="UsilInstructionType.IfFalse"/> stands for a conditional
	/// break or continue (<c>breakc</c>, <c>continuec</c>) and is written with <c>[flatten]</c>.
	/// </summary>
	/// <remarks>
	/// The compiler writes <c>if (c) { break; }</c> as <c>if</c>, <c>break</c> and <c>endif</c>, but with <c>[flatten]</c> as the
	/// single conditional instruction of the original program.
	/// </remarks>
	public bool IsConditionalJump { get; set; }

	/// <summary>
	/// Whether an <see cref="UsilInstructionType.IfTrue"/> or <see cref="UsilInstructionType.IfFalse"/> was a branch in the
	/// original program and is written with <c>[branch]</c>.
	/// </summary>
	/// <remarks>
	/// Without the attribute the compiler may flatten a short <c>if</c> or <c>if</c>/<c>else</c> into conditional moves, so
	/// the recompiled program would evaluate both sides where the original branched.
	/// </remarks>
	public bool IsBranch { get; set; }

	/// <summary>
	/// The local variable that holds the element of an append or consume buffer, for the instructions of an append or
	/// consume group, or null. The stores and loads of the group access this local instead of the buffer.
	/// </summary>
	public string? ElementLocal { get; set; }

	/// <summary>
	/// Whether the value is written as an expression inside the one operand that reads it (see
	/// <see cref="UsilOperand.InlinedDefinition"/>) instead of as an assignment, see <see cref="Readability.UsilExpressionFolder"/>.
	/// </summary>
	public bool IsInlined { get; set; }

	/// <inheritdoc/>
	public override string ToString()
	{
		StringBuilder sb = new();
		sb.Append(InstructionType.ToString());
		if (Intrinsic is not null)
		{
			sb.Append(' ');
			sb.Append(Intrinsic.Name);
		}
		sb.Append(' ');
		if (Saturate)
		{
			sb.Append("saturate(");
		}
		if (DestOperand is not null)
		{
			sb.Append(DestOperand.ToString());
			if (SrcOperands.Count > 0)
			{
				sb.Append(", ");
			}
		}
		sb.Append(string.Join(", ", SrcOperands));
		if (Saturate)
		{
			sb.Append(')');
		}
		return sb.ToString();
	}

	/// <summary>
	/// Whether the instruction is a comparison.
	/// </summary>
	public bool IsComparisonType()
	{
		return InstructionType is UsilInstructionType.Equal
			or UsilInstructionType.NotEqual
			or UsilInstructionType.LessThan
			or UsilInstructionType.LessThanOrEqual
			or UsilInstructionType.GreaterThan
			or UsilInstructionType.GreaterThanOrEqual;
	}

	/// <summary>
	/// Whether the instruction samples a texture through a sampler.
	/// </summary>
	public bool IsSampleType()
	{
		return InstructionType is UsilInstructionType.Sample
			or UsilInstructionType.SampleComparison
			or UsilInstructionType.SampleLOD
			or UsilInstructionType.SampleLODBias
			or UsilInstructionType.SampleComparisonLODZero
			or UsilInstructionType.SampleDerivative;
	}
}
