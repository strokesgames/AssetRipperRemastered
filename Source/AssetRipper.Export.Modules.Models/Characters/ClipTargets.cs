using AssetRipper.Assets.Generics;
using AssetRipper.Checksum;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Finds what the curves of a clip move when an object plays it.
/// </summary>
/// <remarks>
/// A curve names its target with the path below the object that has the Animator or Animation component. Clips for an Animator
/// have only the CRC32 of the path, legacy clips have the path itself, see <see cref="HashPath"/>. The object itself has the
/// empty path, whose hash is 0.
/// </remarks>
internal sealed class ClipTargets
{
	private readonly CharacterModel model;
	private readonly Dictionary<uint, ITransform> transforms = new();

	/// <param name="animatedObject">The object that has the Animator or Animation component.</param>
	/// <param name="model">The file, with every node and renderer that it will have.</param>
	public ClipTargets(ITransform animatedObject, CharacterModel model)
	{
		this.model = model;
		AnimatedObject = animatedObject;
		Add(animatedObject, "");
	}

	public ITransform AnimatedObject { get; }

	/// <summary>
	/// The hash of a path below the animated object, as it is in the binding of a curve.
	/// </summary>
	public static uint HashPath(string path) => Crc32Algorithm.HashUTF8(path);

	/// <summary>
	/// Finds the Transform and the node that a position, rotation or scale curve moves.
	/// </summary>
	public bool TryGetNode(uint pathHash, [NotNullWhen(true)] out ITransform? transform, [NotNullWhen(true)] out NodeBuilder? node)
	{
		node = null;
		return transforms.TryGetValue(pathHash, out transform) && model.TryGetNode(transform, out node);
	}

	/// <summary>
	/// Finds the renderer and the channel that a blend shape curve moves.
	/// </summary>
	/// <param name="pathHash">The path of the renderer's object.</param>
	/// <param name="shapeHash">The CRC32 of the shape's name, without the prefix "blendShape." of legacy clips.</param>
	/// <param name="renderer">The renderer, whose <see cref="CharacterRenderer.BlendShapes"/> are not null.</param>
	/// <param name="channel">The index in <see cref="BlendShapeLayout.Channels"/>.</param>
	public bool TryGetBlendShape(uint pathHash, uint shapeHash, [NotNullWhen(true)] out CharacterRenderer? renderer, out int channel)
	{
		channel = 0;
		renderer = null;
		return transforms.TryGetValue(pathHash, out ITransform? transform)
			&& model.TryGetRenderer(transform, out renderer)
			&& renderer.BlendShapes is not null
			&& renderer.BlendShapes.TryGetChannel(shapeHash, out channel);
	}

	private void Add(ITransform transform, string path)
	{
		// The path does not say which of two children with the same name is meant, so the first one is used.
		transforms.TryAdd(HashPath(path), transform);
		foreach (ITransform child in transform.Children_C4P.WhereNotNull())
		{
			IGameObject? gameObject = child.GameObject_C4P;
			if (gameObject is not null)
			{
				Add(child, path.Length == 0 ? gameObject.Name.String : $"{path}/{gameObject.Name}");
			}
		}
	}
}
