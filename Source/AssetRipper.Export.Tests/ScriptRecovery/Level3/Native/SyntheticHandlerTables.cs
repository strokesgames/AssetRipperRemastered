using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Writes the tables of one function with handlers in the forms of the different compilers.
/// </summary>
/// <remarks>
/// The function is at <see cref="Function"/>, and on Windows its only handler is at <see cref="Handler"/>. Every other offset counts from
/// the start of the image, which has <c>ret</c> instructions in both.
/// </remarks>
internal static class SyntheticHandlerTables
{
	public const ulong ImageBase = 0x180000000;
	public const ulong Function = ImageBase + 0x1000;
	public const uint FunctionLength = 0x100;
	public const ulong Handler = ImageBase + 0x1200;
	public const uint HandlerLength = 0x20;

	/// <summary>
	/// The address to which the code of the handler is moved.
	/// </summary>
	public const ulong MovedHandler = Handler + (1UL << 56);

	/// <summary>
	/// The address of what the entry of the handler says.
	/// </summary>
	public const ulong HandlerInformation = ImageBase + 0x2040;

	/// <summary>
	/// The offset of the tables of the function.
	/// </summary>
	public const uint Data = 0x2100;

	private const uint Information = 0x2000;
	private const uint Unwinds = 0x2200;
	private const uint Blocks = 0x2300;
	private const uint Handlers = 0x2400;
	private const uint Map = 0x2500;
	private const uint Type = 0x3000;
	private const uint Name = 0x3100;
	private const uint Pointer = 0x3200;

	/// <summary>
	/// The entry of the function in the table of all functions.
	/// </summary>
	/// <param name="platform">The platform, on which the information is something else.</param>
	public static UnwindEntry GetEntry(NativePlatform platform)
	{
		return new UnwindEntry([new CodeRange(Function, FunctionLength)], true, ImageBase + (platform is NativePlatform.Windows ? Information : Data));
	}

	/// <summary>
	/// A list of calls with their landing pads (<c>.gcc_except_table</c>).
	/// </summary>
	/// <param name="sites">The ranges and landing pads, from the start of the function, and the position of the action plus one.</param>
	/// <param name="actions">The numbers of the types, and the distances to the next actions.</param>
	/// <param name="typeName">The name of the only type.</param>
	/// <param name="removed">The number of bytes that are missing at the end of the table.</param>
	public static SyntheticImage CreateElf((byte Start, byte Length, byte Pad, byte Action)[] sites, (sbyte Type, sbyte Next)[] actions, string? typeName, int removed = 0)
	{
		SyntheticImage image = new(NativePlatform.SystemV, ImageBase);
		image.Add(Function, CreateCode(FunctionLength), true);
		byte[] numbers = [.. sites.SelectMany(s => Encode(s.Start).Concat(Encode(s.Length)).Concat(Encode(s.Pad)).Concat(Encode(s.Action)))];
		byte[] ends = [.. actions.SelectMany(a => new[] { (byte)(a.Type & 0x7F), (byte)(a.Next & 0x7F) })];
		// The distance to the end of the types counts from behind itself.
		int distance = 1 + 1 + numbers.Length + ends.Length + sizeof(int);
		byte[] table = [0xFF, 0x9B, (byte)distance, 0x01, (byte)numbers.Length, .. numbers, .. ends];
		uint place = Data + (uint)table.Length;
		byte[] type = typeName is null ? new byte[sizeof(int)] : BitConverter.GetBytes((int)Pointer - (int)place);
		byte[] all = [.. table, .. type];
		image.Add(ImageBase + Data, all[..^removed]);
		image.Add(ImageBase + Pointer, BitConverter.GetBytes(ImageBase + Type));
		image.Add(ImageBase + Type, [.. new byte[sizeof(ulong)], .. BitConverter.GetBytes(ImageBase + Name)]);
		image.Add(ImageBase + Name, [.. Encoding.ASCII.GetBytes(typeName ?? ""), 0]);
		return image;

		// Numbers above 127 need two bytes.
		static byte[] Encode(byte value)
		{
			return value < 0x80 ? [value] : [value, 1];
		}
	}

