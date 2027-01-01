using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// Makes scenes of the viewer whose description is written by hand, so a test decides everything that the browser would draw.
/// </summary>
internal sealed class SceneTestBuilder
{
	/// <summary>
	/// A material as in the format, solid and white.
	/// </summary>
	public const string White = """{"name":"White","shader":"Game/Paint","color":[1,1,1,1],"texture":-1,"st":[1,1,0,0],"blend":[1,0],"cull":2,"depth":true,"cutoff":0,"queue":2000,"unlit":false}""";

	private const uint NoColor = uint.MaxValue;

	private readonly List<ITransform> transforms = [];
	private readonly List<int> parents = [];
	private readonly List<Matrix4x4> worlds = [];
	private readonly List<GeometrySource> meshes = [];
	private readonly List<string> materials = [White];
	private readonly List<ViewerTexture> textures = [];
	private readonly List<string> textureInfos = [];
	private readonly List<string> groups = [];
	private readonly List<int> instances = [];
	private readonly List<uint> colors = [];
	private readonly List<string> missing = [];
	private readonly Dictionary<ITransform, ViewerInstanceFlags> flags = [];
	private readonly HashSet<ITransform> mirrored = [];

	public SceneTestBuilder(params ITransform[] roots)
	{
		foreach (ITransform root in roots)
		{
			Add(root, -1);
		}
	}

	private void Add(ITransform transform, int parent)
	{
		int index = transforms.Count;
		transforms.Add(transform);
		parents.Add(parent);
		worlds.Add(transform.ToTransformation().Matrix * (parent < 0 ? Matrix4x4.Identity : worlds[parent]));
		foreach (ITransform? child in transform.Children_C4P)
		{
			Add(child!, index);
		}
	}

	public int IndexOf(ITransform transform)
	{
		return transforms.IndexOf(transform);
	}

	public Matrix4x4 GetWorld(ITransform transform)
	{
		return worlds[IndexOf(transform)];
	}

	/// <summary>
	/// Puts an object at another place than its data says, like the anchors of a RectTransform do.
	/// </summary>
	public void SetWorld(ITransform transform, Matrix4x4 world)
	{
		worlds[IndexOf(transform)] = world;
	}

	/// <summary>
	/// Adds a material of the format, see <see cref="White"/>, and returns its number.
	/// </summary>
	public int AddMaterial(string json)
	{
		materials.Add(json);
		return materials.Count - 1;
	}

	/// <summary>
	/// Adds a texture and returns its number.
	/// </summary>
	public int AddTexture(ViewerTexture texture, int wrapU = 0, int wrapV = 0, bool isPoint = false, string encoding = "color")
	{
		textures.Add(texture);
		textureInfos.Add($$"""{"name":"Picture","format":"DXT1","w":4,"h":4,"levels":1,"bits":4,"wrap":[{{wrapU}},{{wrapV}}],"point":{{(isPoint ? "true" : "false")}},"encoding":"{{encoding}}"}""");
		return textures.Count - 1;
	}

	/// <summary>
	/// Draws a mesh in the space of its object, with one submesh and the material 0.
	/// </summary>
	public void Draw(ITransform transform, GeometrySource mesh)
	{
		Draw(transform, transform, mesh, NoColor, (0, 0));
	}

	/// <param name="transform">The object with the renderer.</param>
	/// <param name="matrixTransform">The object whose space the vertices are in, or null for the space of the scene.</param>
	/// <param name="mesh">The mesh.</param>
	/// <param name="color">The color of the instance as RGBA bytes.</param>
	/// <param name="parts">Submeshes with their materials.</param>
	public void Draw(ITransform transform, ITransform? matrixTransform, GeometrySource mesh, uint color = NoColor, params (int SubMesh, int Material)[] parts)
	{
		int number = meshes.IndexOf(mesh);
		if (number < 0)
		{
			number = meshes.Count;
			meshes.Add(mesh);
		}
		groups.Add($"[{number},{instances.Count / 2},1,1,-1,{(mirrored.Contains(transform) ? 1 : 0)},0,{string.Join(',', parts.Select(part => $"{part.SubMesh},{part.Material}"))}]");
		instances.Add(IndexOf(transform));
		instances.Add(matrixTransform is null ? -1 : IndexOf(matrixTransform));
		colors.Add(color);
	}

	/// <summary>
	/// Adds something that the viewer cannot draw.
	/// </summary>
	public void AddMissing(string kind, ITransform transform)
	{
		missing.Add($$"""{"kind":"{{kind}}","count":1,"objects":[{{IndexOf(transform)}}]}""");
	}

	/// <summary>
	/// Says that something else stands for what is drawn at an object.
	/// </summary>
	public void SetFlags(ITransform transform, ViewerInstanceFlags value)
	{
		flags.Add(transform, value);
	}

	/// <summary>
	/// Says that the game turns the triangles around that are drawn at an object after this.
	/// </summary>
	public void SetMirrored(ITransform transform)
	{
		mirrored.Add(transform);
	}

	public ViewerScene Build()
	{
		IGameObject[] objects = transforms.Select(transform => transform.GameObject_C4P!).ToArray();
		return new ViewerScene()
		{
			Name = "Level",
			Token = "0123456789abcdef",
			Objects = objects,
			Parents = parents,
			Meshes = meshes,
			Textures = textures,
			Chunks = [],
			Description = Describe(),
			Drawable = new HashSet<IRenderer>(),
			LowerDetails = new HashSet<IRenderer>(),
		};
	}

	private byte[] Describe()
	{
		string header = $$"""{"linear":true,"materials":[{{string.Join(',', materials)}}],"textures":[{{string.Join(',', textureInfos)}}],"groups":[{{string.Join(',', groups)}}],"missing":[{{string.Join(',', missing)}}]}""";
		float[] matrices = worlds.SelectMany(m => new float[] { m.M11, m.M21, m.M31, m.M41, m.M12, m.M22, m.M32, m.M42, m.M13, m.M23, m.M33, m.M43 }).ToArray();
		ArrayBufferWriter<byte> output = new();
		ViewerFormat.WriteStart(output);
		ViewerFormat.WriteSection(output, ViewerSection.Header, Encoding.UTF8.GetBytes(header));
		// An odd length, so that whoever forgets the padding reads nonsense.
		ViewerFormat.WriteSection(output, ViewerSection.Names, "odd"u8);
		ViewerFormat.WriteSection(output, ViewerSection.Worlds, MemoryMarshal.AsBytes<float>(matrices));
		ViewerFormat.WriteSection(output, ViewerSection.Instances, MemoryMarshal.AsBytes<int>(instances.ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceColors, MemoryMarshal.AsBytes<uint>(colors.ToArray()));
		ViewerFormat.WriteSection(output, ViewerSection.InstanceFlags, instances.Chunk(2).Select(pair => (byte)flags.GetValueOrDefault(transforms[pair[0]])).ToArray());
		return output.WrittenSpan.ToArray();
	}
}
