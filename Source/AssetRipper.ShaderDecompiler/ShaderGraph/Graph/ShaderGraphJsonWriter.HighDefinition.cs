using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using System.Text.Json;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

internal sealed partial class ShaderGraphJsonWriter
{
	/// <summary>
	/// The version of HDRP's graph data that HDRP 14 (Unity 2022.3) writes; HDRP 17 migrates it to its own when it opens the graph.
	/// </summary>
	private const int HighDefinitionDataVersion = 1;

	/// <summary>
	/// Writes the High Definition target, its sub-target and the data objects that hold its settings.
	/// </summary>
	/// <remarks>
	/// The layout follows the graphs HDRP 14 writes: an <c>HDTarget</c> whose <c>m_Datas</c> reference one <c>SystemData</c>, one
	/// <c>BuiltinData</c>, for Lit one <c>LightingData</c>, and the sub-target's <c>HDLitData</c> or <c>HDUnlitData</c>. HDRP 17
	/// reads the same objects; the fields it added keep their defaults, and fields it removed are ignored. The data objects get
	/// their ids after every other object of the graph, so Universal graphs keep their ids.
	/// </remarks>
	private void WriteHighDefinitionTarget(string targetId, string subTargetId)
	{
		GraphTargetSettings target = document.Target;
		HighDefinitionTargetSettings hd = target.HighDefinition!;
		bool lit = target.Kind == GraphTargetKind.HighDefinitionLit;
		string systemId = NextId();
		string builtinId = NextId();
		string lightingId = lit ? NextId() : string.Empty;
		string subTargetDataId = NextId();
		List<string> dataIds = [systemId, builtinId];
		if (lit)
		{
			dataIds.Add(lightingId);
		}
		dataIds.Add(subTargetDataId);

		objects.Add(Json(writer =>
		{
			writer.WriteNumber("m_SGVersion", 0);
			writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDTarget");
			writer.WriteString("m_ObjectId", targetId);
			writer.WriteStartObject("m_ActiveSubTarget");
			writer.WriteString("m_Id", subTargetId);
			writer.WriteEndObject();
			writer.WriteStartArray("m_Datas");
			foreach (string id in dataIds)
			{
				WriteReference(writer, id);
			}
			writer.WriteEndArray();
			writer.WriteString("m_CustomEditorGUI", string.Empty);
			writer.WriteBoolean("m_SupportVFX", false);
			writer.WriteBoolean("m_SupportComputeForVertexSetup", false);
			writer.WriteBoolean("m_SupportLineRendering", false);
		}));
		objects.Add(Json(writer =>
		{
			writer.WriteNumber("m_SGVersion", 0);
			writer.WriteString("m_Type", lit ? "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDLitSubTarget" : "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDUnlitSubTarget");
			writer.WriteString("m_ObjectId", subTargetId);
		}));
		objects.Add(Json(writer => WriteSystemData(writer, systemId, hd)));
		objects.Add(Json(writer => WriteBuiltinData(writer, builtinId, hd)));
		if (lit)
		{
			objects.Add(Json(writer =>
			{
				writer.WriteNumber("m_SGVersion", 0);
				writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.LightingData");
				writer.WriteString("m_ObjectId", lightingId);
				writer.WriteNumber("m_NormalDropOffSpace", target.NormalDropOffSpace);
				writer.WriteBoolean("m_BlendPreserveSpecular", hd.BlendPreserveSpecular);
				writer.WriteBoolean("m_ReceiveDecals", hd.ReceiveDecals);
				writer.WriteBoolean("m_ReceiveSSR", hd.ReceiveSsr);
				writer.WriteBoolean("m_ReceiveSSRTransparent", hd.ReceiveSsrTransparent);
				writer.WriteBoolean("m_SpecularAA", false);
				writer.WriteNumber("m_SpecularOcclusionMode", hd.SpecularOcclusionMode);
				writer.WriteBoolean("m_OverrideBakedGI", false);
			}));
			objects.Add(Json(writer =>
			{
				writer.WriteNumber("m_SGVersion", 0);
				writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDLitData");
				writer.WriteString("m_ObjectId", subTargetDataId);
				writer.WriteBoolean("m_RayTracing", hd.RayTracing);
				writer.WriteNumber("m_MaterialType", hd.MaterialType);
				writer.WriteNumber("m_RefractionModel", hd.RefractionModel);
				writer.WriteBoolean("m_SSSTransmission", true);
				writer.WriteBoolean("m_EnergyConservingSpecular", true);
				writer.WriteBoolean("m_ClearCoat", false);
			}));
		}
		else
		{
			objects.Add(Json(writer =>
			{
				writer.WriteNumber("m_SGVersion", 0);
				writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDUnlitData");
				writer.WriteString("m_ObjectId", subTargetDataId);
				writer.WriteBoolean("m_EnableShadowMatte", hd.ShadowMatte);
				writer.WriteBoolean("m_DistortionOnly", false);
			}));
		}
	}

