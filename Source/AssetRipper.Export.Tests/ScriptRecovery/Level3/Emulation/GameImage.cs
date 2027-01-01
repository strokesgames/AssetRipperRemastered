using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The library of an IL2CPP game for Windows as it would be in the memory. Only its bytes are used, nothing loads it.
/// </summary>
internal sealed class GameImage
{
	private const int EntrySize = 12;
	private const int PointerSize = 8;

	private readonly byte[] unwindTable;

	/// <summary>
	/// The address where the file wants to be.
	/// </summary>
	public ulong Start { get; }

	/// <summary>
	/// All bytes, each at its distance from <see cref="Start"/>.
	/// </summary>
	public byte[] Bytes { get; }

	/// <summary>
	/// The functions of other libraries that it uses: the address of the pointer to each one, and its name.
	/// </summary>
	public IReadOnlyList<(ulong Address, string Name)> Imports { get; }

	/// <summary>
	/// The functions that others can use.
	/// </summary>
	public IReadOnlyDictionary<string, ulong> Exports { get; }

	/// <summary>
	/// The data that every thread starts with, and the address of the number of this block.
	/// </summary>
	public (byte[] Bytes, ulong NumberAddress) ThreadData { get; }

	/// <summary>
	/// The first address behind the code.
	/// </summary>
	public ulong EndOfCode { get; }

	/// <summary>
	/// The first address of the code.
	/// </summary>
	public ulong StartOfCode { get; }

