using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

/// <summary>
/// A block of the vertex or fragment context of a graph.
/// </summary>
public enum SurfaceBlockKind
{
	/// <summary>Object space vertex position.</summary>
	VertexPosition,
	/// <summary>Object space vertex normal.</summary>
	VertexNormal,
	/// <summary>Object space vertex tangent.</summary>
	VertexTangent,
	/// <summary>Base color.</summary>
	BaseColor,
	/// <summary>Tangent space normal.</summary>
	NormalTS,
	/// <summary>Metallic.</summary>
	Metallic,
	/// <summary>Smoothness.</summary>
	Smoothness,
	/// <summary>Emission.</summary>
	Emission,
	/// <summary>Ambient occlusion.</summary>
	Occlusion,
	/// <summary>Alpha.</summary>
	Alpha,
	/// <summary>Alpha clip threshold.</summary>
	AlphaClipThreshold,
	/// <summary>Tangent space bent normal (High Definition Lit).</summary>
	BentNormal,
}

/// <summary>
/// How the value of a block was obtained.
/// </summary>
public enum SurfaceBlockStatus
{
	/// <summary>
	/// The value was recovered from the compiled code.
	/// </summary>
	Recovered,

	/// <summary>
	/// The compiled code shows the block's default value, so the block is left unconnected.
	/// </summary>
	Default,

	/// <summary>
	/// The value could not be recovered; the block keeps Shader Graph's default, which may differ from the original.
	/// </summary>
	NotRecovered,
}

/// <summary>
/// The recovered value of one block.
/// </summary>
/// <param name="Kind">The block.</param>
internal sealed record class SurfaceBlock(SurfaceBlockKind Kind)
{
	/// <summary>
	/// The recovered lanes, when <see cref="Status"/> is <see cref="SurfaceBlockStatus.Recovered"/>.
	/// </summary>
	public SgExpression[]? Lanes { get; set; }

	/// <summary>
	/// How the value was obtained.
	/// </summary>
	public SurfaceBlockStatus Status { get; set; } = SurfaceBlockStatus.NotRecovered;

	/// <summary>
	/// The pass the value came from, or a short description of the method.
	/// </summary>
	public string Origin { get; set; } = string.Empty;

	/// <summary>
	/// Explanations for the report.
	/// </summary>
	public List<string> Notes { get; } = [];

	/// <summary>
	/// Whether the block belongs to the vertex context.
	/// </summary>
	public bool IsVertex => Kind is SurfaceBlockKind.VertexPosition or SurfaceBlockKind.VertexNormal or SurfaceBlockKind.VertexTangent;

	/// <summary>
	/// The number of components of the block.
	/// </summary>
	public int Width => GetWidth(Kind);

	/// <summary>
	/// Marks the block as recovered.
	/// </summary>
	public void SetRecovered(SgExpression[] lanes, string origin)
	{
		Lanes = lanes;
		Status = SurfaceBlockStatus.Recovered;
		Origin = origin;
	}

	/// <summary>
	/// Marks the block as having its default value.
	/// </summary>
	public void SetDefault(string origin, string note)
	{
		Lanes = null;
		Status = SurfaceBlockStatus.Default;
		Origin = origin;
		Notes.Add(note);
	}

	/// <summary>
	/// The number of components of <paramref name="kind"/>.
	/// </summary>
	public static int GetWidth(SurfaceBlockKind kind)
	{
		return kind switch
		{
			SurfaceBlockKind.VertexPosition or SurfaceBlockKind.VertexNormal or SurfaceBlockKind.VertexTangent
				or SurfaceBlockKind.BaseColor or SurfaceBlockKind.NormalTS or SurfaceBlockKind.Emission or SurfaceBlockKind.BentNormal => 3,
			_ => 1,
		};
	}
}
