using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// A binary from disk.
/// </summary>
/// <remarks>
/// Relocations are not looked at: the code and the unwind information that the tests read have none.
/// </remarks>
internal sealed class CorpusImage : INativeImage
{
	private readonly byte[] bytes;
	private readonly List<Section> sections = [];

	public NativePlatform Platform { get; }

	public ulong BaseAddress { get; }

	public CodeRange? UnwindTable { get; }

	public CorpusImage(string path)
	{
		bytes = File.ReadAllBytes(path);
		if (ReadUInt16(0) == 0x5A4D)
		{
			Platform = NativePlatform.Windows;
			int header = (int)ReadUInt32(0x3C);
			int optionalHeader = header + 24;
			int sectionTable = optionalHeader + ReadUInt16(header + 20);
			BaseAddress = ReadUInt64(optionalHeader + 24);
			for (int i = 0; i < ReadUInt16(header + 6); i++)
			{
				int section = sectionTable + i * 40;
				uint flags = ReadUInt32(section + 36);
				uint size = uint.Min(ReadUInt32(section + 8), ReadUInt32(section + 16));
				sections.Add(new Section(BaseAddress + ReadUInt32(section + 12), size, ReadUInt32(section + 20), (flags & 0x20000000) != 0, (flags & 0x80000000) != 0));
			}
			UnwindTable = new CodeRange(BaseAddress + ReadUInt32(optionalHeader + 136), ReadUInt32(optionalHeader + 140));
		}
		else
		{
			Platform = NativePlatform.SystemV;
			int programHeaders = (int)ReadUInt64(32);
			for (int i = 0; i < ReadUInt16(56); i++)
			{
				int header = programHeaders + i * 56;
				uint flags = ReadUInt32(header + 4);
				switch (ReadUInt32(header))
				{
					case 1:
						sections.Add(new Section(ReadUInt64(header + 16), ReadUInt64(header + 32), ReadUInt64(header + 8), (flags & 1) != 0, (flags & 2) != 0));
						break;
					case 0x6474E550:
						UnwindTable = new CodeRange(ReadUInt64(header + 16), (uint)ReadUInt64(header + 40));
						break;
				}
			}
		}
	}

	public bool TryRead(ulong address, Span<byte> destination)
	{
		if (Find(address, destination.Length) is not { } section)
		{
			return false;
		}
		bytes.AsSpan((int)(address - section.Address + section.Offset), destination.Length).CopyTo(destination);
		return true;
	}

	public bool IsExecutable(ulong address)
	{
		return Find(address, 1) is { IsExecutable: true };
	}

	public bool IsReadOnly(ulong address, int length)
	{
		return Find(address, length) is { IsWritable: false };
	}

	private Section? Find(ulong address, int length)
	{
		foreach (Section section in sections)
		{
			if (address >= section.Address && address + (ulong)length <= section.Address + section.Size)
			{
				return section;
			}
		}
		return null;
	}

	private ushort ReadUInt16(int offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
	}

	private uint ReadUInt32(int offset)
	{
		return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
	}

	private ulong ReadUInt64(int offset)
	{
		return BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(offset));
	}

	/// <summary>
	/// A part of the file that is loaded to an address.
	/// </summary>
	private sealed record Section(ulong Address, ulong Size, ulong Offset, bool IsExecutable, bool IsWritable);
}
