using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Writes a <see cref="GraphDocument"/> in Shader Graph's multi-JSON format: one JSON object per graph element, separated by
/// blank lines, referencing each other through <c>{"m_Id": ...}</c>.
/// </summary>
/// <remarks>
/// The layout follows the graphs Shader Graph 17 writes (graph version 3); Shader Graph 12 to 17 read it, filling in fields they
/// lack and ignoring fields they do not know. Object ids are derived from the shader name and a counter, so the same shader
/// always produces the same file. JSON has no NaN or infinity, so a value that is not finite is written as 0 and noted; the
/// reconstruction reports a graph with such a note as partial, because the 0 can change what the graph computes.
/// </remarks>
internal sealed partial class ShaderGraphJsonWriter
{
	private readonly GraphDocument document;
	private readonly List<string> objects = [];
	private readonly Dictionary<GraphProperty, string> propertyIds = [];
	private readonly Dictionary<GraphKeyword, string> keywordIds = [];
	private readonly List<string> replacedNumbers = [];
	private string currentObject = "graph";
	private int counter;

	private ShaderGraphJsonWriter(GraphDocument document)
	{
		this.document = document;
	}

	/// <summary>
	/// Writes <paramref name="document"/>.
	/// </summary>
	/// <param name="document">The graph.</param>
	/// <param name="notes">Receives a note for every value that was not finite and was written as 0.</param>
	public static string Write(GraphDocument document, List<string>? notes = null)
	{
		ShaderGraphJsonWriter writer = new(document);
		string text = writer.WriteDocument();
		notes?.AddRange(writer.replacedNumbers);
		return text;
	}

	private string WriteDocument()
	{
		string graphId = NextId();
		string categoryId = NextId();
		string targetId = NextId();
		string subTargetId = NextId();
		foreach (GraphProperty property in document.Properties)
		{
			propertyIds[property] = NextId();
		}
		foreach (GraphKeyword keyword in document.Keywords)
		{
			keywordIds[keyword] = NextId();
		}
		List<GraphNode> allNodes = [.. document.VertexBlocks, .. document.FragmentBlocks, .. document.Nodes];
		foreach (GraphNode node in allNodes)
		{
			node.ObjectId = NextId();
		}
		List<string> noteIds = [.. document.Notes.Select(_ => NextId())];

		objects.Add(Json(writer => WriteGraph(writer, graphId, categoryId, targetId, allNodes, noteIds)));
		objects.Add(Json(writer =>
		{
			writer.WriteNumber("m_SGVersion", 0);
			writer.WriteString("m_Type", "UnityEditor.ShaderGraph.CategoryData");
			writer.WriteString("m_ObjectId", categoryId);
			writer.WriteString("m_Name", string.Empty);
			writer.WriteStartArray("m_ChildObjectList");
			foreach (GraphProperty property in document.Properties)
			{
				WriteReference(writer, propertyIds[property]);
			}
			foreach (GraphKeyword keyword in document.Keywords)
			{
				WriteReference(writer, keywordIds[keyword]);
			}
			writer.WriteEndArray();
		}));
		if (document.Target.HighDefinition is not null)
		{
			WriteHighDefinitionTarget(targetId, subTargetId);
		}
		else
		{
			objects.Add(Json(writer => WriteTarget(writer, targetId, subTargetId)));
			objects.Add(Json(writer => WriteSubTarget(writer, subTargetId)));
		}
		foreach (GraphProperty property in document.Properties)
		{
			objects.Add(Json(writer => WriteProperty(writer, property)));
		}
		foreach (GraphKeyword keyword in document.Keywords)
		{
			objects.Add(Json(writer => WriteKeyword(writer, keyword)));
		}
		foreach (GraphNode node in allNodes)
		{
			List<string> slotIds = [.. node.Slots.Select(_ => NextId())];
			objects.Add(Json(writer => WriteNode(writer, node, slotIds)));
			for (int i = 0; i < node.Slots.Count; i++)
			{
				GraphSlot slot = node.Slots[i];
				string slotId = slotIds[i];
				objects.Add(Json(writer => WriteSlot(writer, node, slot, slotId)));
			}
		}
		for (int i = 0; i < document.Notes.Count; i++)
		{
			(string title, string text) = document.Notes[i];
			string noteId = noteIds[i];
			int index = i;
			objects.Add(Json(writer =>
			{
				writer.WriteNumber("m_SGVersion", 0);
				writer.WriteString("m_Type", "UnityEditor.ShaderGraph.StickyNoteData");
				writer.WriteString("m_ObjectId", noteId);
				writer.WriteString("m_Title", title);
				writer.WriteString("m_Content", text);
				writer.WriteNumber("m_TextSize", 0);
				writer.WriteNumber("m_Theme", 0);
				WriteRect(writer, "m_Position", -1400 + index * 420, -620, 400, 260);
				writer.WriteStartObject("m_Group");
				writer.WriteString("m_Id", string.Empty);
				writer.WriteEndObject();
			}));
		}
		return string.Join("\n\n", objects) + "\n\n";
	}

