using AssetRipper.Import.Logging;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Writes meshes for Geometry.bin.
/// </summary>
public static class GeometryWriter
{
	private const int NormalsFlag = 1;
	private const int UV0Flag = 2;
	private const int UV1Flag = 4;
	private const int ColorsFlag = 8;
	private const int WideIndicesFlag = 16;

	/// <summary>
	/// The numbers in front of a mesh: its own number, vertices, indices, submeshes, flags, 0, and the six of the box.
	/// </summary>
	private const int HeadSize = 6 * sizeof(int) + 6 * sizeof(float);

	/// <summary>
	/// The most numbers that are asked for at once, so that the output does not need one large block of memory.
	/// </summary>
	private const int MaxStep = 1 << 12;

	/// <summary>
	/// Writes one <see cref="ViewerSection.Mesh"/> or <see cref="ViewerSection.MeshProblem"/> section. Nothing is written before the mesh is complete.
	/// </summary>
	/// <param name="id">The number of the mesh.</param>
	/// <param name="source">The mesh.</param>
	/// <param name="output">The answer.</param>
	public static void Write(int id, GeometrySource source, IBufferWriter<byte> output)
	{
		MeshData data;
		MeshTriangles triangles;
		int flags;
		int length;
		try
		{
			if (!source.TryRead(out data) || data.Vertices.Length == 0)
			{
				ViewerFormat.WriteProblem(output, ViewerSection.MeshProblem, id, "The vertices of the mesh are not in the files.");
				return;
			}
			flags = GetFlags(data);
			triangles = new MeshTriangles(data);
			length = GetLength(data, flags, triangles.Count);
		}
		catch (Exception ex)
		{
			Logger.Warning(LogCategory.General, $"The scene viewer cannot show the mesh '{source.Name}'. {ex.Message}");
			// Only these are sentences for a person. The others talk about arrays.
			ViewerFormat.WriteProblem(output, ViewerSection.MeshProblem, id, ex is InvalidDataException ? ex.Message : "The mesh is damaged. The log of the program has the details.");
			return;
		}

		using (triangles)
		{
			ViewerFormat.WriteSection(output, ViewerSection.Mesh, length);
			WriteIntegers(output, [id, data.Vertices.Length, triangles.Count, data.SubMeshes.Length, flags, 0]);
			(Vector3 minimum, Vector3 maximum) = GetBox(data.Vertices);
			WriteFloats(output, [minimum.X, minimum.Y, minimum.Z, maximum.X, maximum.Y, maximum.Z]);
			WriteIntegers(output, triangles.Ranges);
			WriteFloats(output, triangles.Densities);
			WriteFloats(output, MemoryMarshal.Cast<Vector3, float>(data.Vertices));
			if ((flags & NormalsFlag) != 0)
			{
				WriteNormals(output, data.Normals);
			}
			if ((flags & UV0Flag) != 0)
			{
				WriteFloats(output, MemoryMarshal.Cast<Vector2, float>(data.UV0));
			}
			if ((flags & UV1Flag) != 0)
			{
				WriteFloats(output, MemoryMarshal.Cast<Vector2, float>(data.UV1));
			}
			if ((flags & ColorsFlag) != 0)
			{
				WriteColors(output, data.Colors);
			}
			WriteIndices(output, triangles.Indices, (flags & WideIndicesFlag) != 0);
			ViewerFormat.WritePadding(output, length);
		}
	}

	private static int GetFlags(MeshData data)
	{
		return (data.HasNormals ? NormalsFlag : 0)
			| (data.HasUV0 ? UV0Flag : 0)
			| (data.HasUV1 ? UV1Flag : 0)
			| (data.HasColors ? ColorsFlag : 0)
			| (data.Vertices.Length > ushort.MaxValue ? WideIndicesFlag : 0);
	}

	/// <exception cref="OverflowException">The mesh is too large for one answer.</exception>
	private static int GetLength(MeshData data, int flags, int indexCount)
	{
		int bytesPerVertex = 3 * sizeof(float)
			+ ((flags & NormalsFlag) != 0 ? 4 : 0)
			+ ((flags & UV0Flag) != 0 ? 2 * sizeof(float) : 0)
			+ ((flags & UV1Flag) != 0 ? 2 * sizeof(float) : 0)
			+ ((flags & ColorsFlag) != 0 ? 4 : 0);
		return HeadSize
			+ data.SubMeshes.Length * (2 * sizeof(int) + sizeof(float))
			+ data.Vertices.Length * bytesPerVertex
			+ indexCount * ((flags & WideIndicesFlag) != 0 ? sizeof(uint) : sizeof(ushort));
	}

