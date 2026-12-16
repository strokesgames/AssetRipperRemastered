namespace AssetRipper.ShaderDecompiler.ShaderGraph.Target;

/// <summary>
/// The settings of the Universal target and its Lit or Unlit sub-target, as Shader Graph serializes them.
/// </summary>
/// <remarks>
/// Enum values are stored as the numbers Shader Graph uses: <c>SurfaceType</c> Opaque 0 / Transparent 1, <c>AlphaMode</c>
/// Alpha 0 / Premultiply 1 / Additive 2 / Multiply 3, <c>RenderFace</c> Both 0 / Back 1 / Front 2, <c>ZTestMode</c> as
/// <c>CompareFunction</c>, <c>ZWriteControl</c> Auto 0 / ForceEnabled 1 / ForceDisabled 2, <c>WorkflowMode</c> Specular 0 / Metallic 1.
/// </remarks>
internal sealed class GraphTargetSettings
{
	/// <summary>
	/// The target the graph uses.
	/// </summary>
	public GraphTargetKind Kind { get; set; }

	/// <summary>
	/// Whether materials may override the render state (the "Allow Material Override" option).
	/// </summary>
	public bool AllowMaterialOverride { get; set; }

	/// <summary>
	/// 0 for opaque, 1 for transparent.
	/// </summary>
	public int SurfaceType { get; set; }

	/// <summary>
	/// The blending mode of transparent surfaces.
	/// </summary>
	public int AlphaMode { get; set; }

	/// <summary>
	/// The faces that are rendered.
	/// </summary>
	public int RenderFace { get; set; } = 2;

	/// <summary>
	/// The depth test.
	/// </summary>
	public int ZTestMode { get; set; } = 4;

	/// <summary>
	/// Whether depth writes follow the surface type or are forced.
	/// </summary>
	public int ZWriteControl { get; set; }

	/// <summary>
	/// Whether the graph clips by alpha.
	/// </summary>
	public bool AlphaClip { get; set; }

	/// <summary>
	/// Whether the graph casts shadows.
	/// </summary>
	public bool CastShadows { get; set; } = true;

	/// <summary>
	/// Whether the graph receives shadows.
	/// </summary>
	public bool ReceiveShadows { get; set; } = true;

	/// <summary>
	/// The Lit workflow.
	/// </summary>
	public int WorkflowMode { get; set; } = 1;

	/// <summary>
	/// The space of the fragment normal block: 0 tangent, 1 object, 2 world.
	/// </summary>
	public int NormalDropOffSpace { get; set; }

	/// <summary>
	/// Whether transparent Lit surfaces keep their specular highlights when faded.
	/// </summary>
	public bool BlendModePreserveSpecular { get; set; } = true;

	/// <summary>
	/// The settings of the High Definition target, or null for a Universal graph.
	/// </summary>
	public HighDefinitionTargetSettings? HighDefinition { get; set; }

	/// <summary>
	/// How each setting was decided, for the report.
	/// </summary>
	public List<string> Notes { get; } = [];

	/// <summary>
	/// A copy of the settings without the notes, for reading other variants without changing these settings.
	/// </summary>
	public GraphTargetSettings Copy()
	{
		GraphTargetSettings copy = new();
		copy.Kind = Kind;
		copy.AllowMaterialOverride = AllowMaterialOverride;
		copy.SurfaceType = SurfaceType;
		copy.AlphaMode = AlphaMode;
		copy.RenderFace = RenderFace;
		copy.ZTestMode = ZTestMode;
		copy.ZWriteControl = ZWriteControl;
		copy.AlphaClip = AlphaClip;
		copy.CastShadows = CastShadows;
		copy.ReceiveShadows = ReceiveShadows;
		copy.WorkflowMode = WorkflowMode;
		copy.NormalDropOffSpace = NormalDropOffSpace;
		copy.BlendModePreserveSpecular = BlendModePreserveSpecular;
		copy.HighDefinition = HighDefinition;
		return copy;
	}
}
