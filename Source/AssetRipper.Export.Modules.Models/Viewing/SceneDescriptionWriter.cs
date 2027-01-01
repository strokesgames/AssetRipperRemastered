using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Writes Scene.bin: the small header as JSON, and everything that exists once per object or renderer as numbers.
/// </summary>
internal static class SceneDescriptionWriter
{
	/// <summary>
	/// The most characters of a name. A damaged or hostile file can have a name with millions of them.
	/// </summary>
	private const int MaxNameLength = 300;

	/// <summary>
	/// The rows of a matrix that the browser gets. The last one is always 0, 0, 0, 1.
	/// </summary>
	private const int FloatsPerMatrix = 12;

	/// <summary>
	/// Writes the whole answer.
	/// </summary>
	public static byte[] Write(SceneContent content)
	{
		NumberedList<string> classes = new(StringComparer.Ordinal);
		uint[] classOffsets = GetClasses(content.Walk, classes, out ushort[] objectClasses);
		ArrayBufferWriter<byte> names = GetNames(content.Walk, out uint[] nameOffsets);
		RendererInstance[] instances = content.Groups.Groups.SelectMany(static group => group.Instances).ToArray();
		ArrayBufferWriter<byte> header = new();
		SceneHeaderWriter.Write(content, classes.Items, header);

		ArrayBufferWriter<byte> output = new(EstimateSize(content.Walk.Count, instances.Length) + names.WrittenCount + header.WrittenCount);
		ViewerFormat.WriteStart(output);
		ViewerFormat.WriteSection(output, ViewerSection.Header, header.WrittenSpan);
		ViewerFormat.WriteSection(output, ViewerSection.Parents, MemoryMarshal.AsBytes<int>(content.Walk.Parents.ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.Flags, MemoryMarshal.AsBytes<ViewerObjectFlags>(content.Walk.Flags.ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.NameOffsets, MemoryMarshal.AsBytes<uint>(nameOffsets));
		ViewerFormat.WriteSection(output, ViewerSection.Names, names.WrittenSpan);
		ViewerFormat.WriteSection(output, ViewerSection.Worlds, MemoryMarshal.AsBytes<float>(GetWorlds(content.Walk.Places)));
		ViewerFormat.WriteSection(output, ViewerSection.Instances, MemoryMarshal.AsBytes<int>(instances.SelectMany(static instance => (int[])[instance.Object, instance.MatrixObject]).ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceLightmaps, MemoryMarshal.AsBytes<float>(instances.SelectMany(static instance => GetFloats(instance.LightmapPlace)).ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceColors, instances.SelectMany(static instance => GetBytes(instance.Color)).ToArray());
		ViewerFormat.WriteSection(output, ViewerSection.ClassOffsets, MemoryMarshal.AsBytes<uint>(classOffsets));
		ViewerFormat.WriteSection(output, ViewerSection.Classes, MemoryMarshal.AsBytes<ushort>(objectClasses));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceFlags, instances.Select(static instance => (byte)instance.Flags).ToArray());
		return output.WrittenSpan.ToArray();
	}

	/// <summary>
	/// Shortens a name that no person can read.
	/// </summary>
	public static string CutName(string name)
	{
		if (name.Length <= MaxNameLength)
		{
			return name;
		}
		// Half of a character is not valid text.
		int length = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
		return name[..length];
	}

	private static int EstimateSize(int objects, int instances)
	{
		const int BytesPerObject = 2 * sizeof(int) + sizeof(int) + FloatsPerMatrix * sizeof(float) + 8;
		const int BytesPerInstance = 2 * sizeof(int) + 4 * sizeof(float) + sizeof(int) + 1;
		return objects * BytesPerObject + instances * BytesPerInstance + 1024;
	}

	private static ArrayBufferWriter<byte> GetNames(SceneWalk walk, out uint[] offsets)
	{
		ArrayBufferWriter<byte> names = new();
		offsets = new uint[walk.Count + 1];
		for (int i = 0; i < walk.Count; i++)
		{
			Encoding.UTF8.GetBytes(CutName(walk.Objects[i].Name), names);
			offsets[i + 1] = (uint)names.WrittenCount;
		}
		return names;
	}

	private static uint[] GetClasses(SceneWalk walk, NumberedList<string> classes, out ushort[] objectClasses)
	{
		List<ushort> result = [];
		uint[] offsets = new uint[walk.Count + 1];
		for (int i = 0; i < walk.Count; i++)
		{
			foreach (IComponent component in walk.Components[i])
			{
				int number = classes.GetNumber(CutName(GetClassName(component)));
				// No game has so many classes. The search does not find the ones above the limit.
				if (number <= ushort.MaxValue)
				{
					result.Add((ushort)number);
				}
			}
			offsets[i + 1] = (uint)result.Count;
		}
		objectClasses = result.ToArray();
		return offsets;
	}

	private static string GetClassName(IComponent component)
	{
		return component is IMonoBehaviour monoBehaviour && monoBehaviour.TryGetScript(out IMonoScript? script)
			? script.ClassName_R
			: component.ClassName;
	}

	/// <remarks>
	/// System.Numerics multiplies a row by a matrix, so a column of its matrix is a row in the format.
	/// </remarks>
	private static float[] GetWorlds(IReadOnlyList<ScenePlace> places)
	{
		float[] result = new float[FloatsPerMatrix * places.Count];
		Span<float> remaining = result;
		foreach (ScenePlace place in places)
		{
			for (int column = 0; column < 3; column++)
			{
				for (int row = 0; row < 4; row++)
				{
					remaining[column * 4 + row] = ViewerFormat.Finite(place.World[row, column]);
				}
			}
			remaining = remaining[FloatsPerMatrix..];
		}
		return result;
	}

	private static float[] GetFloats(Vector4 vector)
	{
		return [ViewerFormat.Finite(vector.X), ViewerFormat.Finite(vector.Y), ViewerFormat.Finite(vector.Z), ViewerFormat.Finite(vector.W)];
	}

	private static byte[] GetBytes(Vector4 color)
	{
		return [GetByte(color.X), GetByte(color.Y), GetByte(color.Z), GetByte(color.W)];

		static byte GetByte(float value)
		{
			return (byte)MathF.Round(float.Clamp(ViewerFormat.Finite(value), 0, 1) * byte.MaxValue);
		}
	}
}
