using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files.SerializedFiles;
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
	public async Task LightDataFromATypeTreeIsWrittenLikeUnityWritesIt()
	{
		UnityVersion version = new(6000, 3, 30);
		SerializableStructure structure = SerializableTreeType.FromRootNode(CreateLightTypeTree(), true).CreateSerializableStructure();
		byte[] data = Convert.FromHexString(StandardSceneLightHex);
		EndianSpanReader reader = new(data, EndianType.LittleEndian);
		structure.Read(ref reader, version, default, ITypeResolver.Null);
		await Assert.That(reader.Position).IsEqualTo(data.Length);

		MonoBehaviour_2019_1_0_b4 monoBehaviour = AssetCreator.CreateUnsafe<MonoBehaviour_2019_1_0_b4>();
		monoBehaviour.Structure = structure;
		string yaml = GenerateYaml(monoBehaviour);
		await Assert.That(yaml).EndsWith("  m_EditorClassIdentifier:\n" + StandardSceneLightYaml)
			.Because("an asset bundle stores the type tree of the light, which names the struct after its native class and gives it version 0");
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

	/// <summary>
	/// The type tree an asset bundle stores for <see cref="UniversalAdditionalLightDataLayout"/>, after the MonoBehaviour header.
	/// </summary>
	private static TypeTreeNodeStruct CreateLightTypeTree()
	{
		return CreateNode("MonoBehaviour", "Base", 1, TransferMetaFlags.NoTransferFlags,
		[
			CreateStringNode("m_Name"),
			CreateStringNode("m_EditorClassIdentifier"),
			CreateNode("bool", "m_UsePipelineSettings", 1, TransferMetaFlags.AlignBytes, []),
			CreateNode("int", "m_AdditionalLightsShadowResolutionTier", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("bool", "m_CustomShadowLayers", 1, TransferMetaFlags.AlignBytes, []),
			CreateVector2Node("m_LightCookieSize"),
			CreateVector2Node("m_LightCookieOffset"),
			CreateNode("int", "m_SoftShadowQuality", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateRenderingLayerMaskNode("m_RenderingLayersMask"),
			CreateRenderingLayerMaskNode("m_ShadowRenderingLayersMask"),
			CreateNode("int", "m_Version", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("int", "m_LightLayerMask", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("int", "m_ShadowLayerMask", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("unsigned int", "m_RenderingLayers", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("unsigned int", "m_ShadowRenderingLayers", 1, TransferMetaFlags.NoTransferFlags, []),
		]);
	}

	private static TypeTreeNodeStruct CreateRenderingLayerMaskNode(string name)
	{
		return CreateNode("RenderingLayerMask", name, 0, TransferMetaFlags.NoTransferFlags,
		[
			CreateNode("unsigned int", "m_Bits", 1, TransferMetaFlags.NoTransferFlags, []),
		]);
	}

	private static TypeTreeNodeStruct CreateVector2Node(string name)
	{
		return CreateNode("Vector2f", name, 1, TransferMetaFlags.TransferUsingFlowMappingStyle,
		[
			CreateNode("float", "x", 1, TransferMetaFlags.NoTransferFlags, []),
			CreateNode("float", "y", 1, TransferMetaFlags.NoTransferFlags, []),
		]);
	}

	private static TypeTreeNodeStruct CreateStringNode(string name)
	{
		return CreateNode("string", name, 1, TransferMetaFlags.AlignBytes,
		[
			CreateNode("Array", "Array", 1, TransferMetaFlags.NoTransferFlags,
			[
				CreateNode("int", "size", 1, TransferMetaFlags.NoTransferFlags, []),
				CreateNode("char", "data", 1, TransferMetaFlags.NoTransferFlags, []),
			]),
		]);
	}

	private static TypeTreeNodeStruct CreateNode(string typeName, string name, int version, TransferMetaFlags metaFlags, TypeTreeNodeStruct[] subNodes)
	{
		return new TypeTreeNodeStruct(typeName, name, version, metaFlags, subNodes);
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
