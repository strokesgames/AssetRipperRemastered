using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for recognizing generated shaders and rebuilding their blackboard from the parsed shader.
/// </summary>
internal class ShaderGraphMetadataTests
{
	private static ISerializedShader CreateShader(string name, params (string Key, string Value)[] tags)
	{
		IShader shader = AssetCreator.CreateCollection(new UnityVersion(6000, 0, 79)).CreateShader();
		ISerializedShader parsed = shader.ParsedForm!;
		parsed.Name = name;
		ISerializedSubShader subShader = parsed.SubShaders.AddNew();
		foreach ((string key, string value) in tags)
		{
			subShader.Tags.Tags.Add(key, value);
		}
		return parsed;
	}

	private static ISerializedProperty AddProperty(ISerializedShader shader, string name, string description, SerializedPropertyType type, SerializedPropertyFlag flags = SerializedPropertyFlag.None, params string[] attributes)
	{
		ISerializedProperty property = shader.PropInfo.Props.AddNew();
		property.Name = name;
		property.Description = description;
		property.Type = (int)type;
		property.Flags = (uint)flags;
		foreach (string attribute in attributes)
		{
			property.Attributes.Add(attribute);
		}
		return property;
	}

	[Test]
	public async Task TargetsAreReadFromTheShaderGraphTags()
	{
		ISerializedShader unlit = CreateShader("Shader Graphs/Unlit", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "UniversalUnlitSubTarget"));
		ISerializedShader decal = CreateShader("Shader Graphs/Decal", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "UniversalDecalSubTarget"));
		ISerializedShader untagged = CreateShader("Custom/Lit", ("RenderPipeline", "UniversalPipeline"), ("UniversalMaterialType", "Lit"));
		untagged.FallbackName = "Hidden/Shader Graph/FallbackError";
		untagged.SubShaders[0].Passes.AddNew().State.Name = "Universal Forward";
		ISerializedShader otherEditor = CreateShader("Custom/OtherEditor", ("RenderPipeline", "UniversalPipeline"), ("UniversalMaterialType", "Unlit"));
		otherEditor.FallbackName = "Hidden/Shader Graph/FallbackError";
		otherEditor.SubShaders[0].Passes.AddNew().State.Name = "Forward";
		ISerializedShader handWritten = CreateShader("Custom/Plain", ("RenderPipeline", "UniversalPipeline"));
		ISerializedShader helper = CreateShader("Hidden/Shader Graph/FallbackError", ("ShaderGraphShader", "true"));

		using (Assert.Multiple())
		{
			await Assert.That(ShaderGraphDetector.Detect(unlit, out string unlitId)).IsEqualTo(GraphTargetKind.UniversalUnlit);
			await Assert.That(unlitId).IsEqualTo("UniversalUnlitSubTarget");
			await Assert.That(ShaderGraphDetector.Detect(decal, out _)).IsEqualTo(GraphTargetKind.Unsupported);
			await Assert.That(ShaderGraphDetector.Detect(untagged, out _)).IsEqualTo(GraphTargetKind.UniversalLit);
			await Assert.That(ShaderGraphDetector.Detect(otherEditor, out _)).IsEqualTo(GraphTargetKind.None);
			await Assert.That(ShaderGraphDetector.Detect(handWritten, out _)).IsEqualTo(GraphTargetKind.None);
			await Assert.That(ShaderGraphDetector.Detect(helper, out _)).IsEqualTo(GraphTargetKind.None);
		}
	}

	[Test]
	public async Task MaterialEditorAloneDoesNotMakeAUniversalGraph()
	{
		// Amplify Shader Editor's URP shaders carry Shader Graph's material editor, fallback and Universal tags, but not its pass names.
		ISerializedShader otherEditor = CreateShader("Custom/Water", ("RenderPipeline", "UniversalPipeline"), ("UniversalMaterialType", "Unlit"));
		otherEditor.CustomEditorName = "UnityEditor.ShaderGraphUnlitGUI";
		otherEditor.FallbackName = "Hidden/Shader Graph/FallbackError";
		foreach (string pass in (string[])["Forward", "DepthOnly", "DepthNormals", "ShadowCaster"])
		{
			otherEditor.SubShaders[0].Passes.AddNew().State.Name = pass;
		}
		ISerializedShader graph = CreateShader("Custom/Graph", ("RenderPipeline", "UniversalPipeline"), ("UniversalMaterialType", "Unlit"));
		graph.CustomEditorName = "UnityEditor.ShaderGraphUnlitGUI";
		graph.SubShaders[0].Passes.AddNew().State.Name = "Universal Forward";

		GraphTargetKind otherKind = ShaderGraphDetector.Detect(otherEditor, out string otherId, out string otherEvidence, out string otherReason);
		GraphTargetKind graphKind = ShaderGraphDetector.Detect(graph, out string graphId, out string graphEvidence, out string graphReason);

		using (Assert.Multiple())
		{
			await Assert.That(otherKind).IsEqualTo(GraphTargetKind.None).Because("other shader editors use Shader Graph's material editors");
			await Assert.That(otherId).IsEmpty();
			await Assert.That(otherEvidence).IsEmpty();
			await Assert.That(otherReason).IsEmpty();
			await Assert.That(graphKind).IsEqualTo(GraphTargetKind.UniversalUnlit).Because("Shader Graph's pass names confirm the material editor");
			await Assert.That(graphId).IsEqualTo("UniversalUnlitSubTarget");
			await Assert.That(graphEvidence).IsEqualTo("material editor UnityEditor.ShaderGraphUnlitGUI");
			await Assert.That(graphReason).IsEmpty();
		}
	}

	[Test]
	public async Task MaterialEditorAloneDoesNotMakeAGraphWhateverTheUniversalMaterialType()
	{
		ISerializedShader otherEditor = CreateShader("Custom/Particles", ("RenderPipeline", "UniversalPipeline"));
		otherEditor.CustomEditorName = "UnityEditor.ShaderGraphUnlitGUI";
		otherEditor.SubShaders[0].Passes.AddNew().State.Name = "Forward";

		GraphTargetKind kind = ShaderGraphDetector.Detect(otherEditor, out string targetId, out string evidence, out string reason);

		using (Assert.Multiple())
		{
			await Assert.That(kind).IsEqualTo(GraphTargetKind.None).Because("a URP shader without a material type tag is not listed as an unsupported graph either");
			await Assert.That(targetId).IsEmpty();
			await Assert.That(evidence).IsEmpty();
			await Assert.That(reason).IsEmpty();
		}
	}

	[Test]
	public async Task BlackboardKeepsNamesTypesAndKeywordsAndDropsTargetProperties()
	{
		ISerializedShader shader = CreateShader("Shader Graphs/Props", ("ShaderGraphShader", "true"));
		ISerializedProperty texture = AddProperty(shader, "_BaseMap", "Base Map", SerializedPropertyType.Texture, SerializedPropertyFlag.MainTexture | SerializedPropertyFlag.NoScaleOffset);
		texture.DefTexture.TexDim = 2;
		texture.DefTexture.DefaultName = "bump";
		AddProperty(shader, "_Tiling", "Tiling", SerializedPropertyType.Vector);
		ISerializedProperty slider = AddProperty(shader, "_Amount", "Amount", SerializedPropertyType.Range);
		slider.DefValue_0_ = 0.25f;
		slider.DefValue_1_ = 0;
		slider.DefValue_2_ = 2;
		AddProperty(shader, "_Surface", "Surface", SerializedPropertyType.Float);
		AddProperty(shader, "USE_DETAIL", "Use Detail", SerializedPropertyType.Float, SerializedPropertyFlag.None, "Toggle");
		AddProperty(shader, "_FLIP", "Flip", SerializedPropertyType.Float, SerializedPropertyFlag.None, "Toggle(_FLIP)");
		AddProperty(shader, "_Enabled", "Enabled", SerializedPropertyType.Float, SerializedPropertyFlag.None, "ToggleUI");
		Dictionary<string, int> widths = new(StringComparer.Ordinal);
		widths.Add("_Tiling", 2);
		widths.Add("_Amount", 1);
		widths.Add("_Secret", 3);
		widths.Add("_BaseMap_TexelSize", 4);

		List<GraphKeyword> keywords = [];
		List<GraphProperty> properties = GraphPropertyReader.Read(shader, widths, new HashSet<string>(["USE_DETAIL_ON"], StringComparer.Ordinal), keywords, []);
		Dictionary<string, GraphProperty> byName = properties.ToDictionary(p => p.ReferenceName, StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(byName["_BaseMap"].Type).IsEqualTo(GraphPropertyType.Texture2D);
			await Assert.That(byName["_BaseMap"].IsMain).IsTrue();
			await Assert.That(byName["_BaseMap"].UseTilingAndOffset).IsFalse();
			await Assert.That(byName["_BaseMap"].DefaultTextureType).IsEqualTo(3);
			await Assert.That(byName["_BaseMap"].DisplayName).IsEqualTo("Base Map");
			await Assert.That(byName["_Tiling"].Type).IsEqualTo(GraphPropertyType.Vector2);
			await Assert.That(byName["_Amount"].Type).IsEqualTo(GraphPropertyType.Slider);
			await Assert.That(byName["_Amount"].RangeMax).IsEqualTo(2f);
			await Assert.That(byName["_Enabled"].Type).IsEqualTo(GraphPropertyType.Boolean);
			await Assert.That(byName["_Secret"].Exposed).IsFalse();
			await Assert.That(byName["_Secret"].Type).IsEqualTo(GraphPropertyType.Vector3);
			await Assert.That(byName.ContainsKey("_Surface")).IsFalse();
			await Assert.That(byName.ContainsKey("_BaseMap_TexelSize")).IsFalse();
			await Assert.That(byName.ContainsKey("USE_DETAIL")).IsFalse();
			await Assert.That(keywords.Select(k => k.ReferenceName)).IsEquivalentTo(["USE_DETAIL_ON", "_FLIP"]);
		}
	}

	[Test]
	public async Task IntegerDefaultsAreReadFromTheirBitsAndWrittenAsIntegers()
	{
		ISerializedShader shader = CreateShader("Shader Graphs/Integers", ("ShaderGraphShader", "true"));
		AddProperty(shader, "_Count", "Count", SerializedPropertyType.Int).DefValue_0_ = BitConverter.Int32BitsToSingle(6);
		AddProperty(shader, "_Offset", "Offset", SerializedPropertyType.Int).DefValue_0_ = BitConverter.Int32BitsToSingle(-1);

		List<GraphProperty> properties = GraphPropertyReader.Read(shader, new Dictionary<string, int>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal), [], []);
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;
		GraphDocument document = new("Shader Graphs/Integers", "Shader Graphs", settings);
		document.Properties.AddRange(properties);
		List<string> notes = [];
		Dictionary<string, JsonElement> written = ShaderGraphWriterTests.Parse(ShaderGraphJsonWriter.Write(document, notes))
			.Where(o => o.TryGetProperty("m_OverrideReferenceName", out _))
			.ToDictionary(o => o.GetProperty("m_OverrideReferenceName").GetString()!, StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(properties.Single(p => p.ReferenceName == "_Count").Value).IsEquivalentTo([6f]);
			await Assert.That(properties.Single(p => p.ReferenceName == "_Offset").Value).IsEquivalentTo([-1f]);
			await Assert.That(written["_Count"].GetProperty("m_Value").GetSingle()).IsEqualTo(6f);
			await Assert.That(written["_Offset"].GetProperty("m_Value").GetSingle()).IsEqualTo(-1f);
			await Assert.That(written["_Offset"].GetProperty("m_FloatType").GetInt32()).IsEqualTo(2).Because("Integer is float type 2");
			await Assert.That(notes).IsEmpty();
		}
	}
}
