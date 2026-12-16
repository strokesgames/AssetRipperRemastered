using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Target;

/// <summary>
/// Recovers the High Definition target settings from the material properties HDRP's Shader Graph adds to every graph.
/// </summary>
/// <remarks>
/// HDRP writes its target settings into the defaults of hidden material properties (<c>_SurfaceType</c>, <c>_BlendMode</c>,
/// <c>_AlphaCutoffEnable</c>, <c>_DoubleSidedEnable</c>, <c>_RenderQueueType</c> and so on), because its material inspector
/// reads them back, so a build keeps them exactly. Those properties are left off the blackboard (see <see cref="Injected"/>),
/// because Shader Graph adds them again on import.
/// </remarks>
internal static class HighDefinitionTargetReader
{
	/// <summary>
	/// The properties HDRP's Shader Graph targets add to every graph, which the blackboard leaves out.
	/// </summary>
	public static readonly HashSet<string> Injected = new(StringComparer.Ordinal)
	{
		"_EmissionColor", "_RenderQueueType", "_AddPrecomputedVelocity", "_DepthOffsetEnable", "_ConservativeDepthOffsetEnable",
		"_TransparentWritingMotionVec", "_AlphaCutoffEnable", "_TransparentSortPriority", "_UseShadowThreshold", "_DoubleSidedEnable",
		"_DoubleSidedNormalMode", "_DoubleSidedConstants", "_DoubleSidedGIMode", "_TransparentDepthPrepassEnable",
		"_TransparentDepthPostpassEnable", "_SurfaceType", "_BlendMode", "_SrcBlend", "_DstBlend", "_AlphaSrcBlend", "_AlphaDstBlend",
		"_ZWrite", "_TransparentZWrite", "_CullMode", "_EnableFogOnTransparent", "_CullModeForward", "_TransparentCullMode",
		"_OpaqueCullMode", "_ZTestDepthEqualForOpaque", "_ZTestTransparent", "_TransparentBackfaceEnable", "_TessellationMode",
		"_TessellationFactorMinDistance", "_TessellationFactorMaxDistance", "_TessellationFactorTriangleSize", "_TessellationShapeFactor",
		"_TessellationBackFaceCullEpsilon", "_TessellationMaxDisplacement", "_RequireSplitLighting", "_ReceivesSSR",
		"_ReceivesSSRTransparent", "_EnableBlendModePreserveSpecularLighting", "_SupportDecals", "_ExcludeFromTUAndAA", "_ZTestGBuffer",
		"_RayTracing", "_RefractionModel", "_StencilRef", "_StencilWriteMask", "_StencilRefDepth", "_StencilWriteMaskDepth",
		"_StencilRefMV", "_StencilWriteMaskMV", "_StencilRefDistortionVec", "_StencilWriteMaskDistortionVec", "_StencilRefGBuffer",
		"_StencilWriteMaskGBuffer", "_ZTestModeDistortion", "_DistortionEnable", "_DistortionOnly", "_DistortionDepthTest",
		"_DistortionBlendMode", "_DistortionSrcBlend", "_DistortionDstBlend", "_DistortionBlurSrcBlend", "_DistortionBlurDstBlend",
		"_DistortionBlurBlendMode", "_AlphaToMask", "_AlphaToMaskInspectorValue", "_ShadowMatteFilter", "_MaterialID",
		"_TransmissionEnable", "_DiffusionProfileHash", "_DiffusionProfileAsset", "_SpecularOcclusionMode",
		"unity_Lightmaps", "unity_LightmapsInd", "unity_ShadowMasks",
	};

