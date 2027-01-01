using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The container of all binary answers for the scene viewer: a start, and then sections of a kind and a length.
/// </summary>
/// <remarks>
/// All numbers are little endian. Every payload starts at a multiple of 8, so the browser can use arrays of numbers
/// where they are, without a copy. A reader skips the kinds that it does not know.
/// </remarks>
public static class ViewerFormat
{
	/// <summary>
	/// The first number of every answer, "ARSV" as bytes.
	/// </summary>
	public const int Magic = 0x56535241;
	/// <summary>
	/// The version of the format. A script that expects another one asks for a reload of the page.
	/// </summary>
	public const int Version = 1;

	private const int Alignment = 8;

	/// <summary>
	/// Writes the magic number and the version.
	/// </summary>
	public static void WriteStart(IBufferWriter<byte> output)
	{
		WritePair(output, Magic, Version);
	}

	/// <summary>
	/// Writes the head of a section. The caller then writes exactly <paramref name="length"/> bytes and calls <see cref="WritePadding"/>.
	/// </summary>
	/// <param name="output">The answer.</param>
	/// <param name="kind">The kind of section.</param>
	/// <param name="length">The number of bytes without the padding.</param>
	public static void WriteSection(IBufferWriter<byte> output, ViewerSection kind, int length)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(length);
		WritePair(output, (int)kind, length);
	}

	/// <summary>
	/// Writes a whole section.
	/// </summary>
	/// <param name="output">The answer.</param>
	/// <param name="kind">The kind of section.</param>
	/// <param name="payload">The content.</param>
	public static void WriteSection(IBufferWriter<byte> output, ViewerSection kind, ReadOnlySpan<byte> payload)
	{
		WriteSection(output, kind, payload.Length);
		output.Write(payload);
		WritePadding(output, payload.Length);
	}

	/// <summary>
	/// Writes zeros after a payload, so that the next section starts at a multiple of 8.
	/// </summary>
	/// <param name="output">The answer.</param>
	/// <param name="length">The length of the payload, as in its head.</param>
	public static void WritePadding(IBufferWriter<byte> output, int length)
	{
		int padding = -length & (Alignment - 1);
		output.GetSpan(Alignment)[..padding].Clear();
		output.Advance(padding);
	}

	/// <summary>
	/// Writes a section that says why something could not be read.
	/// </summary>
	/// <param name="output">The answer.</param>
	/// <param name="kind"><see cref="ViewerSection.MeshProblem"/> or <see cref="ViewerSection.TextureProblem"/>.</param>
	/// <param name="id">The number of the mesh or texture.</param>
	/// <param name="reason">The reason for a person.</param>
	public static void WriteProblem(IBufferWriter<byte> output, ViewerSection kind, int id, string reason)
	{
		byte[] payload = new byte[sizeof(int) + Encoding.UTF8.GetByteCount(reason)];
		BinaryPrimitives.WriteInt32LittleEndian(payload, id);
		Encoding.UTF8.GetBytes(reason, payload.AsSpan(sizeof(int)));
		WriteSection(output, kind, payload);
	}

	/// <summary>
	/// Makes a number that JSON can hold and a graphics card can use: NaN is 0, and infinity is the largest number.
	/// </summary>
	public static float Finite(float value)
	{
		return float.IsNaN(value) ? 0 : float.Clamp(value, float.MinValue, float.MaxValue);
	}

	private static void WritePair(IBufferWriter<byte> output, int first, int second)
	{
		Span<byte> span = output.GetSpan(2 * sizeof(int));
		BinaryPrimitives.WriteInt32LittleEndian(span, first);
		BinaryPrimitives.WriteInt32LittleEndian(span[sizeof(int)..], second);
		output.Advance(2 * sizeof(int));
	}
}
