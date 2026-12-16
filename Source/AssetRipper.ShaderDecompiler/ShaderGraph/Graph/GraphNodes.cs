using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Creates the nodes the reconstruction uses, with the slots Shader Graph 17 serializes for them.
/// </summary>
internal static class GraphNodes
{
	private const string Prefix = "UnityEditor.ShaderGraph.";

	/// <summary>
	/// The slot id of the output of single-output math nodes with two inputs (Add, Multiply, ...).
	/// </summary>
	public const int BinaryOutput = 2;

	/// <summary>
	/// The slot id of the output of single-input math nodes (Sine, Saturate, ...).
	/// </summary>
	public const int UnaryOutput = 1;

	/// <summary>
	/// A block node of the vertex or fragment context.
	/// </summary>
	public static GraphNode Block(SurfaceBlockKind kind, int normalSpace)
	{
		(string descriptor, string display, string output) = kind switch
		{
			SurfaceBlockKind.VertexPosition => ("VertexDescription.Position", "Position", "Position"),
			SurfaceBlockKind.VertexNormal => ("VertexDescription.Normal", "Normal", "Normal"),
			SurfaceBlockKind.VertexTangent => ("VertexDescription.Tangent", "Tangent", "Tangent"),
			SurfaceBlockKind.BaseColor => ("SurfaceDescription.BaseColor", "Base Color", "BaseColor"),
			SurfaceBlockKind.NormalTS => normalSpace switch
			{
				1 => ("SurfaceDescription.NormalOS", "Normal (Object Space)", "NormalOS"),
				2 => ("SurfaceDescription.NormalWS", "Normal (World Space)", "NormalWS"),
				_ => ("SurfaceDescription.NormalTS", "Normal (Tangent Space)", "NormalTS"),
			},
			SurfaceBlockKind.Metallic => ("SurfaceDescription.Metallic", "Metallic", "Metallic"),
			SurfaceBlockKind.Smoothness => ("SurfaceDescription.Smoothness", "Smoothness", "Smoothness"),
			SurfaceBlockKind.Emission => ("SurfaceDescription.Emission", "Emission", "Emission"),
			SurfaceBlockKind.Occlusion => ("SurfaceDescription.Occlusion", "Ambient Occlusion", "Occlusion"),
			SurfaceBlockKind.Alpha => ("SurfaceDescription.Alpha", "Alpha", "Alpha"),
			SurfaceBlockKind.BentNormal => ("SurfaceDescription.BentNormal", "Bent Normal", "BentNormal"),
			_ => ("SurfaceDescription.AlphaClipThreshold", "Alpha Clip Threshold", "AlphaClipThreshold"),
		};
		GraphNode node = new(Prefix + "BlockNode", descriptor);
		node.Descriptor = descriptor;
		bool vertex = kind is SurfaceBlockKind.VertexPosition or SurfaceBlockKind.VertexNormal or SurfaceBlockKind.VertexTangent;
		GraphSlot slot = kind switch
		{
			SurfaceBlockKind.VertexPosition => new GraphSlot(0, display, output, false, GraphSlotType.Position),
			SurfaceBlockKind.VertexNormal => new GraphSlot(0, display, output, false, GraphSlotType.Normal),
			SurfaceBlockKind.VertexTangent => new GraphSlot(0, display, output, false, GraphSlotType.Tangent),
			SurfaceBlockKind.NormalTS or SurfaceBlockKind.BentNormal => new GraphSlot(0, display, output, false, GraphSlotType.Normal),
			SurfaceBlockKind.BaseColor or SurfaceBlockKind.Emission => new GraphSlot(0, display, output, false, GraphSlotType.ColorRGB),
			_ => new GraphSlot(0, display, output, false, GraphSlotType.Vector1),
		};
		slot.Stage = vertex ? 1 : 2;
		switch (kind)
		{
			case SurfaceBlockKind.NormalTS:
				slot.Space = normalSpace switch
				{
					1 => 0,
					2 => 2,
					_ => 3,
				};
				break;
			case SurfaceBlockKind.BentNormal:
				slot.Space = 3;
				break;
			case SurfaceBlockKind.BaseColor:
				slot.Value = [0.5f, 0.5f, 0.5f];
				break;
			case SurfaceBlockKind.Emission:
				slot.Space = 1;
				break;
			case SurfaceBlockKind.Smoothness:
				slot.Value = [0.5f];
				break;
			case SurfaceBlockKind.Occlusion:
			case SurfaceBlockKind.Alpha:
				slot.Value = [1];
				break;
			case SurfaceBlockKind.AlphaClipThreshold:
				slot.Value = [0.5f];
				break;
		}
		node.Slots.Add(slot);
		return node;
	}

