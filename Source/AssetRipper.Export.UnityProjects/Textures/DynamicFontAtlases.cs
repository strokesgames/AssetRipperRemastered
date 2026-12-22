using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_28;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// The atlas textures of all font assets that add characters at run time.
/// </summary>
/// <remarks>
/// The font assets are only searched when the first texture is looked up, because few games have a texture that needs it.
/// </remarks>
internal sealed class DynamicFontAtlases
{
	private HashSet<ITexture2D>? atlases;

	/// <summary>
	/// Whether the texture is an atlas of a dynamic font asset in the same game.
	/// </summary>
	public bool Contains(ITexture2D texture)
	{
		atlases ??= Find(texture.Collection.Bundle.FetchAssetsInHierarchy());
		return atlases.Contains(texture);
	}

	private static HashSet<ITexture2D> Find(IEnumerable<IUnityObjectBase> assets)
	{
		HashSet<ITexture2D> result = [];
		foreach (IUnityObjectBase asset in assets)
		{
			if (asset is not IMonoBehaviour monoBehaviour || !IsFontAsset(monoBehaviour.ScriptP))
			{
				continue;
			}

			// The population mode is Static (0), Dynamic (1) or DynamicOS (2). Static font assets keep the atlas they were made with.
			SerializableStructure? structure = monoBehaviour.LoadStructure();
			if (structure is null
				|| !structure.TryGetField("m_AtlasPopulationMode", out SerializableValue populationMode)
				|| populationMode.AsInt32 == 0
				|| !structure.TryGetField("m_AtlasTextures", out SerializableValue textures))
			{
				continue;
			}

			foreach (IPPtr pptr in textures.AsAssetArray.OfType<IPPtr>())
			{
				if (monoBehaviour.Collection.TryGetAsset(pptr.FileID, pptr.PathID, out ITexture2D? texture))
				{
					result.Add(texture);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Whether the script is TextMesh Pro's <c>TMP_FontAsset</c> or the <c>FontAsset</c> of UI Toolkit, which has the same fields.
	/// </summary>
	private static bool IsFontAsset(IMonoScript? script)
	{
		return script is not null && (script.ClassName_R == "TMP_FontAsset" || script.ClassName_R == "FontAsset");
	}
}
