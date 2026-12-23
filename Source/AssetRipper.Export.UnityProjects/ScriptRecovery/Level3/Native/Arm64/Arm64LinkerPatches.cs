using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Finds the instructions that the linker has taken out of a function.
/// </summary>
/// <remarks>
/// Some Cortex-A53 processors can calculate a wrong address if <c>adrp</c> is one of the last two instructions of a page and certain loads
/// and stores follow (erratum 843419). Linkers for Android replace the last of these instructions by a jump. It leads to a copy of the
/// instruction outside of all functions, behind which another jump leads back.
/// </remarks>
internal static class Arm64LinkerPatches
{
	private const int PatchSize = 2 * Arm64Code.Size;

	/// <summary>
	/// The places of the instructions, each with the jump back.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="start">The address of the function.</param>
	/// <param name="code">Its bytes.</param>
	public static ImmutableArray<CodeRange> Find(INativeImage image, ulong start, ReadOnlySpan<byte> code)
	{
		ImmutableArray<CodeRange>.Builder patches = ImmutableArray.CreateBuilder<CodeRange>();
		Span<byte> bytes = stackalloc byte[PatchSize];
		for (int offset = 0; offset + Arm64Code.Size <= code.Length; offset += Arm64Code.Size)
		{
			Arm64Code jump = Decode(start + (ulong)offset, code[offset..]);
			if (jump.Operation is not Arm64Operation.Jump || (jump.Target >= start && jump.Target < start + (ulong)code.Length)
				|| !image.IsExecutable(jump.Target) || !image.TryRead(jump.Target, bytes))
			{
				continue;
			}
			Arm64Code moved = Decode(jump.Target, bytes);
			Arm64Code back = Decode(jump.Target + Arm64Code.Size, bytes[Arm64Code.Size..]);
			// Only loads and stores with a number without a sign are affected.
			if (moved.Operation is Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.Store && moved.Has(24)
				&& back.Operation is Arm64Operation.Jump && back.Target == jump.Address + Arm64Code.Size)
			{
				patches.Add(new CodeRange(jump.Target, PatchSize));
			}
		}
		return patches.ToImmutable();
	}

	private static Arm64Code Decode(ulong address, ReadOnlySpan<byte> bytes)
	{
		return Arm64Code.Decode(address, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
	}
}
