using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.UnityPackages;

/// <summary>
/// A small in-memory game whose assets reference each other and live in nested folders with unusual names.
/// </summary>
internal sealed class TestGame
{
	public const string ParentPathname = "Assets/Art/Matériaux de base/Base Material.mat";
	public const string VariantPathname = "Assets/Art/Variants/Variant.mat";

	/// <summary>
	/// Material variants, which reference their parent material, exist since Unity 2022.1.
	/// </summary>
	public static UnityVersion Version { get; } = new(2022, 3);

	public ProcessedAssetCollection Collection { get; }

	public IMaterial Parent { get; }

	public IMaterial Variant { get; }

	public TestGame()
	{
		Collection = AssetCreator.CreateCollection(Version);

		Parent = Collection.CreateMaterial();
		Parent.Name = "Base Material";
		Parent.OriginalDirectory = "Assets/Art/Matériaux de base";

		Variant = Collection.CreateMaterial();
		Variant.Name = "Variant";
		Variant.OriginalDirectory = "Assets/Art/Variants";
		Variant.Parent_C21P = Parent;

		IMesh mesh = Collection.CreateMesh();
		mesh.Name = "Mesh ü";

		IMonoBehaviour behaviour = Collection.CreateMonoBehaviour();
		behaviour.Name = "Settings";
	}

	public GameData CreateGameData()
	{
		return new((GameBundle)Collection.Bundle, Collection.Version, new BaseManager((s) => { }), null);
	}
}
