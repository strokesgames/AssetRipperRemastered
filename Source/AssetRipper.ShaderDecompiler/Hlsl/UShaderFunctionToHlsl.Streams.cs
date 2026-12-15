using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes the stream instructions of geometry shaders.
/// </summary>
internal sealed partial class UShaderFunctionToHlsl
{
	/// <summary>
	/// Writes an emit or cut as the statements of its stream in <see cref="HlslFunctionInterface.Streams"/>.
	/// </summary>
	/// <remarks>
	/// The emit statements copy the output registers into the stream's vertex struct and append it, which is what a DXBC
	/// emit does with the values the output registers hold at that point.
	/// </remarks>
	private void WriteStreamInstruction(UsilInstruction inst)
	{
		int stream = inst.SrcOperands.Count > 0 && inst.SrcOperands[0].ImmInt.Length > 0 ? inst.SrcOperands[0].ImmInt[0] : 0;
		HlslStreamOutput? output = functionInterface.Streams?.FirstOrDefault(s => s.Index == stream);
		if (output is null)
		{
			UnhandledInstructions.Add(inst.ToString());
			AppendLine($"// ERROR: no output stream {stream} for this instruction: {inst}");
			return;
		}
		if (inst.InstructionType is UsilInstructionType.EmitVertex or UsilInstructionType.EmitVertexThenCut)
		{
			foreach (string line in output.EmitStatements)
			{
				AppendLine($"{CommentString(inst)}{line}");
			}
		}
		if (inst.InstructionType is UsilInstructionType.CutPrimitive or UsilInstructionType.EmitVertexThenCut)
		{
			AppendLine($"{CommentString(inst)}{output.CutStatement}");
		}
	}
}
