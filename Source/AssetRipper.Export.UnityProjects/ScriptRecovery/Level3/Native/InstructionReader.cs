using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Decodes the instructions in a range of bytes. It is not safe to share between threads.
/// </summary>
internal abstract class InstructionReader
{
	/// <summary>
	/// Creates a reader.
	/// </summary>
	/// <param name="processor">The processor that the code is for.</param>
	/// <param name="code">The bytes.</param>
	/// <param name="start">The address of the first byte.</param>
	public static InstructionReader Create(NativeProcessor processor, ImmutableArray<byte> code, ulong start)
	{
		return processor switch
		{
			NativeProcessor.X64 => new X86InstructionReader(code, start),
			NativeProcessor.Arm64 => new Arm64InstructionReader(code, start),
			_ => throw new ArgumentOutOfRangeException(nameof(processor), processor, null),
		};
	}

	/// <summary>
	/// The instruction at an address in the range, or null if the bytes there are none.
	/// </summary>
	public abstract NativeInstruction? Read(ulong address);
}