	private static (Vector3 Minimum, Vector3 Maximum) GetBox(ReadOnlySpan<Vector3> vertices)
	{
		Vector3 minimum = new(float.PositiveInfinity);
		Vector3 maximum = new(float.NegativeInfinity);
		foreach (Vector3 vertex in vertices)
		{
			Vector3 written = new(GetNumber(vertex.X), GetNumber(vertex.Y), GetNumber(vertex.Z));
			minimum = Vector3.Min(minimum, written);
			maximum = Vector3.Max(maximum, written);
		}
		return (minimum, maximum);
	}

	/// <summary>
	/// Broken numbers become 0. One vertex without a place would make the whole mesh disappear in the browser.
	/// </summary>
	private static float GetNumber(float value)
	{
		return float.IsFinite(value) ? value : 0;
	}

	private static void WriteIntegers(IBufferWriter<byte> output, ReadOnlySpan<int> values)
	{
		output.Write(MemoryMarshal.AsBytes(values));
	}

	private static void WriteFloats(IBufferWriter<byte> output, ReadOnlySpan<float> values)
	{
		while (values.Length > 0)
		{
			int count = Math.Min(values.Length, MaxStep);
			Span<float> target = MemoryMarshal.Cast<byte, float>(output.GetSpan(count * sizeof(float)));
			for (int i = 0; i < count; i++)
			{
				target[i] = GetNumber(values[i]);
			}
			output.Advance(count * sizeof(float));
			values = values[count..];
		}
	}

	private static void WriteNormals(IBufferWriter<byte> output, ReadOnlySpan<Vector3> normals)
	{
		while (normals.Length > 0)
		{
			int count = Math.Min(normals.Length, MaxStep);
			Span<sbyte> target = MemoryMarshal.Cast<byte, sbyte>(output.GetSpan(count * 4));
			for (int i = 0; i < count; i++)
			{
				Vector3 normal = Vector3.Normalize(normals[i]);
				// A normal without a direction gets one, because the browser divides by its length.
				normal = float.IsFinite(normal.X + normal.Y + normal.Z) ? normal * sbyte.MaxValue : new Vector3(0, sbyte.MaxValue, 0);
				target[4 * i] = (sbyte)MathF.Round(normal.X);
				target[4 * i + 1] = (sbyte)MathF.Round(normal.Y);
				target[4 * i + 2] = (sbyte)MathF.Round(normal.Z);
				target[4 * i + 3] = 0;
			}
			output.Advance(count * 4);
			normals = normals[count..];
		}
	}

	private static void WriteColors(IBufferWriter<byte> output, ReadOnlySpan<ColorFloat> colors)
	{
		while (colors.Length > 0)
		{
			int count = Math.Min(colors.Length, MaxStep);
			Span<byte> target = output.GetSpan(count * 4);
			for (int i = 0; i < count; i++)
			{
				target[4 * i] = GetByte(colors[i].R);
				target[4 * i + 1] = GetByte(colors[i].G);
				target[4 * i + 2] = GetByte(colors[i].B);
				target[4 * i + 3] = GetByte(colors[i].A);
			}
			output.Advance(count * 4);
			colors = colors[count..];
		}

		static byte GetByte(float value)
		{
			return (byte)MathF.Round(float.Clamp(GetNumber(value), 0, 1) * byte.MaxValue);
		}
	}

	private static void WriteIndices(IBufferWriter<byte> output, ReadOnlySpan<uint> indices, bool isWide)
	{
		if (isWide)
		{
			output.Write(MemoryMarshal.AsBytes(indices));
			return;
		}
		while (indices.Length > 0)
		{
			int count = Math.Min(indices.Length, MaxStep);
			Span<ushort> target = MemoryMarshal.Cast<byte, ushort>(output.GetSpan(count * sizeof(ushort)));
			for (int i = 0; i < count; i++)
			{
				target[i] = (ushort)indices[i];
			}
			output.Advance(count * sizeof(ushort));
			indices = indices[count..];
		}
	}
}
