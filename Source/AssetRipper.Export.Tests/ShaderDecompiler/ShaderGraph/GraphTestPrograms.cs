using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Compiles small HLSL programs and evaluates them the way the Shader Graph reconstruction does.
/// </summary>
/// <remarks>
/// Fragment inputs are given meaning by their semantic instead of through a vertex program: TEXCOORDn is UVn unless
/// <c>semantics</c> maps it to another graph input.
/// </remarks>
internal static class GraphTestPrograms
{
	/// <summary>
	/// Compiles <paramref name="source"/> and evaluates entry point <paramref name="entryPoint"/>.
	/// </summary>
	/// <param name="source">The HLSL.</param>
	/// <param name="entryPoint">The entry point.</param>
	/// <param name="profile">The profile, such as ps_5_0.</param>
	/// <param name="factory">The factory.</param>
	/// <param name="semantics">Graph inputs by semantic, such as TEXCOORD1 to NormalWS; a fourth component maps to TangentSign.</param>
	public static ProgramEvaluation Evaluate(string source, string entryPoint, string profile, SgExpressionFactory factory, Dictionary<string, string>? semantics = null)
	{
		DxbcContainer container = ShaderRoundTrip.Compile(source, entryPoint, profile);
		ShaderParameters parameters = ShaderRoundTrip.CreateParameters(container);
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		new UsilResourceMetadder().Run(converter.Shader, parameters);
		UShaderProgram program = converter.Shader;
		// Members of UnityPerMaterial become properties by themselves; nothing else is a property here.
		HashSet<string> properties = new(StringComparer.Ordinal);
		bool vertex = profile.StartsWith("vs", StringComparison.Ordinal);
		return ProgramInterpreter.Evaluate(program, parameters, factory, (register, lane) => ReadInput(program, register, lane, factory, vertex, semantics), properties);
	}

	private static SgExpression ReadInput(UShaderProgram program, int register, int lane, SgExpressionFactory factory, bool vertex, Dictionary<string, string>? semantics)
	{
		UsilInputOutput input = program.Inputs.First(i => i.Register == register && (i.Mask & (1 << lane)) != 0);
		int component = lane - input.FirstComponent;
		string attribute = InterpolatorClassifier.GetAttributeName(input.SemanticName, input.SemanticIndex);
		if (vertex)
		{
			return factory.Source(new SgSource(SgSourceKind.Attribute, attribute, component));
		}
		if (semantics is not null && semantics.TryGetValue(attribute, out string? name))
		{
			return factory.Source(component == 3 && name == SgSource.TangentWorld
				? new SgSource(SgSourceKind.Semantic, SgSource.TangentSign, 0)
				: new SgSource(SgSourceKind.Semantic, name, component));
		}
		return factory.Source(InterpolatorClassifier.FromAttribute(new SgSource(SgSourceKind.Attribute, attribute, component)));
	}

	/// <summary>
	/// The lanes of output register 0 (SV_Target).
	/// </summary>
	public static SgExpression[] Target(ProgramEvaluation evaluation)
	{
		return [.. evaluation.GetOutput("SV_Target", 0)!.Select(l => l!)];
	}

	/// <summary>
	/// A program with only an SV_Target output, for evaluations built by hand.
	/// </summary>
	public static ProgramEvaluation Synthetic(SgExpression[] target)
	{
		UShaderProgram program = new();
		program.Outputs.Add(new UsilInputOutput("float4", "target", "SV_Target", 0, 0xF, true, UsilValueKind.Float, "SV_Target", 0, 0));
		ProgramEvaluation evaluation = new(program);
		evaluation.Outputs[0] = [.. target];
		return evaluation;
	}
}
