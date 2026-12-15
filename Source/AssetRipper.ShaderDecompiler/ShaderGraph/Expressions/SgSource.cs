namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// What a leaf of a recovered expression reads.
/// </summary>
internal enum SgSourceKind
{
	/// <summary>
	/// A material property, read from <c>UnityPerMaterial</c> or the global constant buffer. The name is the reference name.
	/// </summary>
	Property,

	/// <summary>
	/// Any other constant buffer member, such as <c>_TimeParameters</c> or <c>unity_ObjectToWorld</c>.
	/// </summary>
	/// <remarks>
	/// Vectors use the component index; matrices use <c>row * 4 + column</c>.
	/// </remarks>
	Global,

	/// <summary>
	/// A vertex attribute; the name is the semantic, such as POSITION or TEXCOORD0.
	/// </summary>
	Attribute,

	/// <summary>
	/// An interpolated value that could not be matched to a Shader Graph input; the name is the semantic.
	/// </summary>
	Interpolator,

	/// <summary>
	/// A Shader Graph input recognized from the interpolators, such as UV0 or NormalWS.
	/// </summary>
	Semantic,
}

/// <summary>
/// One component of a value a recovered expression reads.
/// </summary>
/// <param name="Kind">What is read.</param>
/// <param name="Name">The property, member, semantic or input name.</param>
/// <param name="Component">The component; for matrices <c>row * 4 + column</c>.</param>
internal readonly record struct SgSource(SgSourceKind Kind, string Name, int Component)
{
	/// <summary>
	/// The texture coordinate set <c>UV0</c>.
	/// </summary>
	public const string Uv0 = "UV0";

	/// <summary>
	/// The world space position.
	/// </summary>
	public const string PositionWorld = "PositionWS";

	/// <summary>
	/// The object space position.
	/// </summary>
	public const string PositionObject = "PositionOS";

	/// <summary>
	/// The world space normal.
	/// </summary>
	public const string NormalWorld = "NormalWS";

	/// <summary>
	/// The object space normal.
	/// </summary>
	public const string NormalObject = "NormalOS";

	/// <summary>
	/// The world space tangent.
	/// </summary>
	public const string TangentWorld = "TangentWS";

	/// <summary>
	/// The object space tangent.
	/// </summary>
	public const string TangentObject = "TangentOS";

	/// <summary>
	/// The sign of the bitangent stored in the tangent's w component.
	/// </summary>
	public const string TangentSign = "TangentSign";

	/// <summary>
	/// The normalized world space direction from the surface to the camera.
	/// </summary>
	public const string ViewDirectionWorld = "ViewDirWS";

	/// <summary>
	/// The vertex color.
	/// </summary>
	public const string VertexColor = "VertexColor";

	/// <summary>
	/// The pixel position (SV_Position in a fragment program).
	/// </summary>
	public const string PixelPosition = "PixelPosition";

	/// <summary>
	/// Whether the fragment belongs to a front face.
	/// </summary>
	public const string FrontFace = "FrontFace";

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"{Kind}:{Name}.{Component.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
	}
}
