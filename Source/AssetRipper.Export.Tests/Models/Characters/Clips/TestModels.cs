using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Makes files whose skinned meshes are only listed, because clips need nothing else.
/// </summary>
internal static class TestModels
{
	extension(ModelTestGame game)
	{
		public CharacterModel CreateModel(ITransform root) => GlbLevelBuilder.BuildCharacterModel([root.GameObject_C4P!], true);

		/// <summary>
		/// Lists a skinned renderer.
		/// </summary>
		/// <param name="model">The file.</param>
		/// <param name="transform">The object with the renderer.</param>
		/// <param name="shapes">The blend shapes, or null for none.</param>
		/// <param name="isHidden">Whether the game does not show it.</param>
		/// <param name="bones">The bones, or none for a mesh that follows its own object.</param>
		public CharacterRenderer AddRenderer(CharacterModel model, ITransform transform, BlendShapeLayout? shapes, bool isHidden, params ITransform[] bones)
		{
			ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(transform, game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(default, new(1, 0, 0), new(0, 1, 0))));
			if (!model.TryGetNode(transform, out NodeBuilder? node))
			{
				throw new ArgumentException("The object is not in the file.", nameof(transform));
			}
			CharacterRenderer result = new(transform, renderer, model.Scene.AddNode(node), bones.Length == 0 ? [transform] : bones, shapes, isHidden);
			model.AddRenderer(result);
			return result;
		}
	}
}
