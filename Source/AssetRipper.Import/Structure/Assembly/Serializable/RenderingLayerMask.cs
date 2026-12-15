using AssetRipper.Assets;
using AssetRipper.Assets.Cloning;
using AssetRipper.Assets.IO.Writing;
using AssetRipper.Assets.Traversal;
using AssetRipper.IO.Endian;

namespace AssetRipper.Import.Structure.Assembly.Serializable;

/// <summary>
/// The engine struct <c>UnityEngine.RenderingLayerMask</c> as it appears in MonoBehaviour fields, such as the rendering layers
/// of the Universal Render Pipeline's lights and decal projectors.
/// </summary>
/// <remarks>
/// Unity serializes this struct natively as a single 32 bit mask named <c>m_Bits</c>, even though the managed field is private
/// and has no <c>SerializeField</c> attribute, and writes it to YAML as a mapping that begins with <c>serializedVersion: 0</c>.
/// The generated engine types have no equivalent, so this class supplies one.
/// </remarks>
public sealed class RenderingLayerMask : UnityAssetBase
{
	/// <summary>
	/// The version Unity writes for this struct.
	/// </summary>
	/// <remarks>
	/// Unity writes <c>serializedVersion</c> whenever it differs from 1, but the YAML walker only writes values above 1,
	/// so <see cref="WalkEditor(AssetWalker)"/> emits it as an explicit field.
	/// </remarks>
	public const int UnitySerializedVersion = 0;

	private const string SerializedVersionFieldName = "serializedVersion";
	private const string BitsFieldName = "m_Bits";

	/// <summary>
	/// The mask of rendering layers, one bit per layer.
	/// </summary>
	public uint Bits { get; set; }

	/// <inheritdoc/>
	public override int SerializedVersion => UnitySerializedVersion;

	/// <inheritdoc/>
	public override void ReadEditor(ref EndianSpanReader reader)
	{
		Bits = reader.ReadUInt32();
	}

	/// <inheritdoc/>
	public override void ReadRelease(ref EndianSpanReader reader)
	{
		Bits = reader.ReadUInt32();
	}

	/// <inheritdoc/>
	public override void WriteEditor(AssetWriter writer)
	{
		writer.Write(Bits);
	}

	/// <inheritdoc/>
	public override void WriteRelease(AssetWriter writer)
	{
		writer.Write(Bits);
	}

	/// <summary>
	/// Walk this struct with the field layout Unity writes to YAML, including its explicit <c>serializedVersion</c>.
	/// </summary>
	/// <param name="walker">A walker for traversal.</param>
	public override void WalkEditor(AssetWalker walker)
	{
		if (walker.EnterAsset(this))
		{
			if (walker.EnterField(this, SerializedVersionFieldName))
			{
				walker.VisitPrimitive(UnitySerializedVersion);
				walker.ExitField(this, SerializedVersionFieldName);
			}
			walker.DivideAsset(this);
			WalkBits(walker);
			walker.ExitAsset(this);
		}
	}

	/// <inheritdoc/>
	public override void WalkRelease(AssetWalker walker)
	{
		WalkEditor(walker);
	}

	/// <summary>
	/// Walk this struct with only its data field.
	/// </summary>
	/// <param name="walker">A walker for traversal.</param>
	public override void WalkStandard(AssetWalker walker)
	{
		if (walker.EnterAsset(this))
		{
			WalkBits(walker);
			walker.ExitAsset(this);
		}
	}

	private void WalkBits(AssetWalker walker)
	{
		if (walker.EnterField(this, BitsFieldName))
		{
			walker.VisitPrimitive(Bits);
			walker.ExitField(this, BitsFieldName);
		}
	}

	/// <inheritdoc/>
	public override void CopyValues(IUnityAssetBase? source, PPtrConverter converter)
	{
		Bits = source is RenderingLayerMask mask ? mask.Bits : default;
	}

	/// <inheritdoc/>
	public override void Reset()
	{
		Bits = default;
	}

	/// <inheritdoc/>
	public override bool? AddToEqualityComparer(IUnityAssetBase other, AssetEqualityComparer comparer)
	{
		return other is RenderingLayerMask mask && Bits == mask.Bits;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"{nameof(RenderingLayerMask)} {Bits}";
	}
}
