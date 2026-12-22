using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// One file while it is built: the hierarchy with a node for every Transform, and what the <see cref="ICharacterStep"/>s add to it.
/// </summary>
/// <param name="scene">The content of the file.</param>
/// <param name="assets">The meshes and materials of the file.</param>
/// <param name="isScene">Whether the file is a scene, and not a prefab.</param>
internal sealed class CharacterModel(SceneBuilder scene, IModelAssets assets, bool isScene)
{
	private readonly Dictionary<ITransform, NodeBuilder> nodes = new();
	private readonly List<ITransform> transforms = [];
	private readonly Dictionary<ITransform, CharacterRenderer> renderersByTransform = new();
	private readonly List<CharacterRenderer> renderers = [];

	public SceneBuilder Scene { get; } = scene;

	public IModelAssets Assets { get; } = assets;

	public bool IsScene { get; } = isScene;

	/// <summary>
	/// The working names of the nodes and mesh instances.
	/// </summary>
	public ModelNodeNames NodeNames { get; } = new();

	/// <summary>
	/// What did not end up in the file as it is in the game, and why.
	/// </summary>
	public CharacterReport Report { get; } = new();

	/// <summary>
	/// Every Transform with a node, parents before their children.
	/// </summary>
	public IReadOnlyList<ITransform> Transforms => transforms;

	/// <summary>
	/// The skinned renderers in the file, in the order of <see cref="Transforms"/>.
	/// </summary>
	public IReadOnlyList<CharacterRenderer> Renderers => renderers;

	/// <summary>
	/// Remembers the node of a Transform.
	/// </summary>
	public void AddNode(ITransform transform, NodeBuilder node)
	{
		// In a damaged file, a parent can list the same child twice. The first one is the one that clips and skins use.
		if (nodes.TryAdd(transform, node))
		{
			transforms.Add(transform);
		}
	}

	public bool TryGetNode(ITransform transform, [NotNullWhen(true)] out NodeBuilder? node) => nodes.TryGetValue(transform, out node);

	/// <summary>
	/// Remembers a skinned renderer whose mesh was added to <see cref="Scene"/>.
	/// </summary>
	public void AddRenderer(CharacterRenderer renderer)
	{
		renderersByTransform.Add(renderer.Transform, renderer);
		renderers.Add(renderer);
	}

	public bool TryGetRenderer(ITransform transform, [NotNullWhen(true)] out CharacterRenderer? renderer) => renderersByTransform.TryGetValue(transform, out renderer);
}
