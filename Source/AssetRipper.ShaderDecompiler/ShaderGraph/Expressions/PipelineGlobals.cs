using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// The Universal Render Pipeline values that every pass of a Universal graph declares (through <c>Core.hlsl</c>,
/// <c>Input.hlsl</c> and <c>UnityInput.hlsl</c>) and that a graph reads without a material property: the main light, the
/// camera and screen parameters, the ambient light and the transform matrices.
/// </summary>
/// <remarks>
/// <para>
/// A graph reads them through Custom Function nodes (the usual way to light an Unlit graph by hand) or through nodes whose code
/// reads them, so a recovered value that reads them is written as Custom Function code that reads them by name. Matrices are
/// read through Unity's <c>UNITY_MATRIX_*</c> macros, which follow instancing and Entities Graphics.
/// </para>
/// <para>
/// Shader Graph's node previews are compiled without the pipeline's includes. The values the preview does not declare get a
/// stand-in there (a white main light from the direction Shader Graph's own Main Light Direction node previews, for example),
/// inside <c>#if SHADERGRAPH_PREVIEW</c> as that node does, so the previews compile; the real passes read the pipeline's values.
/// </para>
/// <para>
/// A Universal Lit target reads the same values for its own lighting, so they are only taken for graph inputs where the target
/// does not light the surface (Unlit) and in vertex blocks.
/// </para>
/// </remarks>
internal static class PipelineGlobals
{
	/// <summary>
	/// How one value is read.
	/// </summary>
	/// <param name="Code">The HLSL that reads it.</param>
	/// <param name="IsMatrix">Whether it is a 4x4 matrix, whose components are <c>row * 4 + column</c>.</param>
	/// <param name="PreviewStandIn">The value Shader Graph's preview uses because it does not declare the name, or null when the
	/// preview declares it.</param>
	private sealed record class Global(string Code, bool IsMatrix, string? PreviewStandIn);

	private static readonly Dictionary<string, Global> Globals = new(StringComparer.Ordinal)
	{
		// The main light: _MainLightPosition.xyz points towards a directional light, unity_LightData.z is its culling factor.
		["_MainLightPosition"] = new("_MainLightPosition", false, "float4(0.5, 0.5, 0.0, 0.0)"),
		["_MainLightColor"] = new("_MainLightColor", false, "float4(1.0, 1.0, 1.0, 1.0)"),
		["unity_LightData"] = new("unity_LightData", false, "float4(1.0, 1.0, 1.0, 1.0)"),

		// The camera and the screen.
		["_ProjectionParams"] = new("_ProjectionParams", false, null),
		["_ScreenParams"] = new("_ScreenParams", false, null),
		["_ScaledScreenParams"] = new("_ScaledScreenParams", false, "_ScreenParams"),
		["_ZBufferParams"] = new("_ZBufferParams", false, null),
		["unity_OrthoParams"] = new("unity_OrthoParams", false, null),
		["_RTHandleScale"] = new("_RTHandleScale", false, "float4(1.0, 1.0, 1.0, 1.0)"),

		// The ambient light (the Ambient and Baked GI nodes).
		["unity_AmbientSky"] = new("unity_AmbientSky", false, null),
		["unity_AmbientEquator"] = new("unity_AmbientEquator", false, null),
		["unity_AmbientGround"] = new("unity_AmbientGround", false, null),
		["unity_SHAr"] = new("unity_SHAr", false, null),
		["unity_SHAg"] = new("unity_SHAg", false, null),
		["unity_SHAb"] = new("unity_SHAb", false, null),
		["unity_SHBr"] = new("unity_SHBr", false, null),
		["unity_SHBg"] = new("unity_SHBg", false, null),
		["unity_SHBb"] = new("unity_SHBb", false, null),
		["unity_SHC"] = new("unity_SHC", false, null),

		// The object and the transforms (the Object, Transform and Transformation Matrix nodes).
		["unity_WorldTransformParams"] = new("unity_WorldTransformParams", false, null),
		["unity_ObjectToWorld"] = new("UNITY_MATRIX_M", true, null),
		["unity_WorldToObject"] = new("UNITY_MATRIX_I_M", true, null),
		["unity_MatrixV"] = new("UNITY_MATRIX_V", true, null),
		["unity_MatrixInvV"] = new("UNITY_MATRIX_I_V", true, null),
		["unity_MatrixVP"] = new("UNITY_MATRIX_VP", true, null),
		["unity_MatrixInvVP"] = new("UNITY_MATRIX_I_VP", true, null),
		["glstate_matrix_projection"] = new("UNITY_MATRIX_P", true, null),
		["unity_MatrixInvP"] = new("UNITY_MATRIX_I_P", true, null),
	};

	/// <summary>
	/// Whether <paramref name="name"/> is a pipeline value a Custom Function can read by name.
	/// </summary>
	public static bool IsKnown(string name)
	{
		return Globals.ContainsKey(name);
	}

	/// <summary>
	/// Whether <paramref name="name"/> is one of the main light values, which only a graph that lights itself reads.
	/// </summary>
	public static bool IsMainLight(string name)
	{
		return name is "_MainLightPosition" or "_MainLightColor" or "unity_LightData";
	}

	/// <summary>
	/// The HLSL that reads <paramref name="components"/> of the pipeline value <paramref name="name"/>, such as
	/// <c>_MainLightColor.xyz</c> or <c>(UNITY_MATRIX_M)._m03_m13</c>.
	/// </summary>
	public static string Emit(string name, IReadOnlyList<int> components)
	{
		Global global = Globals[name];
		if (!global.IsMatrix)
		{
			return $"{global.Code}.{string.Concat(components.Select(c => "xyzw"[c & 3]))}";
		}
		StringBuilder swizzle = new();
		foreach (int component in components)
		{
			swizzle.Append("_m").Append((component / 4).ToString(CultureInfo.InvariantCulture)).Append((component % 4).ToString(CultureInfo.InvariantCulture));
		}
		return $"({global.Code}).{swizzle}";
	}

	/// <summary>
	/// The lines that declare stand-ins for the values among <paramref name="names"/> that Shader Graph's preview does not
	/// declare, wrapped in <c>#if SHADERGRAPH_PREVIEW</c>; empty when none of them needs one.
	/// </summary>
	public static List<string> GetPreviewStandIns(IEnumerable<string> names)
	{
		List<string> lines = [];
		foreach (string name in names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
		{
			if (Globals.TryGetValue(name, out Global? global) && global.PreviewStandIn is { } standIn)
			{
				lines.Add($"float4 {name} = {standIn};");
			}
		}
		if (lines.Count == 0)
		{
			return lines;
		}
		return
		[
			"#if SHADERGRAPH_PREVIEW",
			"// Shader Graph's previews do not declare these pipeline values; the shader itself reads the real ones.",
			.. lines,
			"#endif",
		];
	}
}