	private void WriteGraph(Utf8JsonWriter writer, string graphId, string categoryId, string targetId, List<GraphNode> allNodes, List<string> noteIds)
	{
		writer.WriteNumber("m_SGVersion", 3);
		writer.WriteString("m_Type", "UnityEditor.ShaderGraph.GraphData");
		writer.WriteString("m_ObjectId", graphId);
		writer.WriteStartArray("m_Properties");
		foreach (GraphProperty property in document.Properties)
		{
			WriteReference(writer, propertyIds[property]);
		}
		writer.WriteEndArray();
		writer.WriteStartArray("m_Keywords");
		foreach (GraphKeyword keyword in document.Keywords)
		{
			WriteReference(writer, keywordIds[keyword]);
		}
		writer.WriteEndArray();
		writer.WriteStartArray("m_Dropdowns");
		writer.WriteEndArray();
		writer.WriteStartArray("m_CategoryData");
		WriteReference(writer, categoryId);
		writer.WriteEndArray();
		writer.WriteStartArray("m_Nodes");
		foreach (GraphNode node in allNodes)
		{
			WriteReference(writer, node.ObjectId);
		}
		writer.WriteEndArray();
		writer.WriteStartArray("m_GroupDatas");
		writer.WriteEndArray();
		writer.WriteStartArray("m_StickyNoteDatas");
		foreach (string noteId in noteIds)
		{
			WriteReference(writer, noteId);
		}
		writer.WriteEndArray();
		writer.WriteStartArray("m_Edges");
		foreach (GraphEdge edge in document.Edges)
		{
			writer.WriteStartObject();
			writer.WriteStartObject("m_OutputSlot");
			writer.WriteStartObject("m_Node");
			writer.WriteString("m_Id", edge.From.ObjectId);
			writer.WriteEndObject();
			writer.WriteNumber("m_SlotId", edge.FromSlot);
			writer.WriteEndObject();
			writer.WriteStartObject("m_InputSlot");
			writer.WriteStartObject("m_Node");
			writer.WriteString("m_Id", edge.To.ObjectId);
			writer.WriteEndObject();
			writer.WriteNumber("m_SlotId", edge.ToSlot);
			writer.WriteEndObject();
			writer.WriteEndObject();
		}
		writer.WriteEndArray();
		WriteContext(writer, "m_VertexContext", 0, document.VertexBlocks);
		WriteContext(writer, "m_FragmentContext", 200, document.FragmentBlocks);
		writer.WriteStartObject("m_PreviewData");
		writer.WriteStartObject("serializedMesh");
		writer.WriteString("m_SerializedMesh", "{\"mesh\":{\"instanceID\":0}}");
		writer.WriteString("m_Guid", string.Empty);
		writer.WriteEndObject();
		writer.WriteBoolean("preventRotation", false);
		writer.WriteEndObject();
		writer.WriteString("m_Path", document.Path);
		writer.WriteNumber("m_GraphPrecision", 1);
		writer.WriteNumber("m_PreviewMode", 2);
		writer.WriteStartObject("m_OutputNode");
		writer.WriteString("m_Id", string.Empty);
		writer.WriteEndObject();
		writer.WriteStartArray("m_SubDatas");
		writer.WriteEndArray();
		writer.WriteStartArray("m_ActiveTargets");
		WriteReference(writer, targetId);
		writer.WriteEndArray();
	}