	/// <param name="file">The bytes of the file.</param>
	public GameImage(byte[] file)
	{
		using PEReader reader = new(new MemoryStream(file));
		PEHeader header = reader.PEHeaders.PEHeader ?? throw new InvalidDataException("There is no header.");
		if (reader.PEHeaders.CoffHeader.Machine is not System.Reflection.PortableExecutable.Machine.Amd64)
		{
			throw new InvalidDataException("The witness only knows x86-64.");
		}
		Start = header.ImageBase;
		Bytes = new byte[header.SizeOfImage];
		file.AsSpan(0, header.SizeOfHeaders).CopyTo(Bytes);
		StartOfCode = ulong.MaxValue;
		foreach (SectionHeader section in reader.PEHeaders.SectionHeaders)
		{
			int size = Math.Min(section.SizeOfRawData, section.VirtualSize);
			file.AsSpan(section.PointerToRawData, size).CopyTo(Bytes.AsSpan(section.VirtualAddress));
			if (section.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))
			{
				StartOfCode = Math.Min(StartOfCode, Start + (uint)section.VirtualAddress);
				EndOfCode = Math.Max(EndOfCode, Start + (uint)(section.VirtualAddress + section.VirtualSize));
			}
		}
		unwindTable = Bytes.AsSpan(header.ExceptionTableDirectory.RelativeVirtualAddress, header.ExceptionTableDirectory.Size).ToArray();
		Imports = [.. ReadImports(header.ImportTableDirectory)];
		Exports = ReadExports(header.ExportTableDirectory);
		ThreadData = ReadThreadData(header.ThreadLocalStorageTableDirectory);
	}

	/// <summary>
	/// Whether there is code at an address.
	/// </summary>
	public bool IsCode(ulong address)
	{
		return address >= StartOfCode && address < EndOfCode;
	}

	/// <summary>
	/// Reads a number of 4 bytes from the file.
	/// </summary>
	/// <param name="offset">The distance from the start.</param>
	public int ReadInt32(int offset)
	{
		return BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(offset));
	}

	/// <summary>
	/// Reads an address from the file.
	/// </summary>
	/// <param name="offset">The distance from the start.</param>
	public ulong ReadAddress(int offset)
	{
		return BinaryPrimitives.ReadUInt64LittleEndian(Bytes.AsSpan(offset));
	}

	/// <summary>
	/// Reads text that ends with a zero.
	/// </summary>
	/// <param name="offset">The distance from the start.</param>
	public string ReadText(int offset)
	{
		ReadOnlySpan<byte> rest = Bytes.AsSpan(offset);
		return Encoding.UTF8.GetString(rest[..rest.IndexOf((byte)0)]);
	}

	/// <summary>
	/// Finds what the file says about the stack of the function at an address.
	/// </summary>
	/// <returns>The start, the end and the description, each as its distance from the start of the image, or null for a function that does not use the stack.</returns>
	public (int Start, int End, int Description)? FindUnwindEntry(ulong address)
	{
		if (!IsCode(address))
		{
			return null;
		}
		int offset = (int)(address - Start);
		int low = 0;
		int high = unwindTable.Length / EntrySize - 1;
		while (low <= high)
		{
			int middle = (low + high) / 2;
			ReadOnlySpan<byte> entry = unwindTable.AsSpan(middle * EntrySize, EntrySize);
			int start = BinaryPrimitives.ReadInt32LittleEndian(entry);
			int end = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
			if (offset < start)
			{
				high = middle - 1;
			}
			else if (offset >= end)
			{
				low = middle + 1;
			}
			else
			{
				return (start, end, BinaryPrimitives.ReadInt32LittleEndian(entry[8..]));
			}
		}
		return null;
	}

	/// <summary>
	/// The start of the function around an address, or null. The compiler can move rare parts of a function to other places.
	/// </summary>
	public ulong? FindFunctionStart(ulong address)
	{
		const int ChainFlag = 4;
		(int Start, int End, int Description)? entry = FindUnwindEntry(address);
		while (entry is { } known && (Bytes[known.Description] >> 3 & ChainFlag) != 0)
		{
			int rest = known.Description + 4 + (Bytes[known.Description + 2] + 1 & ~1) * 2;
			entry = (ReadInt32(rest), ReadInt32(rest + 4), ReadInt32(rest + 8));
		}
		return entry is { } found ? Start + (uint)found.Start : null;
	}

	/// <summary>
	/// The functions that name a certain function as the one that knows their handlers.
	/// </summary>
	/// <param name="handler">The distance of that function from the start of the image.</param>
	/// <returns>The start of each function and the number behind the name.</returns>
	public IEnumerable<(int Function, int Data)> FindHandlers(int handler)
	{
		for (int i = 0; i + EntrySize <= unwindTable.Length; i += EntrySize)
		{
			int description = BinaryPrimitives.ReadInt32LittleEndian(unwindTable.AsSpan(i + 8));
			if (description == 0 || (Bytes[description] >> 3 & 3) == 0)
			{
				continue;
			}
			int rest = description + 4 + (Bytes[description + 2] + 1 & ~1) * 2;
			if (ReadInt32(rest) == handler)
			{
				yield return (BinaryPrimitives.ReadInt32LittleEndian(unwindTable.AsSpan(i)), ReadInt32(rest + 4));
			}
		}
	}

	private IEnumerable<(ulong Address, string Name)> ReadImports(DirectoryEntry directory)
	{
		const int DescriptorSize = 20;
		for (int descriptor = directory.RelativeVirtualAddress; directory.Size > 0 && ReadInt32(descriptor + 12) != 0; descriptor += DescriptorSize)
		{
			string library = ReadText(ReadInt32(descriptor + 12));
			int names = ReadInt32(descriptor);
			int addresses = ReadInt32(descriptor + 16);
			for (int i = 0; ReadAddress((names == 0 ? addresses : names) + i * PointerSize) is var entry and not 0; i++)
			{
				string name = entry >> 63 != 0 ? $"#{entry & 0xFFFF}" : ReadText((int)(entry & int.MaxValue) + 2);
				yield return (Start + (uint)(addresses + i * PointerSize), $"{library}!{name}");
			}
		}
	}

	private Dictionary<string, ulong> ReadExports(DirectoryEntry directory)
	{
		Dictionary<string, ulong> result = new(StringComparer.Ordinal);
		if (directory.Size == 0)
		{
			return result;
		}
		int table = directory.RelativeVirtualAddress;
		int count = ReadInt32(table + 24);
		int functions = ReadInt32(table + 28);
		int names = ReadInt32(table + 32);
		int numbers = ReadInt32(table + 36);
		for (int i = 0; i < count; i++)
		{
			int number = BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(numbers + i * 2));
			result[ReadText(ReadInt32(names + i * 4))] = Start + (uint)ReadInt32(functions + number * 4);
		}
		return result;
	}

	private (byte[] Bytes, ulong NumberAddress) ReadThreadData(DirectoryEntry directory)
	{
		if (directory.Size == 0)
		{
			return ([], 0);
		}
		int table = directory.RelativeVirtualAddress;
		ulong start = ReadAddress(table);
		ulong end = ReadAddress(table + 8);
		byte[] bytes = new byte[(int)(end - start) + ReadInt32(table + 32)];
		Bytes.AsSpan((int)(start - Start), (int)(end - start)).CopyTo(bytes);
		return (bytes, ReadAddress(table + 16));
	}
}
