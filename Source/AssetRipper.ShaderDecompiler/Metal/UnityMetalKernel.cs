using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// The MSL source of one Metal kernel of a Unity compute shader, with the threadgroup size Unity records for it.
/// </summary>
/// <param name="ThreadGroupSize">The threadgroup size in three dimensions.</param>
/// <param name="Source">The MSL source text, whose kernel function is normally <c>computeMain</c>.</param>
internal sealed record class UnityMetalKernel(IReadOnlyList<int> ThreadGroupSize, string Source)
{
	/// <summary>
	/// The marker at the start of Unity's Metal kernel header.
	/// </summary>
	public const uint Magic = 0xDEADCAFE;

	/// <summary>
	/// The name of the kernel function in Unity's Metal kernels.
	/// </summary>
	public const string EntryPoint = "computeMain";

	private const int HeaderSize = 20;

	/// <summary>
	/// Reads the code of a Metal compute kernel.
	/// </summary>
	/// <remarks>
	/// Unity writes the magic, a version, the offset of the source text and the threadgroup size as three 16-bit values,
	/// followed by a fourth one. Code without the header is read as source text with an unknown threadgroup size of 1.
	/// </remarks>
	/// <param name="code">The kernel code.</param>
	/// <param name="fallbackThreadGroupSize">The size to use when the code has no header, such as Unity's recorded size.</param>
	/// <exception cref="MetalProgramException">The code is empty, a compiled library or not readable as source text.</exception>
	public static UnityMetalKernel Read(byte[] code, IReadOnlyList<int>? fallbackThreadGroupSize = null)
	{
		if (code.Length == 0)
		{
			throw new MetalProgramException("The kernel has no code.");
		}
		IReadOnlyList<int> size = fallbackThreadGroupSize ?? [1, 1, 1];
		int start = 0;
		if (code.Length >= HeaderSize && BinaryPrimitives.ReadUInt32LittleEndian(code) == Magic)
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(8));
			if (offset < HeaderSize || offset > code.Length)
			{
				throw new MetalProgramException($"The kernel's source offset {offset} is outside its code.");
			}
			size = [BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(12)), BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(14)), BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(16))];
			start = offset;
		}
		if (code.Length - start >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(start)) == UnityMetalProgram.LibraryMagic)
		{
			throw new MetalProgramException("The kernel is a compiled Metal library (metallib), which has no source text.");
		}
		int end = code.Length;
		while (end > start && code[end - 1] == 0)
		{
			end--;
		}
		string source = Encoding.UTF8.GetString(code, start, end - start);
		if (source.Length == 0 || source.Contains('\0'))
		{
			throw new MetalProgramException("The kernel has no source text.");
		}
		return new UnityMetalKernel(size, source);
	}
}
