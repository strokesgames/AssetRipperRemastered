using AsmResolver.DotNet;
using AssetRipper.Assets.Cloning;
using AssetRipper.Assets.IO.Writing;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Import.Tests;

/// <summary>
/// Reading MonoBehaviours with fields of the Unity 6 engine struct <c>UnityEngine.RenderingLayerMask</c>.
/// </summary>
internal class RenderingLayerMaskTests
{
	/// <summary>
	/// The serialized fields of URP 17.2's <c>UniversalAdditionalLightData</c>, in declaration order.
	/// </summary>
	/// <remarks>
	/// URP declares them private with <c>SerializeField</c>, which Unity serializes like these public fields; its enums are stored
	/// as integers. Unity stores 60 bytes for this layout. Before the mask fields were understood, 52 were read.
	/// </remarks>
	private class UniversalAdditionalLightDataLayout : UnityEngine.MonoBehaviour
	{
		public bool m_UsePipelineSettings = false;
		public int m_AdditionalLightsShadowResolutionTier = 0;
		public bool m_CustomShadowLayers = false;
		public UnityEngine.Vector2 m_LightCookieSize = default;
		public UnityEngine.Vector2 m_LightCookieOffset = default;
		public int m_SoftShadowQuality = 0;
		public UnityEngine.RenderingLayerMask m_RenderingLayersMask = default;
		public UnityEngine.RenderingLayerMask m_ShadowRenderingLayersMask = default;
		public int m_Version = 0;
		public int m_LightLayerMask = 0;
		public int m_ShadowLayerMask = 0;
		public uint m_RenderingLayers = 0;
		public uint m_ShadowRenderingLayers = 0;
	}

	private static readonly UnityVersion Version = new(6000, 2, 9);

	/// <summary>
	/// Field values in little endian order; the two masks are 5 and 0x80000001.
	/// </summary>
	private const string LightDataHex =
		"01000000" + "02000000" + "00000000" + "0000803F0000803F" + "0000000000000000" + "01000000"
		+ "05000000" + "01000080"
		+ "04000000" + "01000000" + "01000000" + "01000000" + "01000000";

	[Test]
	public async Task LightDataWithRenderingLayerMasksIsReadCompletely()
	{
		byte[] data = Convert.FromHexString(LightDataHex);
		SerializableStructure structure = CreateStructure();
		EndianSpanReader reader = new(data, EndianType.LittleEndian);
		structure.Read(ref reader, Version, default, ITypeResolver.Null);
		int position = reader.Position;

		using (Assert.Multiple())
		{
			await Assert.That(data.Length).IsEqualTo(60);
			await Assert.That(position).IsEqualTo(data.Length);
			await Assert.That(structure["m_RenderingLayersMask"].AsAsset).IsTypeOf<RenderingLayerMask>();
			await Assert.That(((RenderingLayerMask)structure["m_RenderingLayersMask"].AsAsset).Bits).IsEqualTo(5u);
			await Assert.That(((RenderingLayerMask)structure["m_ShadowRenderingLayersMask"].AsAsset).Bits).IsEqualTo(0x80000001u);
			await Assert.That(structure["m_Version"].AsInt32).IsEqualTo(4);
			await Assert.That(structure["m_ShadowRenderingLayers"].AsUInt32).IsEqualTo(1u);
		}

		using MemoryStream stream = new();
		using AssetWriter writer = new(stream, AssetCreator.CreateCollection(Version));
		structure.Write(writer);
		await Assert.That(Convert.ToHexString(stream.ToArray())).IsEqualTo(LightDataHex);
	}

	[Test]
	public async Task RenderingLayerMasksSurviveCloning()
	{
		byte[] data = Convert.FromHexString(LightDataHex);
		SerializableStructure structure = CreateStructure();
		EndianSpanReader reader = new(data, EndianType.LittleEndian);
		structure.Read(ref reader, Version, default, ITypeResolver.Null);

		PPtrConverter converter = new(AssetCreator.CreateCollection(Version), AssetCreator.CreateCollection(Version));
		SerializableStructure clone = structure.DeepClone(converter);
		RenderingLayerMask original = (RenderingLayerMask)structure["m_ShadowRenderingLayersMask"].AsAsset;
		RenderingLayerMask copy = (RenderingLayerMask)clone["m_ShadowRenderingLayersMask"].AsAsset;

		using (Assert.Multiple())
		{
			await Assert.That(copy).IsNotSameReferenceAs(original);
			await Assert.That(copy.Bits).IsEqualTo(0x80000001u);
		}
	}

	[Test]
	public async Task UnreadMasksDefaultToNoLayers()
	{
		SerializableStructure structure = CreateStructure();
		structure.InitializeFields(Version);
		await Assert.That(((RenderingLayerMask)structure["m_RenderingLayersMask"].AsAsset).Bits).IsEqualTo(0u);
	}

	private static SerializableStructure CreateStructure()
	{
		ModuleDefinition module = ModuleDefinition.FromFile(typeof(UniversalAdditionalLightDataLayout).Assembly.Location);
		TypeDefinition type = module.GetAllTypes().Single(type => type.FullName == typeof(UniversalAdditionalLightDataLayout).FullName);
		FieldSerializer serializer = new(Version, module.RuntimeContext);
		if (!serializer.TryCreateSerializableType(type, out SerializableType? serializableType, out string? failureReason))
		{
			throw new InvalidOperationException(failureReason);
		}
		return serializableType.CreateSerializableStructure();
	}
}