	private static void WriteContext(Utf8JsonWriter writer, string name, float y, List<GraphNode> blocks)
	{
		writer.WriteStartObject(name);
		writer.WriteStartObject("m_Position");
		writer.WriteNumber("x", 0);
		writer.WriteNumber("y", y);
		writer.WriteEndObject();
		writer.WriteStartArray("m_Blocks");
		foreach (GraphNode block in blocks)
		{
			WriteReference(writer, block.ObjectId);
		}
		writer.WriteEndArray();
		writer.WriteEndObject();
	}

	private void WriteTarget(Utf8JsonWriter writer, string targetId, string subTargetId)
	{
		GraphTargetSettings target = document.Target;
		writer.WriteNumber("m_SGVersion", 1);
		writer.WriteString("m_Type", "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget");
		writer.WriteString("m_ObjectId", targetId);
		writer.WriteStartArray("m_Datas");
		writer.WriteEndArray();
		writer.WriteStartObject("m_ActiveSubTarget");
		writer.WriteString("m_Id", subTargetId);
		writer.WriteEndObject();
		writer.WriteBoolean("m_AllowMaterialOverride", target.AllowMaterialOverride);
		writer.WriteNumber("m_SurfaceType", target.SurfaceType);
		writer.WriteNumber("m_ZTestMode", target.ZTestMode);
		writer.WriteNumber("m_ZWriteControl", target.ZWriteControl);
		writer.WriteNumber("m_AlphaMode", target.AlphaMode);
		writer.WriteNumber("m_RenderFace", target.RenderFace);
		writer.WriteBoolean("m_AlphaClip", target.AlphaClip);
		writer.WriteBoolean("m_CastShadows", target.CastShadows);
		writer.WriteBoolean("m_ReceiveShadows", target.ReceiveShadows);
		writer.WriteBoolean("m_DisableTint", false);
		writer.WriteNumber("m_AdditionalMotionVectorMode", 0);
		writer.WriteBoolean("m_AlembicMotionVectors", false);
		writer.WriteBoolean("m_SupportsLODCrossFade", false);
		writer.WriteString("m_CustomEditorGUI", string.Empty);
		writer.WriteBoolean("m_SupportVFX", false);
	}

	private void WriteSubTarget(Utf8JsonWriter writer, string subTargetId)
	{
		GraphTargetSettings target = document.Target;
		bool lit = target.Kind == GraphTargetKind.UniversalLit;
		writer.WriteNumber("m_SGVersion", lit ? 2 : 0);
		writer.WriteString("m_Type", lit ? "UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget" : "UnityEditor.Rendering.Universal.ShaderGraph.UniversalUnlitSubTarget");
		writer.WriteString("m_ObjectId", subTargetId);
		if (lit)
		{
			writer.WriteNumber("m_WorkflowMode", target.WorkflowMode);
			writer.WriteNumber("m_NormalDropOffSpace", target.NormalDropOffSpace);
			writer.WriteBoolean("m_ClearCoat", false);
			writer.WriteBoolean("m_BlendModePreserveSpecular", target.BlendModePreserveSpecular);
		}
	}

