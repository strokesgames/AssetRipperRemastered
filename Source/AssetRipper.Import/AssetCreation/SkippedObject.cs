using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Takes the place of an asset whose processing failed, so that nothing uses the half processed asset.
/// </summary>
/// <remarks>
/// It is not exported, and references to it are exported as missing references. It has no <see cref="RawDataObject.RawData"/>,
/// because the data of the assets is not kept after they are read.
/// </remarks>
public sealed class SkippedObject : RawDataObject, INamed
{
	private readonly string name;

	/// <param name="assetInfo">The identity of the asset that is replaced.</param>
	/// <param name="name">The name of the asset that is replaced, which may be empty.</param>
	public SkippedObject(AssetInfo assetInfo, string name) : base(assetInfo, [])
	{
		this.name = name;
	}

	/// <summary>
	/// The name of the asset that was replaced.
	/// </summary>
	public Utf8String Name
	{
		get => name.Length == 0 ? $"Skipped{ClassName}_{PathID}" : name;
		set { }
	}
}
