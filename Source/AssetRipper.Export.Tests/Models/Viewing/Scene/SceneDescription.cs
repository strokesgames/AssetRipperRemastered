using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The description of a scene as the browser reads it, from the bytes of the answer.
/// </summary>
internal sealed class SceneDescription
{
	private readonly Dictionary<int, byte[]> sections = [];

	private SceneDescription(byte[] answer)
	{
		int position = 8;
		while (position < answer.Length)
		{
			int length = BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(position + 4));
			sections.Add(BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(position)), answer.AsSpan(position + 8, length).ToArray());
			position += 8 + (length + 7) / 8 * 8;
		}

		Header = JsonDocument.Parse(sections[1]).RootElement;
		Parents = Get<int>(2);
		Flags = Get<ViewerObjectFlags>(3);
		Names = GetTexts(Get<uint>(4), sections[5]);
		Worlds = Get<float>(6).Chunk(12).ToArray();
		Instances = Get<int>(7).Chunk(2).Select(pair => (pair[0], pair[1])).ToArray();
		LightmapPlaces = Get<Vector4>(8);
		Colors = Get<byte>(9).Chunk(4).Select(Convert.ToHexString).ToArray();
		Classes = GetClasses(Get<uint>(10), Get<ushort>(11));
		InstanceFlags = Get<ViewerInstanceFlags>(12);
		Groups = Header.GetProperty("groups").EnumerateArray().Select(group => new Group(group.EnumerateArray().Select(number => number.GetInt32()).ToArray())).ToArray();
	}

	public JsonElement Header { get; }

	public int[] Parents { get; }

	public ViewerObjectFlags[] Flags { get; }

	public string[] Names { get; }

	/// <summary>
	/// Three rows of four numbers for each object.
	/// </summary>
	public float[][] Worlds { get; }

	public (int Object, int MatrixObject)[] Instances { get; }

	public Vector4[] LightmapPlaces { get; }

	public string[] Colors { get; }

	public string[][] Classes { get; }

	public ViewerInstanceFlags[] InstanceFlags { get; }

	public Group[] Groups { get; }

	public static SceneDescription Read(ViewerScene scene)
	{
		return new(scene.Description);
	}

	/// <summary>
	/// Builds a prefab, which has no light of its own.
	/// </summary>
	public static SceneDescription Build(params ITransform[] roots)
	{
		return Read(ViewerSceneBuilder.Build("Prefab", true, roots, []));
	}

	/// <summary>
	/// Builds a scene with all assets of a game.
	/// </summary>
	public static SceneDescription Build(ModelTestGame game, params ITransform[] roots)
	{
		return Read(ViewerSceneBuilder.Build("Level", false, roots, game.Collection));
	}

	/// <summary>
	/// Where the browser draws a point of an object: x' = m0 x + m1 y + m2 z + m3, then y' and z'.
	/// </summary>
	public Vector3 Transform(string name, Vector3 point)
	{
		float[] m = Worlds[IndexOf(name)];
		return new Vector3(
			m[0] * point.X + m[1] * point.Y + m[2] * point.Z + m[3],
			m[4] * point.X + m[5] * point.Y + m[6] * point.Z + m[7],
			m[8] * point.X + m[9] * point.Y + m[10] * point.Z + m[11]);
	}

	/// <summary>
	/// The place of an object in the scene.
	/// </summary>
	public Vector3 GetPlace(string name)
	{
		return Transform(name, Vector3.Zero);
	}

	public int IndexOf(string name)
	{
		return Array.IndexOf(Names, name);
	}

	/// <summary>
	/// The names of the objects in a group, with a line between those that the game shows and the others.
	/// </summary>
	public string Describe(Group group)
	{
		string[] names = Instances.Skip(group.First).Take(group.Count).Select(instance => Names[instance.Object]).ToArray();
		return $"{string.Join(", ", names.Take(group.Shown))} | {string.Join(", ", names.Skip(group.Shown))}".Trim();
	}

	/// <summary>
	/// The names of the objects in every group.
	/// </summary>
	public string DescribeGroups()
	{
		return string.Join("; ", Groups.Select(Describe));
	}

	/// <summary>
	/// The names of the objects that something else stands for, each with its flags.
	/// </summary>
	public string DescribeFlags()
	{
		return string.Join(", ", Instances.Zip(InstanceFlags).Where(pair => pair.Second is not ViewerInstanceFlags.None).Select(pair => $"{Names[pair.First.Object]}: {pair.Second}"));
	}

	private T[] Get<T>(int kind) where T : unmanaged
	{
		return MemoryMarshal.Cast<byte, T>(sections[kind]).ToArray();
	}

	private static string[] GetTexts(uint[] offsets, byte[] texts)
	{
		return offsets.Zip(offsets.Skip(1)).Select(pair => Encoding.UTF8.GetString(texts.AsSpan((int)pair.First, (int)(pair.Second - pair.First)))).ToArray();
	}

	private string[][] GetClasses(uint[] offsets, ushort[] numbers)
	{
		string[] names = Header.GetProperty("classes").EnumerateArray().Select(name => name.GetString()!).ToArray();
		return offsets.Zip(offsets.Skip(1)).Select(pair => numbers[(int)pair.First..(int)pair.Second].Select(number => names[number]).ToArray()).ToArray();
	}

	/// <summary>
	/// A group of the header.
	/// </summary>
	internal sealed class Group(int[] numbers)
	{
		public int Mesh => numbers[0];

		public int First => numbers[1];

		public int Count => numbers[2];

		public int Shown => numbers[3];

		public int Lightmap => numbers[4];

		public bool IsMirrored => numbers[5] == 1;

		public int Order => numbers[6];

		/// <summary>
		/// Pairs of a submesh and a material, for example "0:0 1:-1".
		/// </summary>
		public string Parts => string.Join(' ', numbers.Skip(7).Chunk(2).Select(pair => $"{pair[0]}:{pair[1]}"));
	}
}
