using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// The serialized type of a <see cref="GraphSlot"/>.
/// </summary>
internal enum GraphSlotType
{
	Vector1,
	Vector2,
	Vector3,
	Vector4,
	DynamicVector,
	DynamicValue,
	ColorRGB,
	ColorRGBA,
	Normal,
	Position,
	Tangent,
	UV,
	Boolean,
	Texture2D,
	Texture2DInput,
	Texture2DArray,
	Texture2DArrayInput,
	Texture3D,
	Texture3DInput,
	Cubemap,
	CubemapInput,
	SamplerState,
	/// <summary>A screen position input, which uses the Screen Position node's Default mode when unconnected.</summary>
	ScreenPosition,
}

/// <summary>
/// An input or output port of a <see cref="GraphNode"/>.
/// </summary>
/// <param name="Id">The slot id, unique within the node.</param>
/// <param name="DisplayName">The label.</param>
/// <param name="ShaderOutputName">The name used in generated code.</param>
/// <param name="IsOutput">Whether this is an output.</param>
/// <param name="Type">The slot type.</param>
internal sealed record class GraphSlot(int Id, string DisplayName, string ShaderOutputName, bool IsOutput, GraphSlotType Type)
{
	/// <summary>
	/// The stages the slot can be used in: 1 vertex, 2 fragment, 3 both.
	/// </summary>
	public int Stage { get; set; } = 3;

	/// <summary>
	/// The value an unconnected input uses.
	/// </summary>
	public float[] Value { get; set; } = [0, 0, 0, 0];

	/// <summary>
	/// The coordinate space of normal, position and tangent block slots, or the color mode of color block slots.
	/// </summary>
	public int Space { get; set; }

	/// <summary>
	/// The default texture type of a texture input slot.
	/// </summary>
	public int DefaultTextureType { get; set; }
}

/// <summary>
/// One node of a graph.
/// </summary>
/// <param name="TypeName">The full serialized type name, such as UnityEditor.ShaderGraph.AddNode.</param>
/// <param name="Name">The node title.</param>
internal sealed record class GraphNode(string TypeName, string Name)
{
	/// <summary>
	/// The serialized version of the node type.
	/// </summary>
	public int Version { get; set; }

	/// <summary>
	/// The ports.
	/// </summary>
	public List<GraphSlot> Slots { get; } = [];

	/// <summary>
	/// The type-specific fields, written after the common ones. Values are int, float, bool or string.
	/// </summary>
	public List<KeyValuePair<string, object>> Fields { get; } = [];

	/// <summary>
	/// The property a property node reads.
	/// </summary>
	public GraphProperty? Property { get; set; }

	/// <summary>
	/// The keyword a Keyword node switches on.
	/// </summary>
	public GraphKeyword? Keyword { get; set; }

	/// <summary>
	/// The block descriptor of a block node, such as SurfaceDescription.BaseColor.
	/// </summary>
	public string? Descriptor { get; set; }

	/// <summary>
	/// The object id, assigned when the graph is written.
	/// </summary>
	public string ObjectId { get; set; } = string.Empty;

	/// <summary>
	/// The position in the graph view.
	/// </summary>
	public float X { get; set; }

	/// <summary>
	/// The position in the graph view.
	/// </summary>
	public float Y { get; set; }

	/// <summary>
	/// The slot with id <paramref name="id"/>.
	/// </summary>
	public GraphSlot Slot(int id)
	{
		return Slots.First(s => s.Id == id);
	}
}

/// <summary>
/// A connection from an output slot to an input slot.
/// </summary>
/// <param name="From">The node of the output.</param>
/// <param name="FromSlot">The output slot id.</param>
/// <param name="To">The node of the input.</param>
/// <param name="ToSlot">The input slot id.</param>
internal sealed record class GraphEdge(GraphNode From, int FromSlot, GraphNode To, int ToSlot);

/// <summary>
/// A whole graph, ready to be written by <see cref="ShaderGraphJsonWriter"/>.
/// </summary>
/// <param name="Name">The shader name, used to derive stable object ids.</param>
/// <param name="Path">The graph path: the shader name without its last segment.</param>
/// <param name="Target">The target settings.</param>
internal sealed record class GraphDocument(string Name, string Path, GraphTargetSettings Target)
{
	/// <summary>
	/// The blackboard properties.
	/// </summary>
	public List<GraphProperty> Properties { get; } = [];

	/// <summary>
	/// The blackboard keywords.
	/// </summary>
	public List<GraphKeyword> Keywords { get; } = [];

	/// <summary>
	/// The nodes that are not blocks.
	/// </summary>
	public List<GraphNode> Nodes { get; } = [];

	/// <summary>
	/// The blocks of the vertex context, in order.
	/// </summary>
	public List<GraphNode> VertexBlocks { get; } = [];

	/// <summary>
	/// The blocks of the fragment context, in order.
	/// </summary>
	public List<GraphNode> FragmentBlocks { get; } = [];

	/// <summary>
	/// The connections.
	/// </summary>
	public List<GraphEdge> Edges { get; } = [];

	/// <summary>
	/// Sticky notes: title and text.
	/// </summary>
	public List<(string Title, string Text)> Notes { get; } = [];
}
