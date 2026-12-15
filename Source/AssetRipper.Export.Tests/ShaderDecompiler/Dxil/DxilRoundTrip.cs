using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Compiles HLSL to DXIL with <see cref="DxcCompiler"/>, decompiles it and writes the result, so that DXIL operations can
/// be tested on the programs DXC really emits.
/// </summary>
internal static class DxilRoundTrip
{
	/// <summary>
	/// Compiles <paramref name="source"/> with DXC, skipping the test when no compiler is available.
	/// </summary>
	public static byte[] CompileDxil(string source, string entryPoint, string profile)
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		DxcCompiler.Result result = DxcCompiler.Compile(source, entryPoint, profile);
		if (!result.Success)
		{
			throw new InvalidOperationException($"DXC failed to compile the test source:\n{result.Messages}\n{source}");
		}
		return result.Program;
	}

	/// <summary>
	/// Converts a DXIL container to USIL and runs the USIL passes.
	/// </summary>
	public static UShaderProgram Decompile(byte[] container)
	{
		return DxilProgramConverter.Convert(container, new ShaderParameters()).Program;
	}

	/// <summary>
	/// Writes the declarations and entry function of a fragment program without a vertex program.
	/// </summary>
	public static string WriteFragment(UShaderProgram fragment)
	{
		return Write(null, fragment);
	}

	/// <summary>
	/// Writes the declarations and entry functions of a variant.
	/// </summary>
	public static string Write(UShaderProgram? vertex, UShaderProgram? fragment)
	{
		ShaderParameters parameters = new();
		List<HlslDeclarationBuilder.Stage> stages = [];
		if (vertex is not null)
		{
			stages.Add(new HlslDeclarationBuilder.Stage(vertex, parameters));
		}
		if (fragment is not null)
		{
			stages.Add(new HlslDeclarationBuilder.Stage(fragment, parameters));
		}
		HlslDeclarationBuilder declarations = new([stages]);
		declarations.Build(0);
		StringBuilder builder = new();
		builder.Append(declarations.GlobalDeclarations);
		builder.Append(declarations.VariantDeclarations[0]);
		new HlslVariantWriter(vertex, fragment).Write(builder, 0);
		return builder.ToString();
	}

	/// <summary>
	/// Asserts that the fragment function of <paramref name="hlsl"/> compiles with FXC for ps_5_0; skips without FXC.
	/// </summary>
	public static async Task AssertCompilesWithFxc(string hlsl)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		D3DCompileResult result = D3DShaderCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0", []);
		await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
	}

	/// <summary>
	/// Asserts that the fragment function of <paramref name="hlsl"/> compiles with DXC for ps_6_0; skips without DXC.
	/// </summary>
	public static async Task AssertCompilesWithDxc(string hlsl)
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		DxcCompiler.Result result = DxcCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_6_0");
		await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
	}

	/// <summary>
	/// Counts the <c>dx.op</c> calls of a DXIL container by operation.
	/// </summary>
	public static Dictionary<DxilOpCode, int> CountOperations(byte[] container)
	{
		LlvmModule module = LlvmModuleReader.Read(DxilContainer.Parse(container).Bitcode);
		Dictionary<DxilOpCode, int> counts = [];
		foreach (LlvmFunction function in module.Functions)
		{
			foreach (LlvmBasicBlock block in function.Blocks)
			{
				foreach (LlvmInstruction instruction in block.Instructions)
				{
					if (instruction.Callee is { } callee && callee.Name.StartsWith("dx.op.", StringComparison.Ordinal)
						&& instruction.Arguments.Length > 0 && instruction.Arguments[0] is LlvmConstant { Kind: LlvmConstantKind.Integer } opcode)
					{
						DxilOpCode key = (DxilOpCode)opcode.IntegerValue;
						counts[key] = counts.GetValueOrDefault(key) + 1;
					}
				}
			}
		}
		return counts;
	}
}
