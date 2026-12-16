namespace AssetRipper.ShaderDecompiler.ShaderGraph.Target;

/// <summary>
/// The settings of the High Definition target, as HDRP's Shader Graph serializes them in its <c>SystemData</c>,
/// <c>BuiltinData</c>, <c>LightingData</c>, <c>HDLitData</c> and <c>HDUnlitData</c> objects.
/// </summary>
/// <remarks>
/// Enum values are stored as the numbers HDRP uses: <c>SurfaceType</c> Opaque 0 / Transparent 1; <c>RenderQueueType</c>
/// Background 0 / Opaque 1 / AfterPostProcessOpaque 2 / PreRefraction 3 / Transparent 4 / LowTransparent 5 /
/// AfterPostprocessTransparent 6; <c>BlendMode</c> Alpha 0 / Additive 1 / Premultiply 4; <c>DoubleSidedMode</c> Disabled 0 /
/// Enabled 1 / FlippedNormals 2 / MirroredNormals 3; cull modes as <c>CullMode</c>; <c>SpecularOcclusionMode</c> Off 0 / FromAO 1
/// / FromAOAndBentNormal 2 / Custom 3; <c>MaterialType</c> Standard 0 / SubsurfaceScattering 1 / Anisotropy 2 / Iridescence 3 /
/// SpecularColor 4 / Translucent 5.
/// </remarks>
internal sealed class HighDefinitionTargetSettings
{
	/// <summary>0 for opaque, 1 for transparent.</summary>
	public int SurfaceType { get; set; }

	/// <summary>The render queue type (the rendering pass).</summary>
	public int RenderingPass { get; set; } = 1;

	/// <summary>The blending mode of transparent surfaces.</summary>
	public int BlendMode { get; set; }

	/// <summary>The depth test of transparent surfaces.</summary>
	public int ZTest { get; set; } = 4;

	/// <summary>Whether transparent surfaces write depth.</summary>
	public bool ZWrite { get; set; }

	/// <summary>The culling of transparent surfaces.</summary>
	public int TransparentCullMode { get; set; } = 2;

	/// <summary>The culling of opaque surfaces.</summary>
	public int OpaqueCullMode { get; set; } = 2;

	/// <summary>The sorting priority of transparent surfaces.</summary>
	public int SortPriority { get; set; }

	/// <summary>Whether the graph clips by alpha.</summary>
	public bool AlphaTest { get; set; }

	/// <summary>The double sided mode.</summary>
	public int DoubleSidedMode { get; set; }

	/// <summary>Whether the graph is tessellated.</summary>
	public bool Tessellation { get; set; }

	/// <summary>The tessellation mode: None 0, Phong 1.</summary>
	public int TessellationMode { get; set; }

	/// <summary>The distance at which tessellation starts to fade.</summary>
	public float TessellationFactorMinDistance { get; set; } = 20;

	/// <summary>The distance beyond which there is no tessellation.</summary>
	public float TessellationFactorMaxDistance { get; set; } = 50;

	/// <summary>The triangle size in pixels that tessellation aims for.</summary>
	public float TessellationFactorTriangleSize { get; set; } = 100;

	/// <summary>The Phong tessellation shape factor.</summary>
	public float TessellationShapeFactor { get; set; } = 0.75f;

	/// <summary>The back face culling epsilon of tessellated patches.</summary>
	public float TessellationBackFaceCullEpsilon { get; set; } = -0.25f;

	/// <summary>The largest displacement, which extends the culling bounds.</summary>
	public float TessellationMaxDisplacement { get; set; } = 0.01f;

	/// <summary>Whether the graph adds precomputed velocity to its motion vectors.</summary>
	public bool AddPrecomputedVelocity { get; set; }

	/// <summary>Whether transparent surfaces write motion vectors.</summary>
	public bool TransparentWritesMotionVectors { get; set; }

	/// <summary>Whether the graph offsets depth.</summary>
	public bool DepthOffset { get; set; }

	/// <summary>Whether the depth offset is conservative.</summary>
	public bool ConservativeDepthOffset { get; set; }

	/// <summary>Whether fog applies to transparent surfaces.</summary>
	public bool TransparencyFog { get; set; } = true;

	/// <summary>Whether shadows use their own alpha clip threshold.</summary>
	public bool AlphaTestShadow { get; set; }

	/// <summary>Whether transparent surfaces render their back faces first.</summary>
	public bool BackThenFrontRendering { get; set; }

	/// <summary>Whether transparent surfaces have a depth prepass.</summary>
	public bool TransparentDepthPrepass { get; set; }

	/// <summary>Whether transparent surfaces have a depth postpass.</summary>
	public bool TransparentDepthPostpass { get; set; }

	/// <summary>Whether the graph supports LOD cross-fading.</summary>
	public bool SupportLodCrossFade { get; set; }

	/// <summary>Whether transparent Lit surfaces keep their specular highlights when faded.</summary>
	public bool BlendPreserveSpecular { get; set; } = true;

	/// <summary>Whether Lit surfaces receive decals.</summary>
	public bool ReceiveDecals { get; set; } = true;

	/// <summary>Whether opaque Lit surfaces receive screen space reflections.</summary>
	public bool ReceiveSsr { get; set; } = true;

	/// <summary>Whether transparent Lit surfaces receive screen space reflections.</summary>
	public bool ReceiveSsrTransparent { get; set; }

	/// <summary>How Lit surfaces compute their specular occlusion.</summary>
	public int SpecularOcclusionMode { get; set; } = 1;

	/// <summary>The Lit material type.</summary>
	public int MaterialType { get; set; }

	/// <summary>The refraction model of transparent Lit surfaces: None 0, Planar 1, Sphere 2, Thin 3.</summary>
	public int RefractionModel { get; set; }

	/// <summary>Whether the material is ray traced.</summary>
	public bool RayTracing { get; set; }

	/// <summary>Whether an Unlit surface is a shadow matte.</summary>
	public bool ShadowMatte { get; set; }
}
