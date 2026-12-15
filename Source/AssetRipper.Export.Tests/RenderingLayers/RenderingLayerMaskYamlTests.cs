using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.Yaml;
using System.Globalization;

namespace AssetRipper.Export.Tests.RenderingLayers;

/// <summary>
/// YAML export of MonoBehaviours with fields of the Unity 6 engine struct <c>UnityEngine.RenderingLayerMask</c>.
/// </summary>
internal class RenderingLayerMaskYamlTests
{
	/// <summary>
	/// The serialized fields of URP 17.2's <c>UniversalAdditionalLightData</c>, in declaration order.
	/// </summary>
	/// <remarks>
	/// URP declares them private with <c>SerializeField</c>, which Unity serializes like these public fields; its enums are stored as integers.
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

	/// <summary>
	/// The light of the URP 17.3 "Standard" scene template: the binary data a player build stores for it.
	/// </summary>
	private const string StandardSceneLightHex =
		"01000000" + "02000000" + "00000000" + "0000803F0000803F" + "0000000000000000" + "01000000"
		+ "01000000" + "01000000"
		+ "04000000" + "01000000" + "01000000" + "01000000" + "01000000";

	/// <summary>
	/// The script fields of that light, exactly as the Unity 6.3 editor writes them in the scene template.
	/// </summary>
	private const string StandardSceneLightYaml = """
		  m_UsePipelineSettings: 1
		  m_AdditionalLightsShadowResolutionTier: 2
		  m_CustomShadowLayers: 0
		  m_LightCookieSize: {x: 1, y: 1}
		  m_LightCookieOffset: {x: 0, y: 0}
		  m_SoftShadowQuality: 1
		  m_RenderingLayersMask:
		    serializedVersion: 0
		    m_Bits: 1
		  m_ShadowRenderingLayersMask:
		    serializedVersion: 0
		    m_Bits: 1
		  m_Version: 4
		  m_LightLayerMask: 1
		  m_ShadowLayerMask: 1
		  m_RenderingLayers: 1
		  m_ShadowRenderingLayers: 1

		""";

	[Test]
	public async Task LightDataIsWrittenLikeUnityWritesIt()
	{
		UnityVersion version = new(6000, 3, 30);
		SerializableStructure structure = CreateStructure(version);
		byte[] data = Convert.FromHexString(StandardSceneLightHex);
		EndianSpanReader reader = new(data, EndianType.LittleEndian);
		structure.Read(ref reader, version, default, ITypeResolver.Null);
		await Assert.That(reader.Position).IsEqualTo(data.Length);

		MonoBehaviour_2019_1_0_b4 monoBehaviour = AssetCreator.CreateUnsafe<MonoBehaviour_2019_1_0_b4>();
		monoBehaviour.Structure = structure;
		string yaml = GenerateYaml(monoBehaviour);
		await Assert.That(yaml).EndsWith("  m_EditorClassIdentifier:\n" + StandardSceneLightYaml);
	}

	[Test]
	[Arguments(0u, "0")]
	[Arguments(0x80000001u, "2147483649")]
	[Arguments(uint.MaxValue, "4294967295")]
	public async Task MaskIsWrittenAsAnUnsignedInteger(uint bits, string expected)
	{
		RenderingLayerMask mask = new();
		mask.Bits = bits;
		YamlMappingNode node = (YamlMappingNode)new YamlWalker().ExportYamlNode(mask);
		using (Assert.Multiple())
		{
			await Assert.That(node.Children.Count).IsEqualTo(2);
			await Assert.That(node.Children[0].Key.ToString()).IsEqualTo("serializedVersion");
			await Assert.That(node.Children[0].Value.ToString()).IsEqualTo("0");
			await Assert.That(node.Children[1].Key.ToString()).IsEqualTo("m_Bits");
			await Assert.That(node.Children[1].Value.ToString()).IsEqualTo(expected);
		}
	}

	private static SerializableStructure CreateStructure(UnityVersion version)
	{
		ModuleDefinition module = ModuleDefinition.FromFile(typeof(UniversalAdditionalLightDataLayout).Assembly.Location);
		TypeDefinition type = module.GetAllTypes().Single(type => type.FullName == typeof(UniversalAdditionalLightDataLayout).FullName);
		FieldSerializer serializer = new(version, module.RuntimeContext);
		if (!serializer.TryCreateSerializableType(type, out SerializableType? serializableType, out string? failureReason))
		{
			throw new InvalidOperationException(failureReason);
		}
		return serializableType.CreateSerializableStructure();
	}

	private static string GenerateYaml(MonoBehaviour_2019_1_0_b4 monoBehaviour)
	{
		using StringWriter stringWriter = new(CultureInfo.InvariantCulture);
		stringWriter.NewLine = "\n";
		YamlWriter writer = new();
		writer.WriteHead(stringWriter);
		writer.WriteDocument(new YamlWalker().ExportYamlDocument(monoBehaviour, 1));
		writer.WriteTail(stringWriter);
		return stringWriter.ToString();
	}
}
