using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Decodes code that is somewhere else in the image.
/// </summary>
internal sealed class MovedInstructionReader : InstructionReader
{
	private readonly InstructionReader reader;
	private readonly HandlerPart part;

	/// <param name="processor">The processor that the code is for.</param>
	/// <param name="part">The code.</param>
	public MovedInstructionReader(NativeProcessor processor, HandlerPart part)
	{
		reader = Create(processor, part.Bytes, part.Range.Start);
		this.part = part;
	}

	/// <inheritdoc/>
	public override NativeInstruction? Read(ulong address)
	{
		return reader.Read(address - part.Distance) is { } original ? new MovedInstruction(original, part) : null;
	}
}
