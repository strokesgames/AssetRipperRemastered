using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for the comparison of DXIL programs that the tester's DXC check uses, and for writing DXIL's multiply-add.
/// </summary>
internal class DxilProgramComparerTests
{
	private const string GeometrySource = """
		struct v2g { float4 position : SV_Position; };
		[maxvertexcount(MAXCOUNT)]
		void geom(triangle v2g input[3], inout TriangleStream<v2g> stream)
		{
			[unroll] for (int i = 0; i < 3; i++)
			{
				stream.Append(input[i]);
			}
		}
		""";

	private const string MatrixSource = """
		cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
		float4 vert(float4 position : POSITION) : SV_Position { return mul(unity_MatrixVP, position); }
		""";

	[Test]
	public async Task SameProgramMatchesItself()
	{
		byte[] program = DxilRoundTrip.CompileDxil(GeometrySource.Replace("MAXCOUNT", "3", StringComparison.Ordinal), "geom", "gs_6_0");

		ProgramMatch? match = DxilProgramComparer.Compare(program, program, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(match).IsNotNull();
			await Assert.That(match!.InterfaceMatches).IsTrue();
			await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0);
			await Assert.That(match.OriginalInstructionCount).IsGreaterThan(0);
			await Assert.That(DxilProgramComparer.GetProfile(program)).IsEqualTo("gs_6_0");
		}
	}

	[Test]
	public async Task DifferentMaximumVertexCountIsAStageDeclarationMismatch()
	{
		byte[] three = DxilRoundTrip.CompileDxil(GeometrySource.Replace("MAXCOUNT", "3", StringComparison.Ordinal), "geom", "gs_6_0");
		byte[] six = DxilRoundTrip.CompileDxil(GeometrySource.Replace("MAXCOUNT", "6", StringComparison.Ordinal), "geom", "gs_6_0");

		ProgramMatch? match = DxilProgramComparer.Compare(three, six, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(match).IsNotNull();
			await Assert.That(match!.StageDeclarationsMatch).IsFalse();
			await Assert.That(match.InterfaceMatches).IsFalse();
			await Assert.That(string.Join("; ", match.Mismatches)).Contains("maxvertexcount 3");
		}
	}

	[Test]
	public async Task DxbcProgramsAreNotCompared()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] dxbc = D3DShaderCompiler.Compile(MatrixSource, "vert", "vs_5_0", []).Bytecode;

		using (Assert.Multiple())
		{
			await Assert.That(DxilProgramComparer.IsDxil(dxbc)).IsFalse();
			await Assert.That(DxilProgramComparer.GetProfile(dxbc)).IsNull();
		}
	}

	[Test]
	public async Task MultiplyAddIsWrittenAsMadSoThatDxcKeepsIt()
	{
		// DXC compiles a * b + c to a multiply and an add; only mad compiles back to the original's FMad, which may be fused.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(MatrixSource, "vert", "vs_6_0");
		string hlsl = DxilRoundTrip.Write(DxilRoundTrip.Decompile(original), null);
		DxcCompiler.Result recompiled = DxcCompiler.Compile(hlsl, "vert", "vs_6_0");
		Dictionary<DxilOpCode, int> before = DxilRoundTrip.CountOperations(original);

		using (Assert.Multiple())
		{
			await Assert.That(before.GetValueOrDefault(DxilOpCode.FMad)).IsGreaterThan(0);
			await Assert.That(hlsl).Contains("mad(");
			await Assert.That(recompiled.Success).IsTrue().Because($"{recompiled.Messages}\n{hlsl}");
			await Assert.That(DxilRoundTrip.CountOperations(recompiled.Program).GetValueOrDefault(DxilOpCode.FMad)).IsEqualTo(before[DxilOpCode.FMad]);
			await Assert.That(D3DShaderCompiler.Compile(hlsl, "vert", "vs_5_0", []).Success).IsTrue();
		}
	}

	[Test]
	public async Task DoubleMultiplyAddIsWrittenAsMadToo()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil("""
			cbuffer UnityPerMaterial { float4 _Scale; float4 _Offset; };
			float4 vert(float4 position : POSITION) : SV_Position
			{
				double scaled = mad((double)position.x, (double)_Scale.x, (double)_Offset.x);
				return float4((float)scaled, position.yzw);
			}
			""", "vert", "vs_6_0");
		string hlsl = DxilRoundTrip.Write(DxilRoundTrip.Decompile(original), null);
		DxcCompiler.Result recompiled = DxcCompiler.Compile(hlsl, "vert", "vs_6_0");
		Dictionary<DxilOpCode, int> before = DxilRoundTrip.CountOperations(original);

		using (Assert.Multiple())
		{
			await Assert.That(before.GetValueOrDefault(DxilOpCode.FMad)).IsEqualTo(1);
			await Assert.That(hlsl).Contains("mad(asdouble(");
			await Assert.That(recompiled.Success).IsTrue().Because($"{recompiled.Messages}\n{hlsl}");
			await Assert.That(DxilRoundTrip.CountOperations(recompiled.Program).GetValueOrDefault(DxilOpCode.FMad)).IsEqualTo(1).Because(hlsl);
			await Assert.That(D3DShaderCompiler.Compile(hlsl, "vert", "vs_5_0", []).Success).IsTrue();
		}
	}
}
