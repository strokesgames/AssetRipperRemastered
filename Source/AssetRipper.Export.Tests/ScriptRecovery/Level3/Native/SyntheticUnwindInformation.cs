using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Writes the unwind information of a few functions the way the linkers do.
/// </summary>
internal static class SyntheticUnwindInformation
{
	public const ulong ImageBase = 0x180000000;
	private const uint TextOffset = 0x1000;
	private const uint TextSize = 0x1000;
	private const uint InformationOffset = 0x4000;
	private const uint TableOffset = 0x5000;

	/// <summary>
	/// An image with functions at the given offsets behind <see cref="ImageBase"/> and their information.
	/// </summary>
	/// <remarks>
	/// The whole code section consists of <c>ret</c> instructions.
	/// </remarks>
	public static SyntheticImage Create(NativePlatform platform, params ReadOnlySpan<SyntheticFunction> functions)
	{
		SyntheticImage image = new(platform, ImageBase);
		byte[] text = new byte[TextSize];
		text.AsSpan().Fill(0xC3);
		image.Add(ImageBase + TextOffset, text, true);
		byte[] table = platform is NativePlatform.Windows ? CreatePe(image, functions) : CreateElf(image, functions);
		image.Add(ImageBase + TableOffset, table);
		image.UnwindTable = new CodeRange(ImageBase + TableOffset, (uint)table.Length);
		return image;
	}

	/// <summary>
	/// Fills entries of the <c>.pdata</c> of an image with zeros, as a damaged file or a protector can leave them.
	/// </summary>
	public static void Clear(SyntheticImage image, int firstEntry, int count)
	{
		image.Clear(ImageBase + TableOffset + (ulong)firstEntry * 12, count * 12);
	}

	/// <summary>
	/// <c>.pdata</c>, after adding <c>.xdata</c> to the image.
	/// </summary>
	private static byte[] CreatePe(SyntheticImage image, ReadOnlySpan<SyntheticFunction> functions)
	{
		using MemoryStream information = new();
		using BinaryWriter informationWriter = new(information);
		using MemoryStream table = new();
		using BinaryWriter tableWriter = new(table);
		List<uint> addresses = [];
		foreach (SyntheticFunction function in functions)
		{
			addresses.Add(InformationOffset + (uint)information.Position);
			int flags = function.Parent >= 0 ? 4 : function.HandlerFlags;
			informationWriter.Write((byte)(function.Version | (flags << 3)));
			informationWriter.Write((byte)4);
			informationWriter.Write((byte)1);
			informationWriter.Write((byte)0);
			// One code, which is padded to two.
			informationWriter.Write((ushort)0x4204);
			informationWriter.Write((ushort)0);
			if (function.Parent >= 0)
			{
				SyntheticFunction parent = functions[function.Parent];
				informationWriter.Write(parent.Start);
				informationWriter.Write(parent.End);
				informationWriter.Write(addresses[function.Parent]);
			}
			else if (flags != 0)
			{
				informationWriter.Write(0x1FF0);
				informationWriter.Write(0x4F00);
			}
			tableWriter.Write(function.Start);
			tableWriter.Write(function.End);
			tableWriter.Write(addresses[^1]);
		}
		// The section is larger than its content.
		tableWriter.Write(new byte[12]);
		image.Add(ImageBase + InformationOffset, information.ToArray());
		return table.ToArray();
	}

	/// <summary>
	/// <c>.eh_frame_hdr</c>, after adding <c>.eh_frame</c> to the image.
	/// </summary>
	private static byte[] CreateElf(SyntheticImage image, ReadOnlySpan<SyntheticFunction> functions)
	{
		using MemoryStream frames = new();
		using BinaryWriter writer = new(frames);
		uint plain = WriteCommonInformation(writer, false);
		uint withHandler = WriteCommonInformation(writer, true);
		List<uint> descriptions = [];
		foreach (SyntheticFunction function in functions)
		{
			descriptions.Add(InformationOffset + (uint)frames.Position);
			bool hasHandlerData = function.HandlerFlags != 0 || function.HasEmptyHandlerData;
			writer.Write(hasHandlerData ? 20 : 16);
			writer.Write((uint)frames.Position - (hasHandlerData ? withHandler : plain));
			writer.Write(GetDistance(InformationOffset + (uint)frames.Position, function.Start));
			writer.Write(function.End - function.Start);
			writer.Write((byte)(hasHandlerData ? 4 : 0));
			if (hasHandlerData)
			{
				writer.Write(function.HandlerFlags != 0 ? GetDistance(InformationOffset + (uint)frames.Position, 0x4F00) : 0);
			}
			writer.Write(new byte[3]);
		}
		writer.Write(0);
		image.Add(ImageBase + InformationOffset, frames.ToArray());

		using MemoryStream header = new();
		using BinaryWriter headerWriter = new(header);
		headerWriter.Write([1, 0x1B, 0x03, 0x3B]);
		headerWriter.Write(GetDistance(TableOffset + 4, InformationOffset));
		headerWriter.Write(functions.Length);
		for (int i = 0; i < functions.Length; i++)
		{
			headerWriter.Write(GetDistance(TableOffset, functions[i].Start));
			headerWriter.Write(GetDistance(TableOffset, descriptions[i]));
		}
		return header.ToArray();
	}

	private static int GetDistance(uint from, uint to)
	{
		return (int)to - (int)from;
	}

	private static uint WriteCommonInformation(BinaryWriter writer, bool hasHandler)
	{
		uint start = (uint)writer.BaseStream.Position;
		byte[] content = hasHandler
			// Version 1, "zPLR", alignments 1 and -8, return address in register 16, seven bytes of data: the encoded address of the
			// function that handles exceptions, and the encodings of the other two addresses.
			? [1, (byte)'z', (byte)'P', (byte)'L', (byte)'R', 0, 1, 0x78, 16, 7, 0x9B, 1, 2, 3, 4, 0x1B, 0x1B, 0, 0, 0]
			// Version 1, "zR".
			: [1, (byte)'z', (byte)'R', 0, 1, 0x78, 16, 1, 0x1B, 0, 0, 0];
		writer.Write(content.Length + 4);
		writer.Write(0);
		writer.Write(content);
		return start;
	}
}
