using AssetRipper.ShaderDecompiler.DirectX;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Compares the stage declarations of a recompiled geometry, hull or domain program with the original's.
/// </summary>
/// <remarks>
/// The stage declarations are what the attributes and parameters of these stages compile to: the input primitive, output
/// topology, maximum vertex count, instance count and streams of a geometry program, and the control point counts,
/// tessellator domain, partitioning, output primitive and maximum tessellation factor of hull and domain programs. They
/// change what the pipeline does without changing any signature, so the signatures alone do not show a wrong attribute.
/// The instance counts of fork and join phases are left out: they describe how the compiler split the patch constant
/// code, not what the program declares to the pipeline. Vertex and pixel programs have none of these declarations.
/// </remarks>
internal static class StageDeclarationComparer
{
	/// <summary>
	/// Whether both programs have the same stage declarations; a difference is added to <paramref name="mismatches"/>.
	/// </summary>
	public static bool Matches(ShdrProgram original, ShdrProgram recompiled, List<string> mismatches)
	{
		List<string> expected = Describe(original);
		List<string> actual = Describe(recompiled);
		bool matches = expected.SequenceEqual(actual, StringComparer.Ordinal);
		if (!matches)
		{
			mismatches.Add($"stage declarations: {string.Join(", ", expected)} vs {string.Join(", ", actual)}");
		}
		return matches;
	}

	/// <summary>
	/// The stage declarations of a program as sorted text, such as <c>dcl_maxout 3</c>.
	/// </summary>
	public static List<string> Describe(ShdrProgram program)
	{
		List<string> declarations = [];
		foreach (ShdrInstruction instruction in program.Instructions)
		{
			if (instruction.Declaration is not { } declaration)
			{
				continue;
			}
			string? value = instruction.Opcode switch
			{
				Opcode.dcl_inputprimitive => declaration.InputPrimitive.ToString(),
				Opcode.dcl_outputtopology => declaration.OutputTopology.ToString(),
				Opcode.dcl_maxout or Opcode.dcl_gsinstances or Opcode.dcl_input_control_point_count or Opcode.dcl_output_control_point_count
					=> declaration.Count.ToString(CultureInfo.InvariantCulture),
				Opcode.dcl_stream => (declaration.Operand?.GetIndex(0) ?? 0).ToString(CultureInfo.InvariantCulture),
				Opcode.dcl_tessellator_domain => declaration.TessellatorDomain.ToString(),
				Opcode.dcl_tessellator_paritioning => declaration.TessellatorPartitioning.ToString(),
				Opcode.dcl_tessellator_output_primitive => declaration.TessellatorOutputPrimitive.ToString(),
				Opcode.dcl_hs_max_tessfactor => declaration.MaxTessFactor.ToString("R", CultureInfo.InvariantCulture),
				_ => null,
			};
			if (value is not null)
			{
				declarations.Add($"{instruction.Opcode} {value}");
			}
		}
		declarations.Sort(StringComparer.Ordinal);
		return declarations;
	}
}
