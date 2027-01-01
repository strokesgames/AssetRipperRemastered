using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using AssetRipper.SourceGenerated.Subclasses.StreamInfo;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Reads one number of the texture coordinates of all vertices. <see cref="MeshData"/> only has the first two of each.
/// </summary>
internal static class VertexComponent
{
	private const int MaxCoordinates = 8;

	/// <summary>
	/// The place of the third number of a texture coordinate.
	/// </summary>
	public const int Z = 2;

	/// <summary>
	/// Reads the numbers. The caller holds the lock of the mesh.
	/// </summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="coordinate">The number of the texture coordinate, from 0 to 7.</param>
	/// <param name="component">The number in the coordinate, from 0 to 3.</param>
	/// <returns>One number for each vertex, or null when the mesh does not have it.</returns>
	public static float[]? Read(IMesh mesh, int coordinate, int component)
	{
		if (GetChannel(coordinate, mesh.Collection.Version) is not { } number)
		{
			return null;
		}

		VertexDataBlob blob = VertexDataBlob.Create(mesh);
		if (number >= blob.Channels.Count || blob.VertexCount <= 0)
		{
			return null;
		}

		ChannelInfo channel = blob.Channels[number];
		if (component >= channel.GetDataDimension() || channel.Stream >= blob.Streams.Count)
		{
			return null;
		}

		IStreamInfo stream = blob.Streams[channel.Stream];
		MeshHelper.VertexFormat format = MeshHelper.ToVertexFormat(channel.Format, blob.Version);
		if ((stream.ChannelMask & (1u << number)) == 0 || MeshHelper.IsIntFormat(format))
		{
			return null;
		}

		int size = MeshHelper.GetFormatSize(format);
		long start = (long)stream.Offset + channel.Offset + component * size;
		long stride = stream.GetStride();
		if (start + stride * (blob.VertexCount - 1) + size > blob.Data.Length)
		{
			return null;
		}

		byte[] bytes = new byte[(long)blob.VertexCount * size];
		for (int i = 0; i < blob.VertexCount; i++)
		{
			Span<byte> target = bytes.AsSpan(i * size, size);
			blob.Data.AsSpan((int)(start + stride * i), size).CopyTo(target);
			if (blob.EndianType is EndianType.BigEndian)
			{
				target.Reverse();
			}
		}
		return MeshHelper.BytesToFloatArray(bytes, format);
	}

	/// <summary>
	/// Finds the channel of a texture coordinate.
	/// </summary>
	private static int? GetChannel(int coordinate, UnityVersion version)
	{
		if (coordinate is < 0 or >= MaxCoordinates)
		{
			return null;
		}
		if (version.GreaterThanOrEquals(2018))
		{
			return 4 + coordinate;
		}
		// Before that, the tangents came last, and there were four coordinates at most.
		return coordinate < (version.GreaterThanOrEquals(5) ? 4 : 2) ? 3 + coordinate : null;
	}
}
