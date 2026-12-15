using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// The Metal Shading Language source of one Unity Metal sub-program, with its entry point name.
/// </summary>
/// <param name="EntryPoint">The name of the entry function, normally <c>xlatMtlMain</c>.</param>
/// <param name="Source">The MSL source text.</param>
internal sealed record class UnityMetalProgram(string EntryPoint, string Source)
{
	/// <summary>
	/// The marker at the start of Unity's Metal program header.
	/// </summary>
	public const uint Magic = 0xF00DCAFE;

	/// <summary>
	/// The marker at the start of a compiled Metal library (metallib).
	/// </summary>
	public const uint LibraryMagic = 0x424C544D;

	private const string DefaultEntryPoint = "xlatMtlMain";

	/// <summary>
	/// Reads the program data of a Metal sub-program.
	/// </summary>
	/// <remarks>
	/// Unity writes the header magic, the offset of the entry point name and further fields it does not need for decompiling.
	/// The NUL-terminated entry point name follows at that offset and the source text directly after it.
	/// Data without the header is read as source text.
	/// </remarks>
	/// <exception cref="MetalProgramException">The data is empty, a compiled library or not readable as source text.</exception>
	public static UnityMetalProgram Read(byte[] programData)
	{
		if (programData.Length == 0)
		{
			throw new MetalProgramException("The sub-program has no program data.");
		}

		if (programData.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(programData) == Magic)
		{
			int nameOffset = BinaryPrimitives.ReadInt32LittleEndian(programData.AsSpan(4));
			if (nameOffset < 8 || nameOffset >= programData.Length)
			{
				throw new MetalProgramException($"The entry point offset {nameOffset} is outside the program data.");
			}
			int nameEnd = Array.IndexOf(programData, (byte)0, nameOffset);
			if (nameEnd < 0)
			{
				throw new MetalProgramException("The entry point name is not terminated.");
			}
			string entryPoint = Encoding.UTF8.GetString(programData, nameOffset, nameEnd - nameOffset);
			return new UnityMetalProgram(entryPoint.Length > 0 ? entryPoint : DefaultEntryPoint, ReadSource(programData, nameEnd + 1));
		}

		return new UnityMetalProgram(DefaultEntryPoint, ReadSource(programData, 0));
	}

	private static string ReadSource(byte[] data, int start)
	{
		if (data.Length - start >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start)) == LibraryMagic)
		{
			throw new MetalProgramException("The program is a compiled Metal library (metallib), which has no source text.");
		}
		int end = data.Length;
		while (end > start && data[end - 1] == 0)
		{
			end--;
		}
		if (end <= start)
		{
			throw new MetalProgramException("The program has no source text.");
		}
		string source = Encoding.UTF8.GetString(data, start, end - start);
		if (source.Contains('\0'))
		{
			throw new MetalProgramException("The program data is not source text.");
		}
		return source;
	}
}
