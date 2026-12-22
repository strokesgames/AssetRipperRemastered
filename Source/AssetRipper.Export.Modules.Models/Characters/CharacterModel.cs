using AssetRipper.Export.Modules.Models.Characters.Skins;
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
	private readonly List<(ITransform Transform, NodeBuilder Node, NodeBuilder? Parent)> hierarchy = [];
	private readonly Dictionary<ITransform, NodeBuilder> nodes = new();
	private readonly HashSet<ITransform> transformsInPlace = [];
	private readonly List<ITransform> transforms = [];
	private readonly Dictionary<ITransform, CharacterRenderer> renderersByTransform = new();
	private readonly List<CharacterRenderer> renderers = [];

	public SceneBuilder Scene { get; } = scene;

	public IModelAssets Assets { get; } = assets;

	public bool IsScene { get; } = isScene;

	/// <summary>
	/// The meshes that have no skeleton in the game.
	/// </summary>
	public RigidMeshes RigidMeshes { get; } = new();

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
	/// The skinned renderers of the game that belong into the file, in the order of <see cref="Transforms"/>.
	/// </summary>
	public IReadOnlyList<SkinnedRenderer> SkinnedRenderers { get; private set; } = [];

	/// <summary>
	/// The skinned renderers whose meshes are in the file, in the same order.
	/// </summary>
	public IReadOnlyList<CharacterRenderer> Renderers => renderers;

	/// <summary>
	/// Remembers the node of a Transform. It has no parent until <see cref="ConnectNodes"/>.
	/// </summary>
	public void AddNode(ITransform transform, NodeBuilder node, NodeBuilder? parent)
	{
		hierarchy.Add((transform, node, parent));
		// In a damaged file, an object can come more than once, and also below another object than the one that it names as its
		// parent. Clips and skins use its first node that is below the right one.
		bool isInPlace = transform.Father_C4P is not { } father || IsInPlace(father) && nodes[father] == parent;
		if (nodes.TryAdd(transform, node))
		{
			transforms.Add(transform);
		}
		else if (isInPlace && !IsInPlace(transform))
		{
			nodes[transform] = node;
		}
		if (isInPlace)
		{
			transformsInPlace.Add(transform);
		}
	}

	/// <summary>
	/// Whether the node of an object is below those of all its parents. Only then, two objects with the same root are connected in
	/// the file as well.
	/// </summary>
	public bool IsInPlace(ITransform transform) => transformsInPlace.Contains(transform);

	/// <summary>
	/// Builds the hierarchy when all of its nodes are known.
	/// </summary>
	/// <remarks>
	/// A node cannot change its parent later, and the bones of all skinned renderers together decide where an armature comes
	/// between two nodes.
	/// </remarks>
	public void ConnectNodes()
	{
		SkinnedRenderers = new SkinnedRendererFinder(this).Find();
		Armatures armatures = new(this, SkinnedRenderers.Select(renderer => renderer.Bones).Where(bones => bones.Problem == SkinProblem.None).ToArray());
		foreach ((ITransform transform, NodeBuilder node, NodeBuilder? parent) in hierarchy)
		{
			if (nodes[transform] == node && armatures.TryGetNode(transform, out NodeBuilder? armature))
			{
				parent?.AddNode(armature);
				armature.AddNode(node);
			}
			else
			{
				parent?.AddNode(node);
			}
		}
	}

	public bool TryGetNode(ITransform transform, [NotNullWhen(true)] out NodeBuilder? node) => nodes.TryGetValue(transform, out node);

	/// <summary>
	/// Gets the node of a Transform that is known to be in the file.
	/// </summary>
	public NodeBuilder GetNode(ITransform transform) => nodes[transform];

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