	/// <summary>
	/// A node that reads a blackboard property.
	/// </summary>
	public static GraphNode Property(GraphProperty property)
	{
		GraphNode node = new(Prefix + "PropertyNode", "Property");
		node.Property = property;
		GraphSlotType type = property.Type switch
		{
			GraphPropertyType.Texture2D => GraphSlotType.Texture2D,
			GraphPropertyType.Texture2DArray => GraphSlotType.Texture2DArray,
			GraphPropertyType.Texture3D => GraphSlotType.Texture3D,
			GraphPropertyType.Cubemap => GraphSlotType.Cubemap,
			GraphPropertyType.Boolean => GraphSlotType.Boolean,
			GraphPropertyType.Vector2 => GraphSlotType.Vector2,
			GraphPropertyType.Vector3 => GraphSlotType.Vector3,
			GraphPropertyType.Vector4 or GraphPropertyType.Color => GraphSlotType.Vector4,
			_ => GraphSlotType.Vector1,
		};
		node.Slots.Add(new GraphSlot(0, property.DisplayName, "Out", true, type));
		return node;
	}

	/// <summary>
	/// A math node with two dynamic inputs A and B and an output (Add, Subtract, Divide, Minimum, Maximum, Power).
	/// </summary>
	public static GraphNode Binary(string type, string name)
	{
		GraphNode node = new(Prefix + type, name);
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(1, "B", "B", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(2, "Out", "Out", true, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// A Multiply node, whose slots are dynamic values (vectors or matrices).
	/// </summary>
	public static GraphNode Multiply()
	{
		GraphNode node = new(Prefix + "MultiplyNode", "Multiply");
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.DynamicValue));
		node.Slots.Add(new GraphSlot(1, "B", "B", false, GraphSlotType.DynamicValue));
		node.Slots.Add(new GraphSlot(2, "Out", "Out", true, GraphSlotType.DynamicValue));
		return node;
	}

	/// <summary>
	/// A math node with one dynamic input In and an output (Sine, Saturate, Negate, ...).
	/// </summary>
	public static GraphNode Unary(string type, string name)
	{
		GraphNode node = new(Prefix + type, name);
		node.Slots.Add(new GraphSlot(0, "In", "In", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(1, "Out", "Out", true, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// The node type and title of a one-operand operation, or null when there is no such node.
	/// </summary>
	public static (string Type, string Name)? GetUnary(SgOp op)
	{
		return op switch
		{
			SgOp.Negate => ("NegateNode", "Negate"),
			SgOp.Reciprocal => ("ReciprocalNode", "Reciprocal"),
			SgOp.SquareRoot => ("SquareRootNode", "Square Root"),
			SgOp.ReciprocalSquareRoot => ("ReciprocalSquareRootNode", "Reciprocal Square Root"),
			SgOp.Saturate => ("SaturateNode", "Saturate"),
			SgOp.Absolute => ("AbsoluteNode", "Absolute"),
			SgOp.Exponent2 => ("ExponentialNode", "Exponential"),
			SgOp.Logarithm2 => ("LogNode", "Log"),
			SgOp.Sine => ("SineNode", "Sine"),
			SgOp.Cosine => ("CosineNode", "Cosine"),
			SgOp.Fraction => ("FractionNode", "Fraction"),
			SgOp.Floor => ("FloorNode", "Floor"),
			SgOp.Ceiling => ("CeilingNode", "Ceiling"),
			SgOp.Round => ("RoundNode", "Round"),
			SgOp.Truncate => ("TruncateNode", "Truncate"),
			SgOp.DdX => ("DDXNode", "DDX"),
			SgOp.DdY => ("DDYNode", "DDY"),
			_ => null,
		};
	}

	/// <summary>
	/// A Lerp node: A, B, T and Out (slot 3).
	/// </summary>
	public static GraphNode Lerp()
	{
		GraphNode node = new(Prefix + "LerpNode", "Lerp");
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.DynamicVector));
		GraphSlot b = new(1, "B", "B", false, GraphSlotType.DynamicVector);
		b.Value = [1, 1, 1, 1];
		node.Slots.Add(b);
		node.Slots.Add(new GraphSlot(2, "T", "T", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(3, "Out", "Out", true, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// A Tiling And Offset node: UV, Tiling, Offset and Out (slot 3).
	/// </summary>
	public static GraphNode TilingAndOffset()
	{
		GraphNode node = new(Prefix + "TilingAndOffsetNode", "Tiling And Offset");
		node.Slots.Add(new GraphSlot(0, "UV", "UV", false, GraphSlotType.UV));
		GraphSlot tiling = new(1, "Tiling", "Tiling", false, GraphSlotType.Vector2);
		tiling.Value = [1, 1];
		node.Slots.Add(tiling);
		node.Slots.Add(new GraphSlot(2, "Offset", "Offset", false, GraphSlotType.Vector2));
		node.Slots.Add(new GraphSlot(3, "Out", "Out", true, GraphSlotType.Vector2));
		return node;
	}

	/// <summary>
	/// A Split Texture Transform node: In (texture), Tiling (1), Offset (2), Texture Only (3).
	/// </summary>
	public static GraphNode SplitTextureTransform()
	{
		GraphNode node = new(Prefix + "SplitTextureTransformNode", "Split Texture Transform");
		node.Slots.Add(new GraphSlot(0, "In", "In", false, GraphSlotType.Texture2DInput));
		node.Slots.Add(new GraphSlot(1, "Tiling", "Tiling", true, GraphSlotType.Vector2));
		node.Slots.Add(new GraphSlot(2, "Offset", "Offset", true, GraphSlotType.Vector2));
		node.Slots.Add(new GraphSlot(3, "Texture Only", "TextureOnly", true, GraphSlotType.Texture2D));
		return node;
	}

	/// <summary>
	/// A One Minus node.
	/// </summary>
	public static GraphNode OneMinus()
	{
		GraphNode node = new(Prefix + "OneMinusNode", "One Minus");
		GraphSlot input = new(0, "In", "In", false, GraphSlotType.DynamicVector);
		input.Value = [1, 1, 1, 1];
		node.Slots.Add(input);
		node.Slots.Add(new GraphSlot(1, "Out", "Out", true, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// A Dot Product node: A, B and Out (slot 2, one component).
	/// </summary>
	public static GraphNode Dot()
	{
		GraphNode node = new(Prefix + "DotProductNode", "Dot Product");
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(1, "B", "B", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(2, "Out", "Out", true, GraphSlotType.Vector1));
		return node;
	}

	/// <summary>
	/// A Split node: In and the outputs R (1), G (2), B (3), A (4).
	/// </summary>
	public static GraphNode Split()
	{
		GraphNode node = new(Prefix + "SplitNode", "Split");
		node.Slots.Add(new GraphSlot(0, "In", "In", false, GraphSlotType.DynamicVector));
		string[] names = ["R", "G", "B", "A"];
		for (int i = 0; i < 4; i++)
		{
			node.Slots.Add(new GraphSlot(i + 1, names[i], names[i], true, GraphSlotType.Vector1));
		}
		return node;
	}

	/// <summary>
	/// A Combine node: inputs R, G, B, A (0 to 3) and outputs RGBA (4), RGB (5), RG (6).
	/// </summary>
	public static GraphNode Combine()
	{
		GraphNode node = new(Prefix + "CombineNode", "Combine");
		string[] names = ["R", "G", "B", "A"];
		for (int i = 0; i < 4; i++)
		{
			node.Slots.Add(new GraphSlot(i, names[i], names[i], false, GraphSlotType.Vector1));
		}
		node.Slots.Add(new GraphSlot(4, "RGBA", "RGBA", true, GraphSlotType.Vector4));
		node.Slots.Add(new GraphSlot(5, "RGB", "RGB", true, GraphSlotType.Vector3));
		node.Slots.Add(new GraphSlot(6, "RG", "RG", true, GraphSlotType.Vector2));
		return node;
	}

	/// <summary>
	/// A Sample Texture 2D node: outputs RGBA (0), R (4) to A (7); inputs Texture (1), UV (2), Sampler (3).
	/// </summary>
	public static GraphNode SampleTexture2D(bool normal, bool globalMipBias)
	{
		GraphNode node = new(Prefix + "SampleTexture2DNode", "Sample Texture 2D");
		AddSampleOutputs(node, 4);
		GraphSlot texture = new(1, "Texture", "Texture", false, GraphSlotType.Texture2DInput);
		texture.DefaultTextureType = normal ? 3 : 0;
		node.Slots.Add(texture);
		node.Slots.Add(new GraphSlot(2, "UV", "UV", false, GraphSlotType.UV));
		node.Slots.Add(new GraphSlot(3, "Sampler", "Sampler", false, GraphSlotType.SamplerState));
		node.Fields.Add(new("m_TextureType", normal ? 1 : 0));
		node.Fields.Add(new("m_NormalMapSpace", 0));
		node.Fields.Add(new("m_EnableGlobalMipBias", globalMipBias));
		node.Fields.Add(new("m_MipSamplingMode", 0));
		return node;
	}

	/// <summary>
	/// A Sample Texture 2D LOD node: outputs RGBA (0), R (5) to A (8); inputs Texture (1), UV (2), Sampler (3), LOD (4).
	/// </summary>
	public static GraphNode SampleTexture2DLod(bool normal)
	{
		GraphNode node = new(Prefix + "SampleTexture2DLODNode", "Sample Texture 2D LOD");
		AddSampleOutputs(node, 5);
		GraphSlot texture = new(1, "Texture", "Texture", false, GraphSlotType.Texture2DInput);
		texture.DefaultTextureType = normal ? 3 : 0;
		node.Slots.Add(texture);
		node.Slots.Add(new GraphSlot(2, "UV", "UV", false, GraphSlotType.UV));
		node.Slots.Add(new GraphSlot(3, "Sampler", "Sampler", false, GraphSlotType.SamplerState));
		node.Slots.Add(new GraphSlot(4, "LOD", "LOD", false, GraphSlotType.Vector1));
		node.Fields.Add(new("m_TextureType", normal ? 1 : 0));
		node.Fields.Add(new("m_NormalMapSpace", 0));
		return node;
	}

	/// <summary>
	/// A Sample Texture 2D Array node: outputs RGBA (0), R (4) to A (7); inputs Texture Array (1), UV (2), Sampler (3), Index (8).
	/// </summary>
	public static GraphNode SampleTexture2DArray(bool globalMipBias)
	{
		GraphNode node = new(Prefix + "SampleTexture2DArrayNode", "Sample Texture 2D Array");
		AddSampleOutputs(node, 4);
		node.Slots.Add(new GraphSlot(1, "Texture Array", "Texture Array", false, GraphSlotType.Texture2DArrayInput));
		node.Slots.Add(new GraphSlot(8, "Index", "Index", false, GraphSlotType.Vector1));
		node.Slots.Add(new GraphSlot(2, "UV", "UV", false, GraphSlotType.UV));
		node.Slots.Add(new GraphSlot(3, "Sampler", "Sampler", false, GraphSlotType.SamplerState));
		node.Fields.Add(new("m_EnableGlobalMipBias", globalMipBias));
		node.Fields.Add(new("m_MipSamplingMode", 0));
		return node;
	}

	private static void AddSampleOutputs(GraphNode node, int firstChannelSlot)
	{
		GraphSlot rgba = new(0, "RGBA", "RGBA", true, GraphSlotType.Vector4);
		rgba.Stage = 2;
		node.Slots.Add(rgba);
		string[] names = ["R", "G", "B", "A"];
		for (int i = 0; i < 4; i++)
		{
			GraphSlot channel = new(firstChannelSlot + i, names[i], names[i], true, GraphSlotType.Vector1);
			channel.Stage = firstChannelSlot == 4 ? 2 : 3;
			node.Slots.Add(channel);
		}
		if (firstChannelSlot != 4)
		{
			rgba.Stage = 3;
		}
	}

	/// <summary>
	/// A UV node for texture coordinate set <paramref name="channel"/>; output Out (0, four components).
	/// </summary>
	public static GraphNode Uv(int channel)
	{
		GraphNode node = new(Prefix + "UVNode", "UV");
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector4));
		node.Fields.Add(new("m_OutputChannel", channel));
		return node;
	}

	/// <summary>
	/// A Position node in <paramref name="space"/> (0 object, 2 world).
	/// </summary>
	public static GraphNode Position(int space)
	{
		GraphNode node = new(Prefix + "PositionNode", "Position");
		node.Version = 1;
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector3));
		node.Fields.Add(new("m_Space", space));
		node.Fields.Add(new("m_PositionSource", 0));
		return node;
	}

	/// <summary>
	/// A Normal Vector or Tangent Vector node in <paramref name="space"/> (0 object, 2 world).
	/// </summary>
	public static GraphNode Direction(bool tangent, int space)
	{
		GraphNode node = new(Prefix + (tangent ? "TangentVectorNode" : "NormalVectorNode"), tangent ? "Tangent Vector" : "Normal Vector");
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector3));
		node.Fields.Add(new("m_Space", space));
		return node;
	}

	/// <summary>
	/// A View Direction node in world space (version 1, normalized); output Out (0).
	/// </summary>
	public static GraphNode ViewDirection()
	{
		GraphNode node = new(Prefix + "ViewDirectionNode", "View Direction");
		node.Version = 1;
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector3));
		node.Fields.Add(new("m_Space", 2));
		return node;
	}

	/// <summary>
	/// A Vertex Color node; output Out (0).
	/// </summary>
	public static GraphNode VertexColor()
	{
		GraphNode node = new(Prefix + "VertexColorNode", "Vertex Color");
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector4));
		return node;
	}

