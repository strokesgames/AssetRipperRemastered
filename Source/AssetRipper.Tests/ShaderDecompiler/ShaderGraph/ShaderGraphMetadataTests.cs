using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.Tests.ShaderDecompiler.ShaderGraph;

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
		Dictionary<string, int> widths = [];
		widths.Add("_Tiling", 2);
		widths.Add("_Amount", 1);
		widths.Add("_Secret", 3);
		widths.Add("_BaseMap_TexelSize", 4);

		List<GraphKeyword> keywords = [];
		List<GraphProperty> properties = GraphPropertyReader.Read(shader, widths, new HashSet<string>(["USE_DETAIL_ON"]), keywords, []);
		Dictionary<string, GraphProperty> byName = properties.ToDictionary(p => p.ReferenceName);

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
}
