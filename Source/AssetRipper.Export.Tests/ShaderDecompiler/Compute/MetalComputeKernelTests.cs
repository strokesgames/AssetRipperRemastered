using AssetRipper.Export.Tests.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles compute shaders whose kernels are Metal programs.
/// </summary>
internal class MetalComputeKernelTests
{
	private const string Kernel = MetalTranslation.Header + """
		struct _A_Type
		{
		    uint value[1];
		};
		struct _B_Type
		{
		    uint value[1];
		};
		struct _Out_Type
		{
		    uint value[1];
		};
		kernel void computeMain(
		    const device _A_Type *_A [[ buffer(2) ]],
		    const device _B_Type *_B [[ buffer(1) ]],
		    device _Out_Type *_Out [[ buffer(3) ]],
		    uint3 mtl_ThreadID [[ thread_position_in_grid ]])
		{
		    uint u_xlatu0;
		    while(true){
		        u_xlatu0 = _A[mtl_ThreadID.x].value[(0x0 >> 2) + 0];
		        if((u_xlatu0 >= _B[mtl_ThreadID.x].value[(0x0 >> 2) + 0])){
		            break;
		        }
		        _Out[mtl_ThreadID.x].value[(0x0 >> 2)] = u_xlatu0;
		    }
		    return;
		}
		""";

	[Test]
	public async Task MetalKernelsKeepTheRegistersUnitysMetalCompilerNumberedThemBy()
	{
		// Unity's Metal compiler binds a view at the slot of its u# register, and the read-only buffers after the views in the
		// order of their t# registers.
		byte[] code = [.. Encoding.UTF8.GetBytes(Kernel.ReplaceLineEndings("\n"))];
		ComputeTestShaders.Program program = new(code, [""], [], [("_Out", 3, -1)], Buffers: [("_A", 2), ("_B", 1)], ThreadGroupSize: [8, 1, 1]);
		IComputeShader shader = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Sums", ComputeRenderer.Metal, ("CSSum", [program], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSSum", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join("; ", result.Passes.SelectMany(p => p.Variants).SelectMany(v => v.Stages).SelectMany(s => s.Reasons)));
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Metal);
			await Assert.That(result.Text).Contains("StructuredBuffer<_B_Type> _B : register(t0);");
			await Assert.That(result.Text).Contains("StructuredBuffer<_A_Type> _A : register(t1);");
			await Assert.That(result.Text).Contains("RWStructuredBuffer<_Out_Type> _Out : register(u3);");
			await Assert.That(result.Text).Contains("[numthreads(8, 1, 1)]\nvoid CSSum(uint3 mtl_ThreadID : SV_DispatchThreadID)");
			await Assert.That(result.Text).Contains("[flatten] if (");
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.breakc)).Count().IsEqualTo(1);
		}
	}

	[Test]
	public async Task AMetalKernelWithoutSourceTextFallsBackWithTheReason()
	{
		ComputeTestShaders.Program program = new([0x4D, 0x54, 0x4C, 0x42, 1, 0, 2, 0], [""], [], []);
		IComputeShader shader = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Library", ComputeRenderer.Metal, ("CSMain", [program], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Passes.Single().Variants.Single().Stages.Single().Reasons.Single()).Contains("metallib");
		}
	}
}