	/// <summary>
	/// A Time node: Time (0), Sine Time (1), Cosine Time (2), Delta Time (3), Smooth Delta (4).
	/// </summary>
	public static GraphNode Time()
	{
		GraphNode node = new(Prefix + "TimeNode", "Time");
		string[] names = ["Time", "Sine Time", "Cosine Time", "Delta Time", "Smooth Delta"];
		for (int i = 0; i < names.Length; i++)
		{
			node.Slots.Add(new GraphSlot(i, names[i], names[i], true, GraphSlotType.Vector1));
		}
		return node;
	}

	/// <summary>
	/// A Camera node; the position is output 0.
	/// </summary>
	public static GraphNode Camera()
	{
		GraphNode node = new(Prefix + "CameraNode", "Camera");
		node.Slots.Add(new GraphSlot(0, "Position", "Position", true, GraphSlotType.Vector3));
		node.Slots.Add(new GraphSlot(1, "Direction", "Direction", true, GraphSlotType.Vector3));
		string[] names = ["Orthographic", "Near Plane", "Far Plane", "Z Buffer Sign", "Width", "Height"];
		for (int i = 0; i < names.Length; i++)
		{
			node.Slots.Add(new GraphSlot(i + 2, names[i], names[i], true, GraphSlotType.Vector1));
		}
		return node;
	}

