using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Reads the description of a scene back, in the same way as the browser.
/// </summary>
/// <remarks>
/// A saved object is made from this, so nothing can be at another place or have another look than in the picture.
/// </remarks>
internal sealed class SceneDescriptionReader
{
	private const int SectionHeadSize = 2 * sizeof(int);
	private const int NumbersPerWorld = 12;

	private readonly Dictionary<ViewerSection, ReadOnlyMemory<byte>> sections = new();

	public SceneDescriptionReader(ViewerScene scene)
	{
		ReadOnlyMemory<byte> data = scene.Description;
		// The file starts with the magic number and the version, which have the size of a section head.
		for (int at = SectionHeadSize; at < data.Length;)
		{
			int kind = BinaryPrimitives.ReadInt32LittleEndian(data.Span[at..]);
			int length = BinaryPrimitives.ReadInt32LittleEndian(data.Span[(at + sizeof(int))..]);
			at += SectionHeadSize;
			sections[(ViewerSection)kind] = data.Slice(at, length);
			at += length + (-length & 7);
		}
		using JsonDocument document = JsonDocument.Parse(sections[ViewerSection.Header]);
		Header = document.RootElement.Clone();
	}

	/// <summary>
	/// The part of the description that is JSON.
	/// </summary>
	public JsonElement Header { get; }

	/// <summary>
	/// Gets the matrix that brings something from the space of an object into the space of the scene.
	/// </summary>
	/// <param name="index">The number of the object.</param>
	public Matrix4x4 GetWorld(int index)
	{
		ReadOnlySpan<float> m = MemoryMarshal.Cast<byte, float>(sections[ViewerSection.Worlds].Span).Slice(NumbersPerWorld * index, NumbersPerWorld);
		return new Matrix4x4(
			m[0], m[4], m[8], 0,
			m[1], m[5], m[9], 0,
			m[2], m[6], m[10], 0,
			m[3], m[7], m[11], 1);
	}

	/// <summary>
	/// Everything that the scene can draw, also what the game does not show.
	/// </summary>
	public IEnumerable<SceneInstance> GetInstances()
	{
		foreach (JsonElement group in Header.GetProperty("groups"u8).EnumerateArray())
		{
			int[] numbers = group.EnumerateArray().Select(static number => number.GetInt32()).ToArray();
			(int, int)[] parts = numbers.Skip(7).Chunk(2).Select(static pair => (pair[0], pair[1])).ToArray();
			for (int i = numbers[1]; i < numbers[1] + numbers[2]; i++)
			{
				ReadOnlySpan<int> objects = MemoryMarshal.Cast<byte, int>(sections[ViewerSection.Instances].Span).Slice(2 * i, 2);
				uint color = MemoryMarshal.Cast<byte, uint>(sections[ViewerSection.InstanceColors].Span)[i];
				ViewerInstanceFlags flags = (ViewerInstanceFlags)sections[ViewerSection.InstanceFlags].Span[i];
				yield return new SceneInstance(objects[0], objects[1], numbers[0], numbers[5] == 1, color, flags, parts);
			}
		}
	}
}
