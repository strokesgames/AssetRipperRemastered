using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Translates MSL snippets the way the Metal pass writer does, for tests.
/// </summary>
internal static class MetalTranslation
{
	/// <summary>
	/// The header Unity puts before the MSL source, with no other fields.
	/// </summary>
	public const string Header = "#include <metal_stdlib>\n#include <metal_texture>\nusing namespace metal;\n";

	/// <summary>
	/// Translates the entry function of one stage.
	/// </summary>
	/// <param name="source">The MSL source.</param>
	/// <param name="stage">The stage of the entry function.</param>
	/// <param name="parameters">Unity's parameters of the program, or null.</param>
	/// <param name="normalMaps">The textures whose samples are converted for a mobile program, or null for none.</param>
	public static MetalStageTranslation Translate(string source, ShaderType stage, ShaderParameters? parameters = null, IReadOnlyCollection<string>? normalMaps = null)
	{
		MslProgram program = MslParser.Parse(source);
		return stage == ShaderType.Vertex
			? MslStageTranslator.Translate(program, "xlatMtlMain", stage, MetalVariantWriter.VertexInputName, MetalVariantWriter.VertexOutputName, parameters, normalMaps)
			: MslStageTranslator.Translate(program, "xlatMtlMain", stage, MetalVariantWriter.FragmentInputName, MetalVariantWriter.FragmentOutputName, parameters, normalMaps);
	}

	/// <summary>
	/// Combines translated stages into one HLSL source with the entry points <c>vert</c> and <c>frag</c>.
	/// </summary>
	public static string Write(MetalStageTranslation? vertex, MetalStageTranslation? fragment)
	{
		MetalVariantWriter writer = new(vertex, fragment);
		StringBuilder builder = new();
		foreach (MetalDeclaration declaration in writer.Declarations)
		{
			foreach (string line in declaration.Lines)
			{
				builder.Append(line).Append('\n');
			}
		}
		foreach (string line in writer.Code)
		{
			builder.Append(line).Append('\n');
		}
		return builder.ToString();
	}

	/// <summary>
	/// Translates one stage and writes it alone.
	/// </summary>
	public static string WriteStage(string source, ShaderType stage)
	{
		MetalStageTranslation translation = Translate(source, stage);
		return stage == ShaderType.Vertex ? Write(translation, null) : Write(null, translation);
	}

	/// <summary>
	/// Builds Unity's Metal program data: the header with the entry point name, then the source.
	/// </summary>
	public static byte[] CreateProgramData(string entryPoint, string source)
	{
		List<byte> data = [];
		data.AddRange(BitConverter.GetBytes(UnityMetalProgram.Magic));
		data.AddRange(BitConverter.GetBytes(48));
		while (data.Count < 48)
		{
			data.Add(0);
		}
		data.AddRange(Encoding.UTF8.GetBytes(entryPoint));
		data.Add(0);
		data.AddRange(Encoding.UTF8.GetBytes(source));
		data.Add(0);
		return [.. data];
	}
}
