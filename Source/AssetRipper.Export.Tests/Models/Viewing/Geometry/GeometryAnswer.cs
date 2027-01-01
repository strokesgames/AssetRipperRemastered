using AssetRipper.Export.Modules.Models.Viewing;
using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// One section of Geometry.bin as the browser reads it. The places of the numbers here are written by hand.
/// </summary>
internal sealed class GeometryAnswer
{
	private GeometryAnswer(byte[] bytes)
	{
		Bytes = bytes;
		Kind = (ViewerSection)BinaryPrimitives.ReadInt32LittleEndian(bytes);
		int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
		if (bytes.Length != 8 + (length + 7) / 8 * 8)
		{
			throw new InvalidDataException($"The section says {length} bytes and has {bytes.Length}.");
		}
		byte[] payload = bytes.AsSpan(8, length).ToArray();
		Id = BinaryPrimitives.ReadInt32LittleEndian(payload);
		if (Kind is ViewerSection.MeshProblem)
		{
			Problem = Encoding.UTF8.GetString(payload.AsSpan(4));
			return;
		}

		int[] head = MemoryMarshal.Cast<byte, int>(payload.AsSpan(0, 24)).ToArray();
		int vertices = head[1];
		int flags = head[4];
		int position = 24;
		Box = Take<Vector3>(2);
		Ranges = Take<int>(2 * head[3]);
		Densities = Take<float>(head[3]);
		Positions = Take<Vector3>(vertices);
		Normals = (flags & 1) != 0 ? Take<sbyte>(4 * vertices).Chunk(4).Select(normal => string.Join(' ', normal)).ToArray() : null;
		UV0 = (flags & 2) != 0 ? Take<Vector2>(vertices) : null;
		UV1 = (flags & 4) != 0 ? Take<Vector2>(vertices) : null;
		Colors = (flags & 8) != 0 ? Take<byte>(4 * vertices).Chunk(4).Select(Convert.ToHexString).ToArray() : null;
		HasWideIndices = (flags & 16) != 0;
		Indices = HasWideIndices ? Take<int>(head[2]) : Take<ushort>(head[2]).Select(index => (int)index).ToArray();
		if (position != length || head[5] != 0)
		{
			throw new InvalidDataException($"The arrays end at {position}, and the section at {length}.");
		}

		T[] Take<T>(int count) where T : unmanaged
		{
			int size = count * Marshal.SizeOf<T>();
			T[] result = MemoryMarshal.Cast<byte, T>(payload.AsSpan(position, size)).ToArray();
			position += size;
			return result;
		}
	}

	public byte[] Bytes { get; }

	public ViewerSection Kind { get; }

	public int Id { get; }

	/// <summary>
	/// The reason why there is no mesh, or null.
	/// </summary>
	public string? Problem { get; }

	public Vector3[] Box { get; } = [];

	public int[] Ranges { get; } = [];

	public float[] Densities { get; } = [];

	public Vector3[] Positions { get; } = [];

	public string[]? Normals { get; }

	public Vector2[]? UV0 { get; }

	public Vector2[]? UV1 { get; }

	public string[]? Colors { get; }

	public bool HasWideIndices { get; }

	public int[] Indices { get; } = [];

	public static GeometryAnswer Write(GeometrySource source, int id = 7)
	{
		ArrayBufferWriter<byte> output = new();
		GeometryWriter.Write(id, source, output);
		return new GeometryAnswer(output.WrittenSpan.ToArray());
	}
}
