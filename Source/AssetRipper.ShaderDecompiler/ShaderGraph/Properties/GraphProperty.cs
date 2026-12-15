namespace AssetRipper.ShaderDecompiler.ShaderGraph.Properties;

/// <summary>
/// The blackboard type of a <see cref="GraphProperty"/>.
/// </summary>
internal enum GraphPropertyType
{
	Float,
	Slider,
	Integer,
	Boolean,
	Vector2,
	Vector3,
	Vector4,
	Color,
	Texture2D,
	Texture2DArray,
	Texture3D,
	Cubemap,
}

/// <summary>
/// One property of the Shader Graph blackboard.
/// </summary>
/// <param name="ReferenceName">The reference name, which materials use; kept exactly so existing materials keep their values.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Type">The property type.</param>
internal sealed record class GraphProperty(string ReferenceName, string DisplayName, GraphPropertyType Type)
{
	/// <summary>
	/// The default value; one component for scalars, four for vectors and colors.
	/// </summary>
	public float[] Value { get; set; } = [0, 0, 0, 0];

	/// <summary>
	/// The slider range.
	/// </summary>
	public float RangeMin { get; set; }

	/// <summary>
	/// The slider range.
	/// </summary>
	public float RangeMax { get; set; } = 1;

	/// <summary>
	/// Whether a color is HDR.
	/// </summary>
	public bool Hdr { get; set; }

	/// <summary>
	/// Whether this is the main texture or main color.
	/// </summary>
	public bool IsMain { get; set; }

	/// <summary>
	/// Whether a texture has the tiling and offset (<c>_ST</c>) values.
	/// </summary>
	public bool UseTilingAndOffset { get; set; }

	/// <summary>
	/// The default texture: 0 white, 1 black, 2 grey, 3 normal map (bump), 4 linear grey, 5 red.
	/// </summary>
	public int DefaultTextureType { get; set; }

	/// <summary>
	/// Whether the material inspector hides the property.
	/// </summary>
	public bool Hidden { get; set; }

	/// <summary>
	/// Whether the property appears in the shader's property block. Shader Graph properties that are not exposed only exist in the constant buffer.
	/// </summary>
	public bool Exposed { get; set; } = true;

	/// <summary>
	/// Whether the original was a texture embedded in a node rather than a blackboard property.
	/// </summary>
	public bool WasEmbeddedTexture { get; set; }

	/// <summary>
	/// Whether this is a texture type.
	/// </summary>
	public bool IsTexture => Type is GraphPropertyType.Texture2D or GraphPropertyType.Texture2DArray or GraphPropertyType.Texture3D or GraphPropertyType.Cubemap;

	/// <summary>
	/// The number of components the property's value has in HLSL.
	/// </summary>
	public int Width => Type switch
	{
		GraphPropertyType.Vector2 => 2,
		GraphPropertyType.Vector3 => 3,
		GraphPropertyType.Vector4 or GraphPropertyType.Color => 4,
		_ => 1,
	};
}

/// <summary>
/// A boolean keyword of the Shader Graph blackboard.
/// </summary>
/// <param name="ReferenceName">The keyword, such as <c>_USE_DETAIL</c>.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="MultiCompile">Whether it is declared with multi_compile rather than shader_feature.</param>
/// <param name="Global">Whether it is a global keyword.</param>
/// <param name="DefaultOn">The default state.</param>
internal sealed record class GraphKeyword(string ReferenceName, string DisplayName, bool MultiCompile, bool Global, bool DefaultOn);
