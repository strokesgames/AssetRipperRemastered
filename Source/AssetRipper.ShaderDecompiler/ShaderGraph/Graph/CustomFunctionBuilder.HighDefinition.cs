using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

internal sealed partial class CustomFunctionBuilder
{
	/// <summary>
	/// The object matrices a High Definition graph's code reads, by member name, with the local that holds each.
	/// </summary>
	/// <remarks>
	/// HDRP's <c>UNITY_MATRIX_M</c> and <c>UNITY_MATRIX_I_M</c> are relative to the camera, unlike the members the compiled code
	/// reads, so the code reads HDRP's <c>GetRawUnityObjectToWorld()</c> and <c>GetRawUnityWorldToObject()</c>, which return the
	/// members themselves. Shader Graph's previews do not declare those functions and are not relative to the camera, so they
	/// read the usual matrices.
	/// </remarks>
	private static readonly Dictionary<string, (string Local, string Function, string Preview)> HighDefinitionMatrices = new(StringComparer.Ordinal)
	{
		["unity_ObjectToWorld"] = ("rawObjectToWorld", "GetRawUnityObjectToWorld()", "UNITY_MATRIX_M"),
		["unity_WorldToObject"] = ("rawWorldToObject", "GetRawUnityWorldToObject()", "UNITY_MATRIX_I_M"),
	};

	private readonly HashSet<string> highDefinitionMatricesRead = new(StringComparer.Ordinal);

	/// <summary>
	/// Whether the code may read the pipeline value <paramref name="name"/> by name.
	/// </summary>
	/// <remarks>
	/// Universal graphs read the values of <see cref="PipelineGlobals"/>. HDRP has no main light values and relative matrices,
	/// so High Definition graphs read only the object matrices, through <see cref="HighDefinitionMatrices"/>.
	/// </remarks>
	private bool ReadsPipelineGlobal(string name)
	{
		return document.Target.HighDefinition is null ? PipelineGlobals.IsKnown(name) : HighDefinitionMatrices.ContainsKey(name);
	}

	private string EmitPipelineGlobal(string name, int[] components)
	{
		if (document.Target.HighDefinition is null)
		{
			pipelineGlobals.Add(name);
			return PipelineGlobals.Emit(name, components);
		}
		highDefinitionMatricesRead.Add(name);
		StringBuilder swizzle = new();
		foreach (int component in components)
		{
			swizzle.Append("_m").Append((component / 4).ToString(CultureInfo.InvariantCulture)).Append((component % 4).ToString(CultureInfo.InvariantCulture));
		}
		return $"{HighDefinitionMatrices[name].Local}.{swizzle}";
	}

	/// <summary>
	/// The lines that declare the object matrices the code reads, for the shader and for Shader Graph's previews.
	/// </summary>
	private IEnumerable<string> GetHighDefinitionMatrixDeclarations()
	{
		if (highDefinitionMatricesRead.Count == 0)
		{
			yield break;
		}
		string[] names = [.. highDefinitionMatricesRead.Order(StringComparer.Ordinal)];
		yield return "#if SHADERGRAPH_PREVIEW";
		foreach (string name in names)
		{
			yield return $"float4x4 {HighDefinitionMatrices[name].Local} = {HighDefinitionMatrices[name].Preview};";
		}
		yield return "#else";
		foreach (string name in names)
		{
			yield return $"float4x4 {HighDefinitionMatrices[name].Local} = {HighDefinitionMatrices[name].Function};";
		}
		yield return "#endif";
	}
}