	/// <summary>
	/// A Screen Position node in <paramref name="mode"/> (0 Default, 1 Raw, 4 Pixel); output Out (0, four components).
	/// </summary>
	public static GraphNode ScreenPosition(int mode)
	{
		GraphNode node = new(Prefix + "ScreenPositionNode", "Screen Position");
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.Vector4));
		node.Fields.Add(new("m_ScreenSpaceType", mode));
		return node;
	}

	/// <summary>
	/// A Scene Depth node in Raw mode: UV (0, the default screen position when unconnected), Out (1).
	/// </summary>
	public static GraphNode SceneDepth()
	{
		GraphNode node = new(Prefix + "SceneDepthNode", "Scene Depth");
		node.Slots.Add(new GraphSlot(0, "UV", "UV", false, GraphSlotType.ScreenPosition));
		GraphSlot output = new(1, "Out", "Out", true, GraphSlotType.Vector1);
		output.Stage = 2;
		node.Slots.Add(output);
		node.Fields.Add(new("m_DepthSamplingMode", 1));
		return node;
	}

	/// <summary>
	/// A Scene Color node: UV (0, the default screen position when unconnected), Out (1, three components).
	/// </summary>
	public static GraphNode SceneColor()
	{
		GraphNode node = new(Prefix + "SceneColorNode", "Scene Color");
		node.Slots.Add(new GraphSlot(0, "UV", "UV", false, GraphSlotType.ScreenPosition));
		GraphSlot output = new(1, "Out", "Out", true, GraphSlotType.Vector3);
		output.Stage = 2;
		node.Slots.Add(output);
		return node;
	}

	/// <summary>
	/// A Keyword node for a boolean keyword: Out (0), On (1), Off (2).
	/// </summary>
	public static GraphNode Keyword(GraphKeyword keyword)
	{
		GraphNode node = new(Prefix + "KeywordNode", keyword.DisplayName);
		node.Keyword = keyword;
		node.Slots.Add(new GraphSlot(0, "Out", "Out", true, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(1, "On", "On", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(2, "Off", "Off", false, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// An Is Front Face node; output Out (0, boolean).
	/// </summary>
	public static GraphNode IsFrontFace()
	{
		GraphNode node = new(Prefix + "IsFrontFaceNode", "Is Front Face");
		GraphSlot output = new(0, "Out", "Out", true, GraphSlotType.Boolean);
		output.Stage = 2;
		output.Value = [1];
		node.Slots.Add(output);
		return node;
	}

	/// <summary>
	/// A Normalize node.
	/// </summary>
	public static GraphNode Normalize()
	{
		return Unary("NormalizeNode", "Normalize");
	}

	/// <summary>
	/// A Comparison node; inputs A, B, boolean output Out (2).
	/// </summary>
	public static GraphNode Comparison(SgCompare relation)
	{
		GraphNode node = new(Prefix + "ComparisonNode", "Comparison");
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.Vector1));
		node.Slots.Add(new GraphSlot(1, "B", "B", false, GraphSlotType.Vector1));
		node.Slots.Add(new GraphSlot(2, "Out", "Out", true, GraphSlotType.Boolean));
		node.Fields.Add(new("m_ComparisonType", relation switch
		{
			SgCompare.Equal => 0,
			SgCompare.NotEqual => 1,
			SgCompare.Less => 2,
			SgCompare.LessEqual => 3,
			SgCompare.Greater => 4,
			_ => 5,
		}));
		return node;
	}

	/// <summary>
	/// A Branch node: Predicate (0), True (1), False (2), Out (3).
	/// </summary>
	public static GraphNode Branch()
	{
		GraphNode node = new(Prefix + "BranchNode", "Branch");
		node.Slots.Add(new GraphSlot(0, "Predicate", "Predicate", false, GraphSlotType.Boolean));
		node.Slots.Add(new GraphSlot(1, "True", "True", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(2, "False", "False", false, GraphSlotType.DynamicVector));
		node.Slots.Add(new GraphSlot(3, "Out", "Out", true, GraphSlotType.DynamicVector));
		return node;
	}

	/// <summary>
	/// An And, Or (inputs A, B, output 2) or Not (input In, output 1) node.
	/// </summary>
	public static GraphNode Logic(SgOp op)
	{
		if (op == SgOp.Not)
		{
			GraphNode not = new(Prefix + "NotNode", "Not");
			not.Slots.Add(new GraphSlot(0, "In", "In", false, GraphSlotType.Boolean));
			not.Slots.Add(new GraphSlot(1, "Out", "Out", true, GraphSlotType.Boolean));
			return not;
		}
		GraphNode node = new(Prefix + (op == SgOp.And ? "AndNode" : "OrNode"), op == SgOp.And ? "And" : "Or");
		node.Slots.Add(new GraphSlot(0, "A", "A", false, GraphSlotType.Boolean));
		node.Slots.Add(new GraphSlot(1, "B", "B", false, GraphSlotType.Boolean));
		node.Slots.Add(new GraphSlot(2, "Out", "Out", true, GraphSlotType.Boolean));
		return node;
	}

	/// <summary>
	/// A Custom Function node in string mode.
	/// </summary>
	public static GraphNode CustomFunction(string name, string body)
	{
		GraphNode node = new(Prefix + "CustomFunctionNode", $"{name} (Custom Function)");
		node.Version = 1;
		node.Fields.Add(new("m_SourceType", 1));
		node.Fields.Add(new("m_FunctionName", name));
		node.Fields.Add(new("m_FunctionSource", string.Empty));
		node.Fields.Add(new("m_FunctionBody", body));
		return node;
	}
}