	private void WriteSystemData(Utf8JsonWriter writer, string id, HighDefinitionTargetSettings hd)
	{
		writer.WriteNumber("m_SGVersion", 0);
		writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.SystemData");
		writer.WriteString("m_ObjectId", id);
		writer.WriteNumber("m_MaterialNeedsUpdateHash", 0);
		writer.WriteNumber("m_SurfaceType", hd.SurfaceType);
		writer.WriteNumber("m_RenderingPass", hd.RenderingPass);
		writer.WriteNumber("m_BlendMode", hd.BlendMode);
		writer.WriteNumber("m_ZTest", hd.ZTest);
		writer.WriteBoolean("m_ZWrite", hd.ZWrite);
		writer.WriteNumber("m_TransparentCullMode", hd.TransparentCullMode);
		writer.WriteNumber("m_OpaqueCullMode", hd.OpaqueCullMode);
		writer.WriteNumber("m_SortPriority", hd.SortPriority);
		writer.WriteBoolean("m_AlphaTest", hd.AlphaTest);
		writer.WriteBoolean("m_ExcludeFromTUAndAA", false);
		// HDRP keeps these three in SystemData only to migrate old graphs; BuiltinData holds the values it uses.
		writer.WriteBoolean("m_TransparentDepthPrepass", hd.TransparentDepthPrepass);
		writer.WriteBoolean("m_TransparentDepthPostpass", hd.TransparentDepthPostpass);
		writer.WriteBoolean("m_SupportLodCrossFade", hd.SupportLodCrossFade);
		writer.WriteNumber("m_DoubleSidedMode", hd.DoubleSidedMode);
		writer.WriteBoolean("m_DOTSInstancing", false);
		writer.WriteBoolean("m_CustomVelocity", false);
		writer.WriteBoolean("m_Tessellation", hd.Tessellation);
		writer.WriteNumber("m_TessellationMode", hd.TessellationMode);
		WriteNumber(writer, "m_TessellationFactorMinDistance", hd.TessellationFactorMinDistance);
		WriteNumber(writer, "m_TessellationFactorMaxDistance", hd.TessellationFactorMaxDistance);
		WriteNumber(writer, "m_TessellationFactorTriangleSize", hd.TessellationFactorTriangleSize);
		WriteNumber(writer, "m_TessellationShapeFactor", hd.TessellationShapeFactor);
		WriteNumber(writer, "m_TessellationBackFaceCullEpsilon", hd.TessellationBackFaceCullEpsilon);
		WriteNumber(writer, "m_TessellationMaxDisplacement", hd.TessellationMaxDisplacement);
		writer.WriteBoolean("m_DebugSymbols", false);
		writer.WriteNumber("m_Version", HighDefinitionDataVersion);
		writer.WriteNumber("inspectorFoldoutMask", 0);
	}

	private static void WriteBuiltinData(Utf8JsonWriter writer, string id, HighDefinitionTargetSettings hd)
	{
		writer.WriteNumber("m_SGVersion", 0);
		writer.WriteString("m_Type", "UnityEditor.Rendering.HighDefinition.ShaderGraph.BuiltinData");
		writer.WriteString("m_ObjectId", id);
		writer.WriteBoolean("m_Distortion", false);
		writer.WriteNumber("m_DistortionMode", 0);
		writer.WriteBoolean("m_DistortionDepthTest", true);
		writer.WriteBoolean("m_AddPrecomputedVelocity", hd.AddPrecomputedVelocity);
		writer.WriteBoolean("m_TransparentWritesMotionVec", hd.TransparentWritesMotionVectors);
		writer.WriteBoolean("m_TransparentPerPixelSorting", false);
		writer.WriteBoolean("m_DepthOffset", hd.DepthOffset);
		writer.WriteBoolean("m_ConservativeDepthOffset", hd.ConservativeDepthOffset);
		writer.WriteBoolean("m_TransparencyFog", hd.TransparencyFog);
		writer.WriteBoolean("m_AlphaTestShadow", hd.AlphaTestShadow);
		writer.WriteBoolean("m_BackThenFrontRendering", hd.BackThenFrontRendering);
		writer.WriteBoolean("m_TransparentDepthPrepass", hd.TransparentDepthPrepass);
		writer.WriteBoolean("m_TransparentDepthPostpass", hd.TransparentDepthPostpass);
		writer.WriteBoolean("m_SupportLodCrossFade", hd.SupportLodCrossFade);
	}
}
