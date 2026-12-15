using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Finds the passes of a generated shader by their LightMode tag or name.
/// </summary>
internal static class GraphPasses
{
	/// <summary>
	/// The LightMode tag of <paramref name="pass"/>, or an empty string.
	/// </summary>
	public static string GetLightMode(ISerializedPass pass)
	{
		foreach ((Utf8String key, Utf8String value) in pass.State.Tags.Tags)
		{
			if (string.Equals(key.String, "LightMode", StringComparison.OrdinalIgnoreCase))
			{
				return value.String;
			}
		}
		return string.Empty;
	}

	/// <summary>
	/// The ordinary passes of the first sub-shader.
	/// </summary>
	public static IEnumerable<ISerializedPass> GetPasses(ISerializedShader shader)
	{
		if (shader.SubShaders.Count == 0)
		{
			yield break;
		}
		ISerializedSubShader subShader = shader.SubShaders[0];
		foreach (ISerializedPass pass in subShader.Passes)
		{
			if (pass.GetType_() == SerializedPassType.Pass)
			{
				yield return pass;
			}
		}
	}

	/// <summary>
	/// The first pass whose LightMode is one of <paramref name="lightModes"/> (case insensitive) or whose name is one of <paramref name="names"/>.
	/// </summary>
	public static ISerializedPass? Find(ISerializedShader shader, string[] lightModes, string[] names)
	{
		foreach (ISerializedPass pass in GetPasses(shader))
		{
			string lightMode = GetLightMode(pass);
			if (lightModes.Any(l => string.Equals(l, lightMode, StringComparison.OrdinalIgnoreCase))
				|| names.Any(n => string.Equals(n, pass.State.Name.String, StringComparison.OrdinalIgnoreCase)))
			{
				return pass;
			}
		}
		return null;
	}

	/// <summary>
	/// The forward pass of a Universal graph.
	/// </summary>
	public static ISerializedPass? FindForward(ISerializedShader shader)
	{
		return Find(shader, ["UniversalForward", "UniversalForwardOnly", "SRPDefaultUnlit"], ["Universal Forward", "Pass"]);
	}
}