	/// <summary>
	/// Reads the target settings of <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The parsed shader.</param>
	/// <param name="kind">The High Definition Lit or Unlit target.</param>
	/// <param name="keywords">Every keyword of the loaded variants.</param>
	/// <param name="tessellated">Whether the passes have hull and domain programs.</param>
	public static GraphTargetSettings Read(ISerializedShader shader, GraphTargetKind kind, IReadOnlySet<string> keywords, bool tessellated)
	{
		Dictionary<string, float> defaults = new(StringComparer.Ordinal);
		foreach (ISerializedProperty property in shader.PropInfo.Props)
		{
			defaults.TryAdd(property.Name.String, property.DefValue_0_);
		}
		float Get(string name, float fallback)
		{
			return defaults.TryGetValue(name, out float value) ? value : fallback;
		}
		bool Flag(string name, bool fallback)
		{
			return Get(name, fallback ? 1 : 0) != 0;
		}

		GraphTargetSettings settings = new();
		settings.Kind = kind;
		HighDefinitionTargetSettings hd = new();
		settings.HighDefinition = hd;
		hd.SurfaceType = (int)Get("_SurfaceType", 0);
		hd.RenderingPass = (int)Get("_RenderQueueType", hd.SurfaceType == 0 ? 1 : 4);
		hd.BlendMode = (int)Get("_BlendMode", 0);
		hd.ZTest = (int)Get("_ZTestTransparent", 4);
		hd.ZWrite = Flag("_TransparentZWrite", false);
		hd.TransparentCullMode = (int)Get("_TransparentCullMode", 2);
		hd.OpaqueCullMode = (int)Get("_OpaqueCullMode", 2);
		hd.SortPriority = (int)Get("_TransparentSortPriority", 0);
		hd.AlphaTest = Flag("_AlphaCutoffEnable", false);
		hd.DoubleSidedMode = !Flag("_DoubleSidedEnable", false)
			? 0
			: (int)Get("_DoubleSidedNormalMode", 2) switch
			{
				0 => 2,
				1 => 3,
				_ => 1,
			};
		hd.Tessellation = tessellated;
		if (tessellated)
		{
			hd.TessellationMode = (int)Get("_TessellationMode", 0);
			hd.TessellationFactorMinDistance = Get("_TessellationFactorMinDistance", hd.TessellationFactorMinDistance);
			hd.TessellationFactorMaxDistance = Get("_TessellationFactorMaxDistance", hd.TessellationFactorMaxDistance);
			hd.TessellationFactorTriangleSize = Get("_TessellationFactorTriangleSize", hd.TessellationFactorTriangleSize);
			hd.TessellationShapeFactor = Get("_TessellationShapeFactor", hd.TessellationShapeFactor);
			hd.TessellationBackFaceCullEpsilon = Get("_TessellationBackFaceCullEpsilon", hd.TessellationBackFaceCullEpsilon);
			hd.TessellationMaxDisplacement = Get("_TessellationMaxDisplacement", hd.TessellationMaxDisplacement);
		}
		hd.AddPrecomputedVelocity = Flag("_AddPrecomputedVelocity", false);
		hd.TransparentWritesMotionVectors = Flag("_TransparentWritingMotionVec", false);
		hd.DepthOffset = Flag("_DepthOffsetEnable", false);
		hd.ConservativeDepthOffset = Flag("_ConservativeDepthOffsetEnable", false);
		hd.TransparencyFog = Flag("_EnableFogOnTransparent", true);
		hd.AlphaTestShadow = Flag("_UseShadowThreshold", false);
		hd.BackThenFrontRendering = Flag("_TransparentBackfaceEnable", false);
		hd.TransparentDepthPrepass = Flag("_TransparentDepthPrepassEnable", false);
		hd.TransparentDepthPostpass = Flag("_TransparentDepthPostpassEnable", false);
		hd.SupportLodCrossFade = keywords.Contains("LOD_FADE_CROSSFADE");
		hd.BlendPreserveSpecular = Flag("_EnableBlendModePreserveSpecularLighting", true);
		hd.ReceiveDecals = Flag("_SupportDecals", true);
		hd.ReceiveSsr = Flag("_ReceivesSSR", true);
		hd.ReceiveSsrTransparent = Flag("_ReceivesSSRTransparent", false);
		hd.RayTracing = Flag("_RayTracing", false);
		hd.RefractionModel = (int)Get("_RefractionModel", 0);

		settings.SurfaceType = hd.SurfaceType;
		settings.AlphaClip = hd.AlphaTest;
		settings.CastShadows = true;
		settings.Notes.Add("The High Definition target settings were read from the defaults of the material properties HDRP adds to every graph.");
		return settings;
	}

	/// <summary>
	/// Describes the High Definition settings for the report.
	/// </summary>
	public static IEnumerable<string> Describe(GraphTargetSettings settings)
	{
		HighDefinitionTargetSettings hd = settings.HighDefinition!;
		yield return $"Surface Type: {(hd.SurfaceType == 0 ? "Opaque" : "Transparent")}";
		yield return $"Rendering Pass: {hd.RenderingPass.ToString(CultureInfo.InvariantCulture)} (RenderQueueType)";
		if (hd.SurfaceType == 1)
		{
			yield return $"Blending Mode: {hd.BlendMode switch { 1 => "Additive", 4 => "Premultiply", _ => "Alpha" }}";
			yield return $"Depth Write: {hd.ZWrite}";
			yield return $"Depth Test: {hd.ZTest.ToString(CultureInfo.InvariantCulture)} (CompareFunction)";
			yield return $"Cull Mode: {hd.TransparentCullMode.ToString(CultureInfo.InvariantCulture)} (CullMode)";
		}
		else
		{
			yield return $"Cull Mode: {hd.OpaqueCullMode.ToString(CultureInfo.InvariantCulture)} (CullMode)";
		}
		yield return $"Double-Sided Mode: {hd.DoubleSidedMode switch { 1 => "Enabled", 2 => "Flipped Normals", 3 => "Mirrored Normals", _ => "Disabled" }}";
		yield return $"Alpha Clipping: {hd.AlphaTest}";
		if (hd.Tessellation)
		{
			yield return $"Tessellation: on, mode {(hd.TessellationMode == 1 ? "Phong" : "None")}";
		}
		if (settings.Kind == GraphTargetKind.HighDefinitionLit)
		{
			yield return $"Receive Decals: {hd.ReceiveDecals}";
			yield return $"Receive SSR: {hd.ReceiveSsr}";
			yield return $"Material Type: {hd.MaterialType switch { 1 => "Subsurface Scattering", 2 => "Anisotropy", 3 => "Iridescence", 4 => "Specular Color", 5 => "Translucent", _ => "Standard" }}";
		}
	}
}
