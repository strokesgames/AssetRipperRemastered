using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Reads the program data of a Unity Vulkan sub-program: one program holds the SPIR-V of every stage of a pass.
/// </summary>
/// <remarks>
/// <para>
/// The data starts with a header word, followed by a stage table of {offset, size} pairs: six since Unity 2019.3 and five
/// before. Slot 0 is the vertex stage, 1 the fragment stage, 2 and 3 the hull and domain stages and 4 the geometry stage.
/// Empty slots are {0, 0}. A binary block and the stage data follow, not in stage order (the fragment data usually comes
/// first), so the table is the only reliable way to find a stage. Each stage is SMOL-V compressed or plain SPIR-V.
/// </para>
/// <para>
/// Older readers took the word at offset 12 for a header size and found only the fragment stage, because it is the
/// fragment stage's offset.
/// </para>
/// </remarks>
internal sealed class UnityVulkanProgram
{
	private readonly (int Offset, int Size)[] slots;
	private readonly byte[] data;

	private UnityVulkanProgram(byte[] data, uint header, (int Offset, int Size)[] slots)
	{
		this.data = data;
		Header = header;
		this.slots = slots;
	}

	/// <summary>
	/// The first word of the program data.
	/// </summary>
	public uint Header { get; }

	/// <summary>
	/// The number of stage slots in the table.
	/// </summary>
	public int SlotCount => slots.Length;

	/// <summary>
	/// The number of stage slots Unity <paramref name="version"/> writes.
	/// </summary>
	public static int GetSlotCount(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2019, 3) ? 6 : 5;
	}

	/// <summary>
	/// Reads the stage table of <paramref name="programData"/>.
	/// </summary>
	/// <exception cref="SpirvException">The table is truncated or points outside the data.</exception>
	public static UnityVulkanProgram Read(byte[] programData, UnityVersion version)
	{
		int slotCount = GetSlotCount(version);
		int tableEnd = 4 + slotCount * 8;
		if (programData.Length < tableEnd)
		{
			throw new SpirvException($"The Vulkan program has {programData.Length} bytes, too few for its stage table.");
		}
		uint header = BinaryPrimitives.ReadUInt32LittleEndian(programData);
		(int Offset, int Size)[] slots = new (int, int)[slotCount];
		for (int i = 0; i < slotCount; i++)
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian(programData.AsSpan(4 + i * 8));
			int size = BinaryPrimitives.ReadInt32LittleEndian(programData.AsSpan(8 + i * 8));
			if (size != 0 && (offset < tableEnd || size < 0 || (long)offset + size > programData.Length))
			{
				throw new SpirvException($"Vulkan stage slot {i} ({offset}, {size}) lies outside the program data of {programData.Length} bytes.");
			}
			slots[i] = (offset, size);
		}
		return new UnityVulkanProgram(programData, header, slots);
	}

	/// <summary>
	/// The table slot of a stage, or -1 for stages Unity does not store in a Vulkan program.
	/// </summary>
	public static int GetSlot(ShaderType stage)
	{
		return stage switch
		{
			ShaderType.Vertex => 0,
			ShaderType.Fragment => 1,
			ShaderType.Hull => 2,
			ShaderType.Domain => 3,
			ShaderType.Geometry => 4,
			_ => -1,
		};
	}

	/// <summary>
	/// Whether the program has data for <paramref name="stage"/>.
	/// </summary>
	public bool HasStage(ShaderType stage)
	{
		int slot = GetSlot(stage);
		return slot >= 0 && slot < slots.Length && slots[slot].Size > 0;
	}

	/// <summary>
	/// The stages the program has data for.
	/// </summary>
	public List<ShaderType> GetStages()
	{
		List<ShaderType> stages = [];
		foreach (ShaderType stage in (ReadOnlySpan<ShaderType>)[ShaderType.Vertex, ShaderType.Fragment, ShaderType.Hull, ShaderType.Domain, ShaderType.Geometry])
		{
			if (HasStage(stage))
			{
				stages.Add(stage);
			}
		}
		return stages;
	}

	/// <summary>
	/// The raw stored bytes of <paramref name="stage"/>: SMOL-V or SPIR-V.
	/// </summary>
	public ReadOnlySpan<byte> GetStageData(ShaderType stage)
	{
		if (!HasStage(stage))
		{
			return [];
		}
		(int offset, int size) = slots[GetSlot(stage)];
		return data.AsSpan(offset, size);
	}

	/// <summary>
	/// The SPIR-V words of <paramref name="stage"/>, decoding SMOL-V when needed.
	/// </summary>
	/// <exception cref="SpirvException">The stage is missing or its data is neither SMOL-V nor SPIR-V.</exception>
	public uint[] GetSpirv(ShaderType stage)
	{
		ReadOnlySpan<byte> stored = GetStageData(stage);
		if (stored.IsEmpty)
		{
			throw new SpirvException($"The Vulkan program has no {stage} stage.");
		}
		if (SmolvDecoder.IsSmolv(stored))
		{
			return SmolvDecoder.Decode(stored);
		}
		if (stored.Length >= 20 && (stored.Length & 3) == 0 && BinaryPrimitives.ReadUInt32LittleEndian(stored) == SmolvDecoder.SpirvMagic)
		{
			uint[] words = new uint[stored.Length / 4];
			for (int i = 0; i < words.Length; i++)
			{
				words[i] = BinaryPrimitives.ReadUInt32LittleEndian(stored[(i * 4)..]);
			}
			return words;
		}
		throw new SpirvException($"The {stage} stage of the Vulkan program is neither SMOL-V nor SPIR-V.");
	}
}
