using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// A GLB file with the skinned meshes and clips of some objects.
/// </summary>
internal sealed class ClipTestFile
{
	private ClipTestFile(CharacterModel model, ModelRoot content)
	{
		Model = model;
		Content = content;
	}

	/// <summary>
	/// What the file was made from.
	/// </summary>
	public CharacterModel Model { get; }

	/// <summary>
	/// The file after it was written and read again, with validation.
	/// </summary>
	public ModelRoot Content { get; }

	/// <summary>
	/// The lines that the export writes to the log.
	/// </summary>
	public string Report => string.Join('\n', Model.Report.GetLines());

	/// <summary>
	/// The names of the animations in their order.
	/// </summary>
	public string AnimationNames => string.Join(", ", Content.LogicalAnimations.Select(animation => animation.Name));

	public static ClipTestFile CreatePrefab(ITransform root) => Create(false, new ClipStep(), root);

	public static ClipTestFile CreateScene(params ITransform[] roots) => Create(true, new ClipStep(), roots);

	public static ClipTestFile Create(bool isScene, ClipStep step, params ITransform[] roots)
	{
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel(roots.Select(root => root.GameObject_C4P!), isScene);
		new SkinStep().AddTo(model);
		step.AddTo(model);
		using MemoryStream stream = new();
		if (!GlbWriter.TryWrite(model.Scene, model.NodeNames.Restore, stream, out string? errorMessage))
		{
			throw new InvalidOperationException(errorMessage);
		}
		return new ClipTestFile(model, ModelRoot.ReadGLB(new MemoryStream(stream.ToArray())));
	}

	/// <summary>
	/// What an animation moves, for example "Hips.translation Spine.rotation". The nodes are in the order of the file.
	/// </summary>
	public string GetTargets(string animation) => GetTargets(Content, animation);

	/// <inheritdoc cref="GetTargets(string)"/>
	public static string GetTargets(ModelRoot content, string animation)
	{
		return string.Join(' ', FindAnimation(content, animation).Channels
			.OrderBy(channel => channel.TargetNode.LogicalIndex)
			.Select(channel => $"{channel.TargetNode.Name}.{channel.TargetNodePath}"));
	}

	/// <summary>
	/// The place of a node next to its parent at a time of an animation, in Unity's coordinate system.
	/// </summary>
	public Vector3 GetPosition(string animation, string node, float time) => GetPosition(Content, animation, node, time);

	/// <inheritdoc cref="GetPosition(string, string, float)"/>
	public static Vector3 GetPosition(ModelRoot content, string animation, string node, float time)
	{
		AnimationChannel channel = FindAnimation(content, animation).Channels.Single(channel => channel.TargetNode.Name == node && channel.TargetNodePath == PropertyPath.translation);
		Vector3 value = channel.GetTranslationSampler().CreateCurveSampler().GetPoint(time);
		return new Vector3(-value.X, value.Y, value.Z);
	}

	public static Animation FindAnimation(ModelRoot content, string name) => content.LogicalAnimations.Single(animation => animation.Name == name);
}