	/// <summary>
	/// The compressed tables of <c>__CxxFrameHandler4</c> with one <c>try</c> block.
	/// </summary>
	/// <param name="map">The distances between the addresses where a new state starts, and the states.</param>
	/// <param name="continuation">Where the function goes on, from its start.</param>
	/// <param name="typeName">The name of the type that is caught, or null for all types.</param>
	/// <param name="hasDestructor">Whether code runs when an exception leaves the <c>try</c> block.</param>
	/// <param name="handlerData">The offset of the tables that the entry of the handler names, or 0 if it names none.</param>
	public static SyntheticImage CreateCompressed((byte Distance, sbyte State)[] map, byte continuation = 0x40, string? typeName = ".?AUIl2CppExceptionWrapper@@", bool hasDestructor = false, uint handlerData = 0)
	{
		SyntheticImage image = CreateWindows(typeName, null, handlerData);
		Write(image, Data, writer =>
		{
			writer.Write((byte)0x18);
			writer.Write(Unwinds);
			writer.Write(Blocks);
			writer.Write(Map);
		});
		Write(image, Unwinds, writer =>
		{
			WriteNumber(writer, 2);
			// Both states are the outermost ones, so the distances lead to the count.
			WriteNumber(writer, 1 << 2 | (hasDestructor ? 3 : 0));
			if (hasDestructor)
			{
				writer.Write((uint)(Handler - ImageBase));
			}
			WriteNumber(writer, (hasDestructor ? 6 : 2) << 2);
		});
		Write(image, Blocks, writer =>
		{
			WriteNumber(writer, 1);
			WriteNumber(writer, 0);
			WriteNumber(writer, 0);
			WriteNumber(writer, 1);
			writer.Write(Handlers);
		});
		Write(image, Handlers, writer =>
		{
			WriteNumber(writer, 1);
			writer.Write((byte)0x17);
			WriteNumber(writer, 8);
			writer.Write(typeName is null ? 0 : Type);
			WriteNumber(writer, 0x28);
			writer.Write((uint)(Handler - ImageBase));
			WriteNumber(writer, continuation);
		});
		Write(image, Map, writer =>
		{
			WriteNumber(writer, map.Length);
			foreach ((byte distance, sbyte state) in map)
			{
				WriteNumber(writer, distance);
				WriteNumber(writer, state + 1);
			}
		});
		return image;
	}

	/// <summary>
	/// The tables of <c>__CxxFrameHandler3</c> with one <c>try</c> block. The handler returns the address where the function goes on.
	/// </summary>
	/// <param name="map">The offsets in the function where a new state starts, and the states.</param>
	/// <param name="continuation">Where the function goes on, from its start.</param>
	/// <param name="blockCount">The number of blocks, of which only the first one is there.</param>
	/// <param name="handlerData">The offset of the tables that the entry of the handler names, or 0 if it names none.</param>
	public static SyntheticImage CreateFixed((uint Offset, int State)[] map, uint continuation = 0x40, uint blockCount = 1, uint handlerData = 0)
	{
		byte[] handler = CreateCode(HandlerLength);
		// lea rax, [rip + distance]
		byte[] load = [0x48, 0x8D, 0x05, .. BitConverter.GetBytes((int)((long)Function + continuation - (long)Handler - 7))];
		load.CopyTo(handler, 0);
		SyntheticImage image = CreateWindows(".?AUIl2CppExceptionWrapper@@", handler, handlerData);
		uint function = (uint)(Function - ImageBase);
		Write(image, Data, writer => WriteAll(writer, 0x19930522, 2, Unwinds, blockCount, Blocks, (uint)map.Length, Map));
		Write(image, Unwinds, writer => WriteAll(writer, uint.MaxValue, 0, uint.MaxValue, 0));
		Write(image, Blocks, writer => WriteAll(writer, 0, 0, 1, 1, Handlers));
		Write(image, Handlers, writer => WriteAll(writer, 8, Type, 0x28, (uint)(Handler - ImageBase)));
		Write(image, Map, writer => WriteAll(writer, [.. map.SelectMany(m => new[] { function + m.Offset, unchecked((uint)m.State) })]));
		return image;
	}

	private static SyntheticImage CreateWindows(string? typeName, byte[]? handler = null, uint handlerData = 0)
	{
		SyntheticImage image = new(NativePlatform.Windows, ImageBase);
		image.Add(Function, CreateCode(FunctionLength), true);
		image.Add(Handler, handler ?? CreateCode(HandlerLength), true);
		// Version 1 with both kinds of handlers and no codes.
		image.Add(ImageBase + Information, [1 | 3 << 3, 0, 0, 0, .. BitConverter.GetBytes(0x1FF0), .. BitConverter.GetBytes(Data)]);
		image.Add(HandlerInformation, [handlerData == 0 ? (byte)1 : (byte)(1 | 3 << 3), 0, 0, 0, .. BitConverter.GetBytes(0x1FF0), .. BitConverter.GetBytes(handlerData)]);
		image.Add(ImageBase + Type, [.. new byte[2 * sizeof(ulong)], .. Encoding.ASCII.GetBytes(typeName ?? ""), 0]);
		return image;
	}

	private static byte[] CreateCode(uint length)
	{
		byte[] code = new byte[length];
		code.AsSpan().Fill(0xC3);
		return code;
	}

	private static void Write(SyntheticImage image, uint offset, Action<BinaryWriter> write)
	{
		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream);
		write(writer);
		// The next table comes later, so there is always something behind a number.
		writer.Write(0);
		image.Add(ImageBase + offset, stream.ToArray());
	}

	private static void WriteAll(BinaryWriter writer, params ReadOnlySpan<uint> numbers)
	{
		foreach (uint number in numbers)
		{
			writer.Write(number);
		}
	}

	private static void WriteNumber(BinaryWriter writer, int number)
	{
		if (number < 0x80)
		{
			writer.Write((byte)(number << 1));
		}
		else
		{
			writer.Write((ushort)(number << 2 | 1));
		}
	}
}
