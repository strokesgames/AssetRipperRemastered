using Iced.Intel;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A tiny library for Windows with a few functions, made by a test.
/// </summary>
/// <remarks>
/// It has one section for everything: the code first, then the tables about the stack and the handlers.
/// </remarks>
internal sealed class TestLibrary
{
	private const int HeaderOffset = 0x40;
	private const int OptionalHeaderOffset = HeaderOffset + 24;
	private const int DirectoryOffset = OptionalHeaderOffset + 112;
	private const int SectionTableOffset = OptionalHeaderOffset + 240;
	private const int SectionStart = 0x1000;
	private const int SectionSize = 0x2000;
	private const int FileStart = 0x200;
	private const int TableStart = 0x2000;

	private readonly byte[] file = new byte[FileStart + SectionSize];
	private readonly List<(int Start, int End, int Description)> functions = [];
	private int nextCode = SectionStart;
	private int nextTable = TableStart;

	/// <summary>
	/// The address of the library.
	/// </summary>
	public const ulong Base = 0x180000000;

	/// <summary>
	/// Adds a function.
	/// </summary>
	/// <param name="write">Writes the instructions.</param>
	/// <returns>Its distance from the start of the library.</returns>
	public int AddFunction(Action<Assembler> write)
	{
		Assembler assembler = new(64);
		write.Invoke(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), Base + (uint)nextCode);
		int start = nextCode;
		stream.ToArray().CopyTo(file.AsSpan(FileStart + start - SectionStart));
		nextCode += (int)stream.Length + 15 & ~15;
		return start;
	}

	/// <summary>
	/// Describes what a function does with the stack.
	/// </summary>
	/// <param name="start">The start of the function.</param>
	/// <param name="length">Its length.</param>
	/// <param name="space">The space that its first instruction takes, which has 4 bytes.</param>
	/// <param name="handler">The function for exceptions, or 0.</param>
	/// <param name="data">Where the table for that function is.</param>
	/// <param name="framePointer">The register that points 16 bytes behind the end of the stack, or 0.</param>
	public void Describe(int start, int length, int space, int handler = 0, int data = 0, int framePointer = 0)
	{
		const int HandlerFlags = 3;
		int description = nextTable;
		byte[] header = [(byte)(1 | (handler == 0 ? 0 : HandlerFlags << 3)), 4, 1, (byte)(framePointer == 0 ? 0 : framePointer | 1 << 4), 4, (byte)(2 | (space / 8 - 1) << 4), 0, 0];
		header.CopyTo(file.AsSpan(FileStart + description - SectionStart));
		nextTable += header.Length;
		if (handler != 0)
		{
			AddNumbers(handler, data);
		}
		functions.Add((start, start + length, description));
	}

	/// <summary>
	/// Adds a table of numbers.
	/// </summary>
	/// <returns>Its distance from the start of the library.</returns>
	public int AddNumbers(params ReadOnlySpan<int> numbers)
	{
		int start = nextTable;
		foreach (int number in numbers)
		{
			WriteNumber(FileStart + nextTable - SectionStart, number);
			nextTable += sizeof(int);
		}
		return start;
	}

	/// <summary>
	/// Makes the file.
	/// </summary>
	public GameImage Create()
	{
		int unwindTable = nextTable;
		foreach ((int start, int end, int description) in functions.OrderBy(f => f.Start))
		{
			AddNumbers(start, end, description);
		}
		file[0] = (byte)'M';
		file[1] = (byte)'Z';
		WriteNumber(0x3C, HeaderOffset);
		WriteNumber(HeaderOffset, 0x4550);
		// x86-64, one section, a header of 240 bytes, a library with addresses of 8 bytes
		WriteNumber(HeaderOffset + 4, 0x8664 | 1 << 16);
		WriteNumber(HeaderOffset + 20, 240 | 0x2022 << 16);
		WriteNumber(OptionalHeaderOffset, 0x20B);
		BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(OptionalHeaderOffset + 24), Base);
		WriteNumber(OptionalHeaderOffset + 32, SectionStart);
		WriteNumber(OptionalHeaderOffset + 36, FileStart);
		WriteNumber(OptionalHeaderOffset + 56, SectionStart + SectionSize);
		WriteNumber(OptionalHeaderOffset + 60, FileStart);
		WriteNumber(OptionalHeaderOffset + 108, 16);
		WriteNumber(DirectoryOffset + 3 * 8, unwindTable);
		WriteNumber(DirectoryOffset + 3 * 8 + 4, functions.Count * 12);
		".text"u8.CopyTo(file.AsSpan(SectionTableOffset));
		WriteNumber(SectionTableOffset + 8, SectionSize);
		WriteNumber(SectionTableOffset + 12, SectionStart);
		WriteNumber(SectionTableOffset + 16, SectionSize);
		WriteNumber(SectionTableOffset + 20, FileStart);
		WriteNumber(SectionTableOffset + 36, unchecked((int)0xE0000020));
		return new GameImage(file);
	}

	private void WriteNumber(int offset, int number)
	{
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offset), number);
	}
}
