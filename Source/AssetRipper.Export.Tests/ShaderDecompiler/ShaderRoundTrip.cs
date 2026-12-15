using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Compiles a vertex and fragment shader with d3dcompiler_47, decompiles both programs, compiles the decompiled source
/// again and compares the result with the original programs.
/// </summary>
/// <remarks>
/// Unity's parameter metadata is rebuilt from the reflection data of the original programs, so names and layouts behave as
/// they do for shaders from a build. The compiler only exists on Windows, so the tests that use this skip elsewhere.
/// </remarks>
internal static class ShaderRoundTrip
{
	public const string Requirement = "Needs d3dcompiler_47.dll, which only exists on Windows.";

	/// <summary>
	/// The result of a round trip.
	/// </summary>
	/// <param name="Hlsl">The decompiled source.</param>
	/// <param name="Vertex">The comparison of the recompiled vertex program with the original.</param>
	/// <param name="Fragment">The comparison of the recompiled fragment program with the original.</param>
	public sealed record class Result(string Hlsl, ProgramMatch Vertex, ProgramMatch Fragment);

	/// <summary>
	/// Runs the round trip for a source with the entry points <c>vert</c> and <c>frag</c>.
	/// </summary>
	/// <param name="source">The HLSL source.</param>
	/// <param name="profileSuffix">The shader model of the profiles, such as 5_0.</param>
	/// <param name="adjustParameters">Changes the rebuilt metadata of both programs, to model what Unity does not record.</param>
	public static Result Run(string source, string profileSuffix = "5_0", Action<ShaderParameters>? adjustParameters = null)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, Requirement);
		DxbcContainer vertex = Compile(source, "vert", $"vs_{profileSuffix}");
		DxbcContainer fragment = Compile(source, "frag", $"ps_{profileSuffix}");
		ShaderParameters vertexParameters = CreateParameters(vertex);
		ShaderParameters fragmentParameters = CreateParameters(fragment);
		adjustParameters?.Invoke(vertexParameters);
		adjustParameters?.Invoke(fragmentParameters);
		UShaderProgram vertexProgram = Convert(vertex, vertexParameters);
		UShaderProgram fragmentProgram = Convert(fragment, fragmentParameters);

		string hlsl = Write(vertexProgram, vertexParameters, fragmentProgram, fragmentParameters);
		DxbcContainer recompiledVertex = Compile(hlsl, "vert", $"vs_{profileSuffix}");
		DxbcContainer recompiledFragment = Compile(hlsl, "frag", $"ps_{profileSuffix}");
		return new Result(
			hlsl,
			ProgramComparer.Compare(vertex, recompiledVertex, vertexParameters),
			ProgramComparer.Compare(fragment, recompiledFragment, fragmentParameters));
	}

	/// <summary>
	/// Writes the declarations, structs and entry functions of one variant, as the pass writer does.
	/// </summary>
	public static string Write(UShaderProgram vertex, ShaderParameters vertexParameters, UShaderProgram fragment, ShaderParameters fragmentParameters)
	{
		HlslDeclarationBuilder declarations = new([[new HlslDeclarationBuilder.Stage(vertex, vertexParameters), new HlslDeclarationBuilder.Stage(fragment, fragmentParameters)]]);
		declarations.Build(0);
		StringBuilder builder = new();
		builder.Append(declarations.GlobalDeclarations);
		builder.Append(declarations.VariantDeclarations[0]);
		new HlslVariantWriter(vertex, fragment).Write(builder, 0);
		return builder.ToString();
	}

	/// <summary>
	/// Writes the declarations and the fragment function of a variant without a vertex program.
	/// </summary>
	public static string WriteFragment(UShaderProgram fragment, ShaderParameters parameters)
	{
		HlslDeclarationBuilder declarations = new([[new HlslDeclarationBuilder.Stage(fragment, parameters)]]);
		declarations.Build(0);
		StringBuilder builder = new();
		builder.Append(declarations.GlobalDeclarations);
		builder.Append(declarations.VariantDeclarations[0]);
		new HlslVariantWriter(null, fragment).Write(builder, 0);
		return builder.ToString();
	}

	/// <summary>
	/// The values a program that the compiler folded to constants writes to output register 0, by component, or NaN for a
	/// component no move from an immediate writes.
	/// </summary>
	public static float[] GetConstantOutput(DxbcContainer container)
	{
		float[] values = [float.NaN, float.NaN, float.NaN, float.NaN];
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			if (instruction.Opcode != Opcode.mov || instruction.Operands[0].Type != Operand.Output || instruction.Operands[1].Type != Operand.Immediate32)
			{
				continue;
			}
			uint[] bits = instruction.Operands[1].ImmediateBits;
			foreach (int component in instruction.Operands[0].Swizzle)
			{
				values[component] = BitConverter.UInt32BitsToSingle(bits[bits.Length == 1 ? 0 : component]);
			}
		}
		return values;
	}

	/// <summary>
	/// Compiles one entry point and parses the container.
	/// </summary>
	public static DxbcContainer Compile(string source, string entryPoint, string profile)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, Requirement);
		D3DCompileResult result = D3DShaderCompiler.Compile(source, entryPoint, profile, []);
		if (!result.Success)
		{
			throw new InvalidOperationException($"{result.Messages}\n{source}");
		}
		return DxbcContainer.Parse(result.Bytecode);
	}

	/// <summary>
	/// Converts a program to USIL and names it from the parameters.
	/// </summary>
	public static UShaderProgram Convert(DxbcContainer container, ShaderParameters parameters)
	{
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		UsilOptimizerApplier.Apply(converter.Shader, parameters);
		return converter.Shader;
	}

	/// <summary>
	/// Builds the parameters Unity would record for a program from its reflection data.
	/// </summary>
	public static ShaderParameters CreateParameters(DxbcContainer container)
	{
		ShaderParameters parameters = new();
		DxbcResourceDefinitions? resources = container.ResourceDefinitions;
		if (resources is null)
		{
			return parameters;
		}
		foreach (DxbcConstantBufferDescription buffer in resources.ConstantBuffers)
		{
			// Structured buffers are described as constant buffers of type 3 (resource bind info); Unity does not list them.
			if (buffer.Type != 0)
			{
				continue;
			}
			List<ConstantBufferParameter> members = [];
			foreach (DxbcConstantBufferVariable variable in buffer.Variables)
			{
				// Unity only records the members a program uses.
				if ((variable.Flags & 2) == 0)
				{
					continue;
				}
				ShaderParamType type = variable.Type.Type switch
				{
					1 => ShaderParamType.Bool,
					2 => ShaderParamType.Int,
					19 => ShaderParamType.UInt,
					_ => ShaderParamType.Float,
				};
				bool isMatrix = variable.Type.Class is 2 or 3;
				members.Add(new ConstantBufferParameter(variable.Name, type, variable.Type.Rows, variable.Type.Columns, isMatrix, variable.Type.Elements, variable.StartOffset));
			}
			parameters.ConstantBuffers.Add(new ConstantBuffer(buffer.Name, buffer.Size, false, members, []));
		}
		foreach (DxbcResourceBinding binding in resources.Bindings)
		{
			switch (binding.InputType)
			{
				case 0:
					parameters.ConstantBufferBindings.Add(new BufferBinding(binding.Name, binding.BindPoint, 0));
					break;
				case 2 when binding.Dimension != 1:
					{
						DxbcResourceBinding? sampler = resources.Bindings.FirstOrDefault(b => b.InputType == 3 && b.Name == $"sampler{binding.Name}");
						int dimension = binding.Dimension switch
						{
							5 or 7 => 5,
							8 => 3,
							9 => 4,
							10 => 6,
							_ => 2,
						};
						parameters.Textures.Add(new TextureParameter(binding.Name, binding.BindPoint, sampler?.BindPoint ?? -1, binding.Dimension is 6 or 7, dimension));
					}
					break;
				case 2:
				case 5:
				case 7:
					parameters.Buffers.Add(new BufferBinding(binding.Name, binding.BindPoint, 0));
					break;
				case 4:
				case 6:
				case 8:
				case 9:
				case 10:
				case 11:
					parameters.Uavs.Add(new UavParameter(binding.Name, binding.BindPoint, binding.BindPoint));
					break;
				case 3 when !resources.Bindings.Any(b => b.InputType == 2 && $"sampler{b.Name}" == binding.Name):
					// Unity stores an inline sampler as its state; find the state whose name is this one.
					for (uint state = 0; state < 512; state++)
					{
						if (string.Equals(InlineSamplerNames.GetName(state), binding.Name, StringComparison.OrdinalIgnoreCase))
						{
							parameters.Samplers.Add(new SamplerParameter(state, binding.BindPoint));
							break;
						}
					}
					break;
			}
		}
		return parameters;
	}
}
