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