	private void WriteProperty(Utf8JsonWriter writer, GraphProperty property)
	{
		(string type, int version) = property.Type switch
		{
			GraphPropertyType.Float or GraphPropertyType.Slider or GraphPropertyType.Integer => ("Vector1ShaderProperty", 1),
			GraphPropertyType.Boolean => ("BooleanShaderProperty", 0),
			GraphPropertyType.Vector2 => ("Vector2ShaderProperty", 1),
			GraphPropertyType.Vector3 => ("Vector3ShaderProperty", 1),
			GraphPropertyType.Vector4 => ("Vector4ShaderProperty", 1),
			GraphPropertyType.Color => ("ColorShaderProperty", 3),
			GraphPropertyType.Texture2DArray => ("Texture2DArrayShaderProperty", 0),
			GraphPropertyType.Texture3D => ("Texture3DShaderProperty", 0),
			GraphPropertyType.Cubemap => ("CubemapShaderProperty", 0),
			_ => ("Texture2DShaderProperty", 0),
		};
		currentObject = $"property {property.ReferenceName}";
		writer.WriteNumber("m_SGVersion", version);
		writer.WriteString("m_Type", $"UnityEditor.ShaderGraph.Internal.{type}");
		writer.WriteString("m_ObjectId", propertyIds[property]);
		writer.WriteStartObject("m_Guid");
		writer.WriteString("m_GuidSerialized", NextGuid());
		writer.WriteEndObject();
		writer.WriteString("m_Name", property.DisplayName);
		writer.WriteNumber("m_DefaultRefNameVersion", 1);
		writer.WriteString("m_RefNameGeneratedByDisplayName", property.DisplayName);
		writer.WriteString("m_DefaultReferenceName", GraphNames.DefaultReferenceName(property.DisplayName));
		writer.WriteString("m_OverrideReferenceName", property.ReferenceName);
		writer.WriteBoolean("m_GeneratePropertyBlock", property.Exposed);
		writer.WriteBoolean("m_UseCustomSlotLabel", false);
		writer.WriteString("m_CustomSlotLabel", string.Empty);
		writer.WriteNumber("m_DismissedVersion", 0);
		writer.WriteNumber("m_Precision", 0);
		writer.WriteBoolean("overrideHLSLDeclaration", false);
		writer.WriteNumber("hlslDeclarationOverride", 0);
		writer.WriteBoolean("m_Hidden", property.Hidden);
		switch (property.Type)
		{
			case GraphPropertyType.Float:
			case GraphPropertyType.Slider:
			case GraphPropertyType.Integer:
				WriteNumber(writer, "m_Value", property.Value[0]);
				writer.WriteNumber("m_FloatType", property.Type switch
				{
					GraphPropertyType.Slider => 1,
					GraphPropertyType.Integer => 2,
					_ => 0,
				});
				writer.WriteStartObject("m_RangeValues");
				WriteNumber(writer, "x", property.RangeMin);
				WriteNumber(writer, "y", property.RangeMax);
				writer.WriteEndObject();
				break;
			case GraphPropertyType.Boolean:
				writer.WriteBoolean("m_Value", property.Value[0] != 0);
				break;
			case GraphPropertyType.Vector2:
			case GraphPropertyType.Vector3:
			case GraphPropertyType.Vector4:
				WriteVector(writer, "m_Value", property.Value, 4);
				break;
			case GraphPropertyType.Color:
				writer.WriteStartObject("m_Value");
				WriteNumber(writer, "r", property.Value[0]);
				WriteNumber(writer, "g", property.Value[1]);
				WriteNumber(writer, "b", property.Value[2]);
				WriteNumber(writer, "a", property.Value[3]);
				writer.WriteEndObject();
				writer.WriteBoolean("isMainColor", property.IsMain);
				writer.WriteNumber("m_ColorMode", property.Hdr ? 1 : 0);
				break;
			case GraphPropertyType.Texture2D:
				writer.WriteStartObject("m_Value");
				writer.WriteString("m_SerializedTexture", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				writer.WriteBoolean("isMainTexture", property.IsMain);
				writer.WriteBoolean("useTilingAndOffset", property.UseTilingAndOffset);
				writer.WriteBoolean("useTexelSize", true);
				writer.WriteBoolean("m_Modifiable", true);
				writer.WriteNumber("m_DefaultType", property.DefaultTextureType);
				break;
			case GraphPropertyType.Cubemap:
				writer.WriteStartObject("m_Value");
				writer.WriteString("m_SerializedCubemap", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				writer.WriteBoolean("m_Modifiable", true);
				break;
			default:
				writer.WriteStartObject("m_Value");
				writer.WriteString("m_SerializedTexture", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				writer.WriteBoolean("m_Modifiable", true);
				break;
		}
	}

	private void WriteKeyword(Utf8JsonWriter writer, GraphKeyword keyword)
	{
		writer.WriteNumber("m_SGVersion", 1);
		writer.WriteString("m_Type", "UnityEditor.ShaderGraph.ShaderKeyword");
		writer.WriteString("m_ObjectId", keywordIds[keyword]);
		writer.WriteStartObject("m_Guid");
		writer.WriteString("m_GuidSerialized", NextGuid());
		writer.WriteEndObject();
		writer.WriteString("m_Name", keyword.DisplayName);
		writer.WriteNumber("m_DefaultRefNameVersion", 1);
		writer.WriteString("m_RefNameGeneratedByDisplayName", keyword.DisplayName);
		writer.WriteString("m_DefaultReferenceName", keyword.ReferenceName);
		writer.WriteString("m_OverrideReferenceName", keyword.ReferenceName);
		writer.WriteBoolean("m_GeneratePropertyBlock", true);
		writer.WriteBoolean("m_UseCustomSlotLabel", false);
		writer.WriteString("m_CustomSlotLabel", string.Empty);
		writer.WriteNumber("m_DismissedVersion", 0);
		writer.WriteNumber("m_KeywordType", 0);
		writer.WriteNumber("m_KeywordDefinition", keyword.MultiCompile ? 1 : 0);
		writer.WriteNumber("m_KeywordScope", keyword.Global ? 1 : 0);
		writer.WriteNumber("m_KeywordStages", 63);
		writer.WriteStartArray("m_Entries");
		writer.WriteEndArray();
		writer.WriteNumber("m_Value", keyword.DefaultOn ? 1 : 0);
		writer.WriteBoolean("m_IsEditable", true);
	}

	private void WriteNode(Utf8JsonWriter writer, GraphNode node, List<string> slotIds)
	{
		currentObject = $"node {node.Name}";
		writer.WriteNumber("m_SGVersion", node.Version);
		writer.WriteString("m_Type", node.TypeName);
		writer.WriteString("m_ObjectId", node.ObjectId);
		writer.WriteStartObject("m_Group");
		writer.WriteString("m_Id", string.Empty);
		writer.WriteEndObject();
		writer.WriteString("m_Name", node.Name);
		writer.WriteStartObject("m_DrawState");
		writer.WriteBoolean("m_Expanded", true);
		WriteRect(writer, "m_Position", node.X, node.Y, 0, 0);
		writer.WriteEndObject();
		writer.WriteStartArray("m_Slots");
		foreach (string slotId in slotIds)
		{
			WriteReference(writer, slotId);
		}
		writer.WriteEndArray();
		writer.WriteStartArray("synonyms");
		writer.WriteEndArray();
		writer.WriteNumber("m_Precision", 0);
		writer.WriteBoolean("m_PreviewExpanded", node.Descriptor is not null);
		writer.WriteNumber("m_DismissedVersion", 0);
		writer.WriteNumber("m_PreviewMode", 0);
		writer.WriteStartObject("m_CustomColors");
		writer.WriteStartArray("m_SerializableColors");
		writer.WriteEndArray();
		writer.WriteEndObject();
		if (node.Descriptor is not null)
		{
			writer.WriteString("m_SerializedDescriptor", node.Descriptor);
		}
		if (node.Property is not null)
		{
			writer.WriteStartObject("m_Property");
			writer.WriteString("m_Id", propertyIds[node.Property]);
			writer.WriteEndObject();
		}
		if (node.Keyword is not null)
		{
			writer.WriteStartObject("m_Keyword");
			writer.WriteString("m_Id", keywordIds[node.Keyword]);
			writer.WriteEndObject();
		}
		foreach ((string name, object value) in node.Fields)
		{
			switch (value)
			{
				case int number:
					writer.WriteNumber(name, number);
					break;
				case float number:
					WriteNumber(writer, name, number);
					break;
				case bool flag:
					writer.WriteBoolean(name, flag);
					break;
				default:
					writer.WriteString(name, value.ToString());
					break;
			}
		}
	}

	private void WriteSlot(Utf8JsonWriter writer, GraphNode node, GraphSlot slot, string slotId)
	{
		currentObject = $"slot {slot.DisplayName} of node {node.Name}";
		writer.WriteNumber("m_SGVersion", 0);
		writer.WriteString("m_Type", $"UnityEditor.ShaderGraph.{GetSlotTypeName(slot.Type)}");
		writer.WriteString("m_ObjectId", slotId);
		writer.WriteNumber("m_Id", slot.Id);
		writer.WriteString("m_DisplayName", slot.DisplayName);
		writer.WriteNumber("m_SlotType", slot.IsOutput ? 1 : 0);
		writer.WriteBoolean("m_Hidden", false);
		writer.WriteString("m_ShaderOutputName", slot.ShaderOutputName);
		writer.WriteNumber("m_StageCapability", slot.Stage);
		switch (slot.Type)
		{
			case GraphSlotType.Vector1:
				WriteNumber(writer, "m_Value", slot.Value[0]);
				WriteNumber(writer, "m_DefaultValue", slot.Value[0]);
				writer.WriteStartArray("m_Labels");
				writer.WriteEndArray();
				break;
			case GraphSlotType.Vector2:
			case GraphSlotType.UV:
				WriteVector(writer, "m_Value", slot.Value, 2);
				WriteVector(writer, "m_DefaultValue", [0, 0], 2);
				writer.WriteStartArray("m_Labels");
				writer.WriteEndArray();
				if (slot.Type == GraphSlotType.UV)
				{
					writer.WriteNumber("m_Channel", slot.Space);
				}
				break;
			case GraphSlotType.Vector3:
			case GraphSlotType.Normal:
			case GraphSlotType.Position:
			case GraphSlotType.Tangent:
			case GraphSlotType.ColorRGB:
				WriteVector(writer, "m_Value", slot.Value, 3);
				WriteVector(writer, "m_DefaultValue", [0, 0, 0], 3);
				writer.WriteStartArray("m_Labels");
				writer.WriteEndArray();
				if (slot.Type is GraphSlotType.Normal or GraphSlotType.Position or GraphSlotType.Tangent)
				{
					writer.WriteNumber("m_Space", slot.Space);
				}
				if (slot.Type == GraphSlotType.ColorRGB)
				{
					writer.WriteNumber("m_ColorMode", slot.Space);
					writer.WriteStartObject("m_DefaultColor");
					WriteNumber(writer, "r", slot.Value[0]);
					WriteNumber(writer, "g", slot.Value[1]);
					WriteNumber(writer, "b", slot.Value[2]);
					writer.WriteNumber("a", 1);
					writer.WriteEndObject();
				}
				break;
			case GraphSlotType.Vector4:
			case GraphSlotType.ColorRGBA:
			case GraphSlotType.ScreenPosition:
				WriteVector(writer, "m_Value", slot.Value, 4);
				WriteVector(writer, "m_DefaultValue", [0, 0, 0, 0], 4);
				writer.WriteStartArray("m_Labels");
				writer.WriteEndArray();
				if (slot.Type == GraphSlotType.ScreenPosition)
				{
					writer.WriteNumber("m_ScreenSpaceType", slot.Space);
				}
				break;
			case GraphSlotType.DynamicVector:
				WriteVector(writer, "m_Value", slot.Value, 4);
				WriteVector(writer, "m_DefaultValue", [0, 0, 0, 0], 4);
				break;
			case GraphSlotType.DynamicValue:
				WriteMatrix(writer, "m_Value", slot.Value);
				WriteMatrix(writer, "m_DefaultValue", null);
				break;
			case GraphSlotType.Boolean:
				writer.WriteBoolean("m_Value", slot.Value[0] != 0);
				writer.WriteBoolean("m_DefaultValue", false);
				break;
			case GraphSlotType.Texture2DInput:
			case GraphSlotType.Texture3DInput:
				writer.WriteBoolean("m_BareResource", false);
				writer.WriteStartObject("m_Texture");
				writer.WriteString("m_SerializedTexture", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				if (slot.Type == GraphSlotType.Texture2DInput)
				{
					writer.WriteNumber("m_DefaultType", slot.DefaultTextureType);
				}
				break;
			case GraphSlotType.Texture2DArrayInput:
				writer.WriteBoolean("m_BareResource", false);
				writer.WriteStartObject("m_TextureArray");
				writer.WriteString("m_SerializedTexture", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				break;
			case GraphSlotType.CubemapInput:
				writer.WriteBoolean("m_BareResource", false);
				writer.WriteStartObject("m_Cubemap");
				writer.WriteString("m_SerializedCubemap", string.Empty);
				writer.WriteString("m_Guid", string.Empty);
				writer.WriteEndObject();
				break;
			default:
				writer.WriteBoolean("m_BareResource", false);
				break;
		}
	}

	private static string GetSlotTypeName(GraphSlotType type)
	{
		return type switch
		{
			GraphSlotType.Vector1 => "Vector1MaterialSlot",
			GraphSlotType.Vector2 => "Vector2MaterialSlot",
			GraphSlotType.Vector3 => "Vector3MaterialSlot",
			GraphSlotType.Vector4 => "Vector4MaterialSlot",
			GraphSlotType.DynamicVector => "DynamicVectorMaterialSlot",
			GraphSlotType.DynamicValue => "DynamicValueMaterialSlot",
			GraphSlotType.ColorRGB => "ColorRGBMaterialSlot",
			GraphSlotType.ColorRGBA => "ColorRGBAMaterialSlot",
			GraphSlotType.Normal => "NormalMaterialSlot",
			GraphSlotType.Position => "PositionMaterialSlot",
			GraphSlotType.Tangent => "TangentMaterialSlot",
			GraphSlotType.UV => "UVMaterialSlot",
			GraphSlotType.Boolean => "BooleanMaterialSlot",
			GraphSlotType.Texture2D => "Texture2DMaterialSlot",
			GraphSlotType.Texture2DInput => "Texture2DInputMaterialSlot",
			GraphSlotType.Texture2DArray => "Texture2DArrayMaterialSlot",
			GraphSlotType.Texture2DArrayInput => "Texture2DArrayInputMaterialSlot",
			GraphSlotType.Texture3D => "Texture3DMaterialSlot",
			GraphSlotType.Texture3DInput => "Texture3DInputMaterialSlot",
			GraphSlotType.Cubemap => "CubemapMaterialSlot",
			GraphSlotType.CubemapInput => "CubemapInputMaterialSlot",
			GraphSlotType.ScreenPosition => "ScreenPositionMaterialSlot",
			_ => "SamplerStateMaterialSlot",
		};
	}

	private static void WriteReference(Utf8JsonWriter writer, string id)
	{
		writer.WriteStartObject();
		writer.WriteString("m_Id", id);
		writer.WriteEndObject();
	}

	private void WriteRect(Utf8JsonWriter writer, string name, float x, float y, float width, float height)
	{
		writer.WriteStartObject(name);
		writer.WriteString("serializedVersion", "2");
		WriteNumber(writer, "x", x);
		WriteNumber(writer, "y", y);
		WriteNumber(writer, "width", width);
		WriteNumber(writer, "height", height);
		writer.WriteEndObject();
	}

	private void WriteVector(Utf8JsonWriter writer, string name, float[] values, int count)
	{
		writer.WriteStartObject(name);
		ReadOnlySpan<string> axes = ["x", "y", "z", "w"];
		for (int i = 0; i < count; i++)
		{
			WriteNumber(writer, axes[i], i < values.Length ? values[i] : 0);
		}
		writer.WriteEndObject();
	}

	/// <summary>
	/// Writes a dynamic value slot's matrix. Shader Graph reads a vector from the first row, so every row holds the vector.
	/// </summary>
	private void WriteMatrix(Utf8JsonWriter writer, string name, float[]? row)
	{
		writer.WriteStartObject(name);
		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 4; c++)
			{
				float value = row is null ? (r == c ? 1 : 0) : (c < row.Length ? row[c] : 0);
				WriteNumber(writer, $"e{r.ToString(CultureInfo.InvariantCulture)}{c.ToString(CultureInfo.InvariantCulture)}", value);
			}
		}
		writer.WriteEndObject();
	}

	/// <summary>
	/// Writes <paramref name="value"/>, or 0 with a note when it is NaN or infinite, which JSON cannot hold.
	/// </summary>
	private void WriteNumber(Utf8JsonWriter writer, string name, float value)
	{
		if (float.IsFinite(value))
		{
			writer.WriteNumber(name, value);
			return;
		}
		writer.WriteNumber(name, 0);
		replacedNumbers.Add($"The {name} of {currentObject} was {value.ToString(CultureInfo.InvariantCulture)}, which a graph cannot hold; 0 was written.");
	}

	private static string Json(Action<Utf8JsonWriter> write)
	{
		using MemoryStream stream = new();
		JsonWriterOptions options = new();
		options.Indented = true;
		options.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
		using (Utf8JsonWriter writer = new(stream, options))
		{
			writer.WriteStartObject();
			write(writer);
			writer.WriteEndObject();
		}
		return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
	}

	private string NextId()
	{
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{document.Name}\n{(counter++).ToString(CultureInfo.InvariantCulture)}"));
		return Convert.ToHexStringLower(hash.AsSpan(0, 16));
	}

	private string NextGuid()
	{
		string hex = NextId();
		return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}";
	}
}
