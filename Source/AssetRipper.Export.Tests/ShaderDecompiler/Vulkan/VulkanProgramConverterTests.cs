using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Converts small Unity Vulkan programs to HLSL and compiles the result.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so the compile steps skip elsewhere.
/// </remarks>
internal class VulkanProgramConverterTests
{
	private static readonly (uint, VertexComponent)[] PositionAndTexcoord = [(0, VertexComponent.Attrib1), (4, VertexComponent.Attrib2)];

	[Test]
	public async Task UnlitProgramGetsUnityNamesAndCompiles()
	{
		(byte[] vertex, byte[] fragment) = VulkanTestPrograms.UnlitTextured();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, fragment), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, VulkanTestPrograms.UnlitParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float4x4 unity_ObjectToWorld;");
			await Assert.That(result.Hlsl).Contains("mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(v.positionOS.xyz, 1.0)))");
			await Assert.That(result.Hlsl).Contains("_MainTex_ST.xy");
			await Assert.That(result.Hlsl).Contains("_MainTex.Sample(sampler_MainTex, ");
			await Assert.That(result.Hlsl).Contains("* _Color");
			await Assert.That(result.Hlsl).Contains("float4 positionOS : POSITION;");
			await Assert.That(result.Hlsl).Contains("float2 uv0 : TEXCOORD;");
			await Assert.That(result.Vertex.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.VertexReport.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.VertexReport.Profile).IsEqualTo("vs_4_0");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ClipSpaceYFlipIsRemoved()
	{
		(byte[] vertex, byte[] fragment) = VulkanTestPrograms.UnlitTextured();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, fragment), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, VulkanTestPrograms.UnlitParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("-o.positionCS.y");
			await Assert.That(result.VertexReport.Reasons).IsEmpty().Because("the flip was found, so nothing is reported");
		}
	}

	[Test]
	public async Task VertexStageWithoutTheYFlipIsPartial()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), null), PositionAndTexcoord);
		StageReport report = new("Vertex", "SPIRV", 0);

		VulkanProgramConverter.Convert(data, new ShaderParameters(), VulkanTestPrograms.Unity6, ShaderType.Vertex, report);

		using (Assert.Multiple())
		{
			await Assert.That(report.Status).IsEqualTo(DecompilationStatus.Partial).Because("the position may be upside down");
			await Assert.That(report.Reasons).Contains(r => r.Contains("upside down", StringComparison.Ordinal));
		}
	}

	[Test]
	public async Task VertexStageBeforeAGeometryStageNeedsNoYFlip()
	{
		// The geometry stage hands the position to the rasterizer, so it flips Y, and it is not decompiled.
		byte[] vertex = VulkanTestPrograms.PassThroughVertex();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, null, geometry: vertex), PositionAndTexcoord);
		StageReport report = new("Vertex", "SPIRV", 0);

		VulkanProgramConverter.Convert(data, new ShaderParameters(), VulkanTestPrograms.Unity6, ShaderType.Vertex, report);

		using (Assert.Multiple())
		{
			await Assert.That(report.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(report.Reasons).IsEmpty();
		}
	}

	[Test]
	public async Task UnlitProgramCompilesLikeTheEquivalentHlsl()
	{
		// The same computation written by hand; FXC compiles equivalent code to the same instructions.
		const string Reference = """
			float4x4 unity_ObjectToWorld;
			float4x4 unity_MatrixVP;
			float4 _MainTex_ST;
			float4 _Color;
			Texture2D _MainTex;
			SamplerState sampler_MainTex;
			struct v2f { float4 position : SV_POSITION; float2 texcoord : TEXCOORD; };
			v2f vert(float4 vertex : POSITION, float2 texcoord : TEXCOORD)
			{
				v2f o;
				float4 world = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0));
				o.position = mul(unity_MatrixVP, world);
				o.texcoord = texcoord * _MainTex_ST.xy + _MainTex_ST.zw;
				return o;
			}
			float4 frag(float2 texcoord : TEXCOORD) : SV_Target { return _MainTex.Sample(sampler_MainTex, texcoord) * _Color; }
			""";
		(byte[] vertex, byte[] fragment) = VulkanTestPrograms.UnlitTextured();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, fragment), PositionAndTexcoord);
		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, VulkanTestPrograms.UnlitParameters());

		(DxbcContainer decompiledVertex, DxbcContainer decompiledFragment) = VulkanTestPrograms.Compile(result);
		DxbcContainer referenceVertex = ShaderRoundTrip.Compile(Reference, "vert", "vs_4_0");
		DxbcContainer referenceFragment = ShaderRoundTrip.Compile(Reference, "frag", "ps_4_0");
		ProgramMatch vertexMatch = ProgramComparer.Compare(referenceVertex, decompiledVertex, new ShaderParameters());
		ProgramMatch fragmentMatch = ProgramComparer.Compare(referenceFragment, decompiledFragment, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(vertexMatch.OpcodeDifferences).IsEmpty();
			await Assert.That(fragmentMatch.OpcodeDifferences).IsEmpty();
		}
	}

	[Test]
	public async Task StructuredControlFlowBecomesLoopsIfsAndSwitches()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), ControlFlowFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains("while (true) {");
			await Assert.That(result.Hlsl).Contains("break;");
			await Assert.That(result.Hlsl).Contains("} else {");
			await Assert.That(result.Hlsl).Contains("switch (");
			await Assert.That(result.Hlsl).Contains("case 1:");
			await Assert.That(result.Hlsl).Contains("default:");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FunctionCallsWithPointerParametersAreInlined()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), CallingFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains(" * 3.0");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ConstantArrayBecomesTheImmediateConstantBuffer()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), ConstantArrayFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const uint4 icb[3] =");
			await Assert.That(result.Hlsl).Contains("icb[");
			await Assert.That(result.Hlsl).DoesNotContain("xtmp");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task RowMajorMatrixIsReadByRows()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityPerDraw", 64, false, [new ConstantBufferParameter("unity_ObjectToWorld", ShaderParamType.Float, 4, 4, true, 0, 0)], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityPerDraw", VulkanTestPrograms.FragmentBinding(0, 0), 0));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), RowMajorFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains("cbuffer UnityPerDraw");
			await Assert.That(result.Hlsl).Contains("unity_ObjectToWorld._m00_m10_m20_m30 * i.uv.xxxx");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task UnsupportedInstructionsAreReportedAndMarked()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), PackFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions.Count).IsEqualTo(1);
			await Assert.That(result.Fragment.Program.UnsupportedInstructions[0]).StartsWith("OpGLSL.std.450.PackSnorm4x8");
			await Assert.That(result.Hlsl).Contains("ERROR: unsupported SPIR-V instruction");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task CombinedSamplerAfterASharedSamplerSamplesItsOwnTexture()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), SharedSamplerFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, VulkanBindingTests.SharedSamplerParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_MainTex.Sample(sampler_MainTex, ");
			await Assert.That(result.Hlsl).Contains("_DetailTex.Sample(sampler_MainTex, ");
			await Assert.That(result.Hlsl).Contains("_Mask.Sample(sampler_Mask, ");
			await Assert.That(result.Fragment.Program.Resources.Keys).IsEquivalentTo(new int[] { 0, 1, 2 });
			await Assert.That(result.Fragment.Program.Samplers.Keys).IsEquivalentTo(new int[] { 0, 1 });
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ContinueBlockThatBranchesToItselfFailsTheStage()
	{
		// Each branch to the continue target writes the continue block again; without a depth limit this one would recurse
		// until the stack overflows, which no handler can catch.
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), SelfContinuingLoopFragment()), PositionAndTexcoord);
		StageReport report = new("Fragment", "SPIRV", 0);

		await Assert.That(() => VulkanProgramConverter.Convert(data, new ShaderParameters(), VulkanTestPrograms.Unity6, ShaderType.Fragment, report))
			.Throws<SpirvException>().WithMessageContaining("nested too deeply", StringComparison.Ordinal);
	}

	[Test]
	public async Task DeeplyNestedConstantFailsTheStage()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), DeeplyNestedConstantFragment()), PositionAndTexcoord);
		StageReport report = new("Fragment", "SPIRV", 0);

		await Assert.That(() => VulkanProgramConverter.Convert(data, new ShaderParameters(), VulkanTestPrograms.Unity6, ShaderType.Fragment, report))
			.Throws<SpirvException>().WithMessageContaining("too deeply", StringComparison.Ordinal);
	}

	[Test]
	[Arguments(31, "Opaque")]
	[Arguments(5341, null)]
	public async Task VertexStageIsConvertedWhenTheFragmentModuleHasATypeTheReaderDoesNotModel(int opcode, string? name)
	{
		// Both modules are read for each stage, so a type only the fragment module declares must not fail the vertex stage.
		(byte[] vertex, _) = VulkanTestPrograms.UnlitTextured();
		byte[] fragment = UnmodeledTypeFragment((SpirvOp)opcode, name is null ? [] : SpirvBuilder.Text(name));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, fragment), PositionAndTexcoord);
		StageReport report = new("Vertex", "SPIRV", 0);

		VulkanProgramConverter.Convert(data, VulkanTestPrograms.UnlitParameters(), VulkanTestPrograms.Unity6, ShaderType.Vertex, report);

		await Assert.That(report.Status).IsEqualTo(DecompilationStatus.Ok);
	}

	[Test]
	public async Task NormalMapSamplesAreConvertedToTheRgbFormMobileProgramsRead()
	{
		// Android programs read normal maps as RGB (UNITY_NO_DXT5nm); a Windows editor stores them as DXT5nm or BC5.
		(byte[] vertex, byte[] fragment) = VulkanTestPrograms.UnlitTextured();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertex, fragment), PositionAndTexcoord);

		VulkanTestPrograms.Result converted = VulkanTestPrograms.Decompile(data, VulkanTestPrograms.UnlitParameters(), ["_MainTex"]);
		VulkanTestPrograms.Result plain = VulkanTestPrograms.Decompile(data, VulkanTestPrograms.UnlitParameters());

		using (Assert.Multiple())
		{
			await Assert.That(converted.Hlsl).Contains($"{NormalMapUnpacking.FunctionName}(_MainTex.Sample(sampler_MainTex, ");
			await Assert.That(converted.Hlsl.Split($"float4 {NormalMapUnpacking.FunctionName}(float4 packed)").Length).IsEqualTo(2).Because("the helper is declared once");
			await Assert.That(converted.FragmentReport.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(plain.Hlsl).DoesNotContain(NormalMapUnpacking.FunctionName);
		}
		VulkanTestPrograms.Compile(converted);
	}

	[Test]
	public async Task NormalMapHelperGivesTheSameNormalForEveryEncoding()
	{
		// The same normal (x 0.75, y 0.5) as DXT5nm (x in alpha, red 1), BC5 (x in red, alpha 1) and RGB (z in blue, alpha 1).
		string source = $$"""
			{{NormalMapUnpacking.Function}}
			float4 dxt5nm() : SV_Target { return {{NormalMapUnpacking.FunctionName}}(float4(1.0, 0.5, 1.0, 0.75)); }
			float4 bc5() : SV_Target { return {{NormalMapUnpacking.FunctionName}}(float4(0.75, 0.5, 0.0, 1.0)); }
			float4 rgb() : SV_Target { return {{NormalMapUnpacking.FunctionName}}(float4(0.75, 0.5, 0.9330127, 1.0)); }
			""";
		float z = (MathF.Sqrt(0.75f) * 0.5f) + 0.5f;

		float[] dxt5nm = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(source, "dxt5nm", "ps_4_0"));
		float[] bc5 = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(source, "bc5", "ps_4_0"));
		float[] rgb = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(source, "rgb", "ps_4_0"));

		float[][] outputs = [dxt5nm, bc5, rgb];
		using (Assert.Multiple())
		{
			foreach (float[] output in outputs)
			{
				await Assert.That(output[0]).IsEqualTo(0.75f);
				await Assert.That(output[1]).IsEqualTo(0.5f);
				await Assert.That(output[2]).IsEqualTo(z).Within(1e-5f);
				await Assert.That(output[3]).IsEqualTo(0.75f).Because("x is also returned in alpha");
			}
		}
	}

	[Test]
	[Arguments("float4(1.0, 0.25, 1.0, 0.75)")]
	[Arguments("float4(0.75, 0.25, 0.0, 1.0)")]
	[Arguments("float4(0.75, 0.25, 0.8535534, 1.0)")]
	public async Task NormalMapHelperSuitsProgramsThatReadXFromAlpha(string texel)
	{
		// The normal (0.5, -0.5) as DXT5nm, BC5 and RGB. Android programs compiled for the DXT5nm-style normal map encoding
		// (UNITY_ASTC_NORMALMAP_ENCODING) read x from alpha and y from green, as UnpackNormalDXT5nm does; programs compiled
		// with UNITY_NO_DXT5nm read x, y and z from RGB.
		string source = $$"""
			{{NormalMapUnpacking.Function}}
			float4 alphaGreen() : SV_Target
			{
				float4 packed = {{NormalMapUnpacking.FunctionName}}({{texel}});
				float2 xy = packed.wy * 2.0 - 1.0;
				return float4(xy, sqrt(1.0 - saturate(dot(xy, xy))), 0.0);
			}
			float4 rgb() : SV_Target { return float4({{NormalMapUnpacking.FunctionName}}({{texel}}).xyz * 2.0 - 1.0, 0.0); }
			""";
		float z = MathF.Sqrt(0.5f);

		float[] alphaGreen = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(source, "alphaGreen", "ps_4_0"));
		float[] rgb = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(source, "rgb", "ps_4_0"));

		float[][] outputs = [alphaGreen, rgb];
		using (Assert.Multiple())
		{
			foreach (float[] output in outputs)
			{
				await Assert.That(output[0]).IsEqualTo(0.5f).Within(1e-5f);
				await Assert.That(output[1]).IsEqualTo(-0.5f).Within(1e-5f);
				await Assert.That(output[2]).IsEqualTo(z).Within(1e-5f);
			}
		}
	}

	[Test]
	[Arguments(BuildTarget.Android, true)]
	[Arguments(BuildTarget.Lumin, true)]
	[Arguments(BuildTarget.StandaloneWin64Player, false)]
	[Arguments(BuildTarget.StandaloneLinux64, false)]
	public async Task OnlyMobileTargetsConvertTheTexturesMarkedAsNormalMaps(BuildTarget buildTarget, bool converted)
	{
		ISerializedShader shader = AssetCreator.CreateCollection(VulkanTestPrograms.Unity6).CreateShader().ParsedForm!;
		AddProperty(shader, "_MainTex", SerializedPropertyType.Texture, 0);
		AddProperty(shader, "_BumpMap", SerializedPropertyType.Texture, SerializedPropertyFlag.Normal);
		AddProperty(shader, "_BumpScale", SerializedPropertyType.Float, 0);

		List<string> textures = VulkanProgramConverter.GetNormalMapTextures(shader, buildTarget);

		await Assert.That(textures).IsEquivalentTo(converted ? ["_BumpMap"] : Array.Empty<string>());
	}

	[Test]
	public async Task SubpassInputIsLoadedAtThePixelPosition()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), SubpassFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains(": SV_POSITION");
			await Assert.That(result.Hlsl).Contains(".Load(");
			await Assert.That(result.Hlsl).DoesNotContain("RWTexture2D");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task KillInASelectionIsADiscardLikeTheOriginal()
	{
		// FXC compiles "if (c) discard;" to one discard_nz; a return after the discard would add a branch.
		const string Reference = """
			struct v2f { float4 position : SV_POSITION; float4 texcoord : TEXCOORD; };
			v2f vert(float4 vertex : POSITION, float4 texcoord : TEXCOORD1) { v2f o; o.position = vertex; o.texcoord = texcoord; return o; }
			float4 frag(float4 texcoord : TEXCOORD) : SV_Target { if (texcoord.x < 0.5) { discard; } return texcoord; }
			""";
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), DiscardFragment()), PositionAndTexcoord);
		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		(DxbcContainer _, DxbcContainer decompiled) = VulkanTestPrograms.Compile(result);
		DxbcContainer reference = ShaderRoundTrip.Compile(Reference, "frag", "ps_4_0");
		ProgramMatch match = ProgramComparer.Compare(reference, decompiled, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("discard;");
			await Assert.That(match.OpcodeDifferences).IsEmpty();
		}
	}

	[Test]
	public async Task MultiviewViewIndexIsReadFromTheOvrMultiviewBuffer()
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), ViewIndexFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("cbuffer OVR_multiview");
			await Assert.That(result.Hlsl).Contains("uint gl_ViewID;");
			await Assert.That(result.Hlsl).Contains("uint numViews_2;");
			await Assert.That(result.FragmentReport.Status).IsEqualTo(DecompilationStatus.Ok);
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ReadOnlyStorageBuffersBecomeStructuredAndByteAddressBuffers()
	{
		ShaderParameters parameters = new();
		parameters.Buffers.Add(new BufferBinding("_Elements", VulkanTestPrograms.FragmentBinding(0, 0), 1));
		parameters.Buffers.Add(new BufferBinding("_Raw", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), StorageFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains("StructuredBuffer<_Elements_Element> _Elements;");
			await Assert.That(result.Hlsl).Contains("uint data[2];");
			await Assert.That(result.Hlsl).Contains("].data[1]");
			await Assert.That(result.Hlsl).Contains("ByteAddressBuffer _Raw;");
			await Assert.That(result.Hlsl).Contains("_Raw.Load");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task BroadcastOfAVariableIsASwizzleThatStoresCannotChange(bool storeBetween)
	{
		// A store to the variable after the broadcast must not change the broadcast value: both programs compute (t.y + 1) * t.
		const string Reference = """
			struct v2f { float4 position : SV_POSITION; float4 texcoord : TEXCOORD; };
			v2f vert(float4 vertex : POSITION, float4 texcoord : TEXCOORD1) { v2f o; o.position = vertex; o.texcoord = texcoord; return o; }
			float4 frag(float4 texcoord : TEXCOORD) : SV_Target { return (texcoord.y + 1.0) * texcoord; }
			""";
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), BroadcastFragment(storeBetween)), PositionAndTexcoord);
		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		(DxbcContainer _, DxbcContainer decompiled) = VulkanTestPrograms.Compile(result);
		DxbcContainer reference = ShaderRoundTrip.Compile(Reference, "frag", "ps_4_0");
		ProgramMatch match = ProgramComparer.Compare(reference, decompiled, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains(storeBetween ? "tmp1.xxxx * i.uv;" : "(i.uv.y + 1.0) * i.uv;")
				.Because("the broadcast scalar is read once, in the expression that uses it when nothing runs in between");
			await Assert.That(result.Hlsl).DoesNotContain(".w = tmp").Because("the broadcast needs no copy per component");
			await Assert.That(match.OpcodeDifferences).IsEmpty();
		}
	}

	[Test]
	public async Task FragmentInputsMatchTheVertexOutputsRegisterForRegister()
	{
		// Direct3D links the stages by register: a fragment stage that skips the position or a varying would read the wrong
		// registers, and Unity would draw nothing.
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), ConstantFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());
		(DxbcContainer vertex, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("fout frag(v2f i)");
			await Assert.That(result.Hlsl).DoesNotContain("v2f_fragment");
			await Assert.That(fragment.InputSignature.Elements.Count).IsEqualTo(vertex.OutputSignature.Elements.Count);
			await Assert.That(fragment.InputSignature.Elements[1].Register).IsEqualTo(vertex.OutputSignature.Elements[1].Register);
		}
	}

	[Test]
	public async Task SwitchOnAConstantIsALoopThatRunsOnce()
	{
		// DXC writes early returns of inlined functions as switch (0) { default: ... } with breaks inside ifs, which FXC
		// compiles to a constant zero; the decompiled program must still compute the selected value.
		const string Reference = """
			struct v2f { float4 position : SV_POSITION; float4 texcoord : TEXCOORD; };
			v2f vert(float4 vertex : POSITION, float4 texcoord : TEXCOORD1) { v2f o; o.position = vertex; o.texcoord = texcoord; return o; }
			float4 frag(float4 position : SV_POSITION, float4 texcoord : TEXCOORD) : SV_Target { return texcoord.x < 0.5 ? texcoord * 2.0 : texcoord + 1.0; }
			""";
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), ConstantSwitchFragment()), PositionAndTexcoord);
		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		(DxbcContainer _, DxbcContainer decompiled) = VulkanTestPrograms.Compile(result);
		DxbcContainer reference = ShaderRoundTrip.Compile(Reference, "frag", "ps_4_0");
		ProgramMatch match = ProgramComparer.Compare(reference, decompiled, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("switch (");
			await Assert.That(match.OpcodeDifferences).IsEmpty();
		}
	}

	[Test]
	public async Task VulkanStagesAreListedAsSeparateReferences()
	{
		ShaderPlatformBlob blob = new([ShaderBlobBuilder.Segment(true, SubProgramEntry())], VulkanTestPrograms.Unity6);
		List<ShaderSubProgramReference> references = [new(ShaderType.Vertex, ShaderGpuProgramType.SPIRV, 0, null, 0, [])];

		VulkanStageExpander.AddCombinedStages(references, GPUPlatform.Vulkan, blob, VulkanTestPrograms.Unity6);

		using (Assert.Multiple())
		{
			await Assert.That(references.Count).IsEqualTo(2);
			await Assert.That(references[1].Stage).IsEqualTo(ShaderType.Fragment);
			await Assert.That(references[1].BlobIndex).IsEqualTo(0u);
		}
	}

	private static byte[] SubProgramEntry()
	{
		(byte[] vertex, byte[] fragment) = VulkanTestPrograms.UnlitTextured();
		return new ShaderBlobBuilder()
			.Int(202012090).Int(25)
			.Int(10).Int(2).Int(0).Int(3)
			.Strings()
			.ByteArray(VulkanTestPrograms.ProgramData(vertex, fragment))
			.Int(0)
			.Int(0)
			.ToArray();
	}

	/// <summary>
	/// A loop with phi counters, an if-else whose result is a phi, a conditional exit and a switch after the loop.
	/// </summary>
	private static byte[] ControlFlowFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint zero = b.IntConstant(0);
		uint one = b.IntConstant(1);
		uint two = b.IntConstant(2);
		uint four = b.IntConstant(4);
		uint floatZero = b.FloatConstant(0);
		uint zeroVector = b.Composite(float4, floatZero, floatZero, floatZero, floatZero);
		uint half = b.FloatConstant(0.5f);
		uint header = b.NewId();
		uint check = b.NewId();
		uint body = b.NewId();
		uint whenTrue = b.NewId();
		uint whenFalse = b.NewId();
		uint join = b.NewId();
		uint next = b.NewId();
		uint exit = b.NewId();
		uint caseOne = b.NewId();
		uint otherwise = b.NewId();
		uint done = b.NewId();
		uint counterNext = b.NewId();
		uint sumNext = b.NewId();

		(uint main, _) = b.BeginFunction(b.Void);
		uint entry = b.LastLabel;
		uint value = b.Load(float4, input);
		b.Do(SpirvOp.Branch, header);
		b.Label(header);
		uint counter = b.Op(SpirvOp.Phi, b.Int, zero, entry, counterNext, next);
		uint sum = b.Op(SpirvOp.Phi, float4, zeroVector, entry, sumNext, next);
		b.Do(SpirvOp.LoopMerge, exit, next, 0);
		b.Do(SpirvOp.Branch, check);
		b.Label(check);
		uint less = b.Op(SpirvOp.SLessThan, b.Bool, counter, four);
		b.Do(SpirvOp.BranchConditional, less, body, exit);
		b.Label(body);
		uint isTwo = b.Op(SpirvOp.IEqual, b.Bool, counter, two);
		b.Do(SpirvOp.SelectionMerge, join, 0);
		b.Do(SpirvOp.BranchConditional, isTwo, whenTrue, whenFalse);
		b.Label(whenTrue);
		uint scaled = b.Op(SpirvOp.VectorTimesScalar, float4, value, half);
		b.Do(SpirvOp.Branch, join);
		b.Label(whenFalse);
		b.Do(SpirvOp.Branch, join);
		b.Label(join);
		uint term = b.Op(SpirvOp.Phi, float4, scaled, whenTrue, value, whenFalse);
		b.OpWithId(SpirvOp.FAdd, float4, sumNext, sum, term);
		b.Do(SpirvOp.Branch, next);
		b.Label(next);
		b.OpWithId(SpirvOp.IAdd, b.Int, counterNext, counter, one);
		b.Do(SpirvOp.Branch, header);
		b.Label(exit);
		b.Do(SpirvOp.SelectionMerge, done, 0);
		b.Do(SpirvOp.Switch, counter, otherwise, 1, caseOne);
		b.Label(caseOne);
		b.Store(target, value);
		b.Do(SpirvOp.Branch, done);
		b.Label(otherwise);
		b.Store(target, sum);
		b.Do(SpirvOp.Branch, done);
		b.Label(done);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that calls a helper which reads its argument through a pointer and multiplies it, as glslang
	/// compiles HLSLcc's helper functions.
	/// </summary>
	private static byte[] CallingFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint pointer = b.Pointer(SpirvStorageClass.Function, b.Float);

		(uint helper, uint[] parameters) = b.BeginFunction(b.Float, pointer);
		uint argument = b.Load(b.Float, parameters[0]);
		b.Do(SpirvOp.ReturnValue, b.Op(SpirvOp.FMul, b.Float, argument, b.FloatConstant(3.0f)));
		b.EndFunction();

		(uint main, _) = b.BeginFunction(b.Void);
		uint local = b.LocalVariable(b.Float);
		uint value = b.Load(float4, input);
		b.Store(local, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
		uint scaled = b.Op(SpirvOp.FunctionCall, b.Float, helper, local);
		b.Store(target, b.Op(SpirvOp.VectorTimesScalar, float4, value, scaled));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that indexes a constant array dynamically, as HLSLcc's immediate constant buffer.
	/// </summary>
	private static byte[] ConstantArrayFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint array = b.Array(float4, 3);
		uint one = b.FloatConstant(1.0f);
		uint zero = b.FloatConstant(0.0f);
		uint constant = b.Composite(array, b.Composite(float4, one, zero, zero, one), b.Composite(float4, zero, one, zero, one), b.Composite(float4, zero, zero, one, one));
		uint table = b.Variable(SpirvStorageClass.Private, array);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		b.Store(table, constant);
		uint index = b.Op(SpirvOp.ConvertFToS, b.Int, b.Op(SpirvOp.CompositeExtract, b.Float, b.Load(float4, input), 0));
		b.Store(target, b.Load(float4, b.Chain(SpirvStorageClass.Private, float4, table, index)));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that multiplies by a row-major matrix loaded whole, as DXC writes <c>mul(M, v)</c>.
	/// </summary>
	private static byte[] RowMajorFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint matrix = b.Matrix(float4, 4);
		(uint block, uint blockType) = b.UniformBlock(0, 0, (matrix, 0));
		b.MemberDecorate(blockType, 0, SpirvDecoration.RowMajor);
		b.MemberDecorate(blockType, 0, SpirvDecoration.MatrixStride, 16);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint loaded = b.Load(matrix, b.Chain(SpirvStorageClass.Uniform, matrix, block, b.IntConstant(0)));
		b.Store(target, b.Op(SpirvOp.VectorTimesMatrix, float4, b.Load(float4, input), loaded));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that reads word 1 of an element of a structured buffer and a word of a byte address buffer, in the
	/// layouts HLSLcc gives them.
	/// </summary>
	private static byte[] StorageFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint words = b.Array(b.UInt, 2, 4);
		uint element = b.Struct(words);
		b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
		uint structured = StorageBuffer(b, element, 8, 0);
		uint bytes = StorageBuffer(b, b.UInt, 4, 1);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint zero = b.IntConstant(0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint index = b.Op(SpirvOp.ConvertFToS, b.Int, b.Op(SpirvOp.CompositeExtract, b.Float, b.Load(float4, input), 0));
		uint first = b.Load(b.UInt, b.Chain(SpirvStorageClass.Uniform, b.UInt, structured, zero, index, zero, b.IntConstant(1)));
		uint second = b.Load(b.UInt, b.Chain(SpirvStorageClass.Uniform, b.UInt, bytes, zero, index));
		uint sum = b.Op(SpirvOp.Bitcast, b.Float, b.Op(SpirvOp.IAdd, b.UInt, first, second));
		b.Store(target, b.Op(SpirvOp.CompositeConstruct, float4, sum, sum, sum, sum));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A read-only storage buffer (a BufferBlock struct holding a runtime array) in descriptor set 0.
	/// </summary>
	private static uint StorageBuffer(SpirvBuilder b, uint element, int stride, uint binding)
	{
		uint runtimeArray = b.NewId();
		b.RawType(SpirvOp.TypeRuntimeArray, runtimeArray, element);
		b.Decorate(runtimeArray, SpirvDecoration.ArrayStride, (uint)stride);
		uint block = b.Struct(runtimeArray);
		b.Decorate(block, SpirvDecoration.BufferBlock);
		b.MemberDecorate(block, 0, SpirvDecoration.NonWritable);
		b.MemberDecorate(block, 0, SpirvDecoration.Offset, 0);
		uint variable = b.Variable(SpirvStorageClass.Uniform, block);
		b.Decorate(variable, SpirvDecoration.DescriptorSet, 0);
		b.Decorate(variable, SpirvDecoration.Binding, binding);
		return variable;
	}

	/// <summary>
	/// A fragment program that broadcasts a variable into a vector, and optionally changes the variable before using it.
	/// </summary>
	private static byte[] BroadcastFragment(bool storeBetween)
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint scale = b.Variable(SpirvStorageClass.Private, b.Float);
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		b.Store(scale, b.Op(SpirvOp.FAdd, b.Float, b.Op(SpirvOp.CompositeExtract, b.Float, value, 1), b.FloatConstant(1.0f)));
		uint loaded = b.Load(b.Float, scale);
		uint broadcast = b.Op(SpirvOp.CompositeConstruct, float4, loaded, loaded, loaded, loaded);
		if (storeBetween)
		{
			b.Store(scale, b.FloatConstant(2.0f));
		}
		b.Store(target, b.Op(SpirvOp.FMul, float4, broadcast, value));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program with DXC's one-pass switch: <c>switch (0) { default: if (c) break; else break; }</c> joined by a phi.
	/// </summary>
	private static byte[] ConstantSwitchFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint zero = b.IntConstant(0);
		uint two = b.FloatConstant(2.0f);
		uint one = b.FloatConstant(1.0f);
		uint caseBlock = b.NewId();
		uint whenTrue = b.NewId();
		uint whenFalse = b.NewId();
		uint unreachable = b.NewId();
		uint merge = b.NewId();
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		b.Do(SpirvOp.SelectionMerge, merge, 0);
		b.Do(SpirvOp.Switch, zero, caseBlock);
		b.Label(caseBlock);
		uint below = b.Op(SpirvOp.FOrdLessThan, b.Bool, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0), b.FloatConstant(0.5f));
		b.Do(SpirvOp.SelectionMerge, unreachable, 0);
		b.Do(SpirvOp.BranchConditional, below, whenTrue, whenFalse);
		b.Label(whenTrue);
		uint doubled = b.Op(SpirvOp.VectorTimesScalar, float4, value, two);
		b.Do(SpirvOp.Branch, merge);
		b.Label(whenFalse);
		uint added = b.Op(SpirvOp.FAdd, float4, value, b.Composite(float4, one, one, one, one));
		b.Do(SpirvOp.Branch, merge);
		b.Label(unreachable);
		b.Do(SpirvOp.Unreachable);
		b.Label(merge);
		b.Store(target, b.Op(SpirvOp.Phi, float4, doubled, whenTrue, added, whenFalse));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that reads no input.
	/// </summary>
	private static byte[] ConstantFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint one = b.FloatConstant(1.0f);
		(uint main, _) = b.BeginFunction(b.Void);
		b.Store(target, b.Composite(float4, one, one, one, one));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that outputs the multiview view index.
	/// </summary>
	private static byte[] ViewIndexFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint view = b.BuiltIn(SpirvStorageClass.Input, b.UInt, SpirvBuiltIn.ViewIndex);
		b.Decorate(view, SpirvDecoration.Flat);
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint index = b.Op(SpirvOp.ConvertUToF, b.Float, b.Load(b.UInt, view));
		b.Store(target, b.Op(SpirvOp.CompositeConstruct, float4, index, index, index, index));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, view, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that discards when the first component of its input is below one half.
	/// </summary>
	private static byte[] DiscardFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint kill = b.NewId();
		uint merge = b.NewId();
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint below = b.Op(SpirvOp.FOrdLessThan, b.Bool, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0), b.FloatConstant(0.5f));
		b.Do(SpirvOp.SelectionMerge, merge, 0);
		b.Do(SpirvOp.BranchConditional, below, kill, merge);
		b.Label(kill);
		b.Do(SpirvOp.Kill);
		b.Label(merge);
		b.Store(target, value);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program with an extended instruction the converter has no translation for.
	/// </summary>
	private static byte[] PackFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint packed = b.Ext(GlslStd450.PackSnorm4x8, b.UInt, value);
		b.Store(target, b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.ConvertUToF, b.Float, packed)));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// Adds a property with <paramref name="name"/>, <paramref name="type"/> and <paramref name="flags"/> to the shader.
	/// </summary>
	private static void AddProperty(ISerializedShader shader, string name, SerializedPropertyType type, SerializedPropertyFlag flags)
	{
		ISerializedProperty property = shader.PropInfo.Props.AddNew();
		property.Name = name;
		property.Type = (int)type;
		property.Flags = (uint)flags;
	}

	/// <summary>
	/// A fragment stage that reads a null constant of an array type nested far deeper than the stack can follow.
	/// </summary>
	private static byte[] DeeplyNestedConstantFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint nested = b.Float;
		for (int i = 0; i < 100_000; i++)
		{
			nested = b.Array(nested, 1);
		}
		uint zero = b.NewId();
		// OpConstantNull %nested %zero
		b.RawType(SpirvOp.ConstantNull, nested, zero);
		uint one = b.FloatConstant(1);
		(uint main, _) = b.BeginFunction(b.Void);
		b.Op(SpirvOp.CompositeExtract, b.Float, zero, 0);
		b.Store(target, b.Composite(float4, one, one, one, one));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment stage that copies its input and declares a variable of a type the module reader does not model.
	/// </summary>
	private static byte[] UnmodeledTypeFragment(SpirvOp op, uint[] operands)
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint unmodeled = b.NewId();
		b.RawType(op, unmodeled, operands);
		b.Variable(SpirvStorageClass.UniformConstant, unmodeled);
		(uint main, _) = b.BeginFunction(b.Void);
		b.Store(target, b.Load(float4, input));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment stage with a loop whose continue block branches to itself instead of the loop header.
	/// </summary>
	private static byte[] SelfContinuingLoopFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint header = b.NewId();
		uint body = b.NewId();
		uint next = b.NewId();
		uint exit = b.NewId();
		(uint main, _) = b.BeginFunction(b.Void);
		b.Do(SpirvOp.Branch, header);
		b.Label(header);
		b.Do(SpirvOp.LoopMerge, exit, next, 0);
		b.Do(SpirvOp.Branch, body);
		b.Label(body);
		b.Do(SpirvOp.Branch, next);
		b.Label(next);
		b.Do(SpirvOp.Branch, next);
		b.Label(exit);
		b.Store(target, b.Load(float4, input));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment stage that samples two textures through one separate sampler and a third through a combined image sampler,
	/// with the bindings of <see cref="VulkanBindingTests.SharedSamplerParameters"/>.
	/// </summary>
	private static byte[] SharedSamplerFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint image = b.Image(b.Float, SpirvDim.Dim2D);
		uint sampledImage = b.SampledImage(image);
		uint sampler = b.Resource(b.Sampler(), 0, 0);
		uint mainTex = b.Resource(image, 0, 1);
		uint detailTex = b.Resource(image, 0, 2);
		uint mask = b.Resource(sampledImage, 0, 3);
		uint uv = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint coordinates = b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 2), b.Load(float4, uv), b.Load(float4, uv), 0, 1);
		uint samplerValue = b.Load(b.Sampler(), sampler);
		uint main0 = b.Op(SpirvOp.ImageSampleImplicitLod, float4, b.Op(SpirvOp.SampledImage, sampledImage, b.Load(image, mainTex), samplerValue), coordinates);
		uint detail = b.Op(SpirvOp.ImageSampleImplicitLod, float4, b.Op(SpirvOp.SampledImage, sampledImage, b.Load(image, detailTex), samplerValue), coordinates);
		uint masked = b.Op(SpirvOp.ImageSampleImplicitLod, float4, b.Load(sampledImage, mask), coordinates);
		b.Store(target, b.Op(SpirvOp.FMul, float4, b.Op(SpirvOp.FMul, float4, main0, detail), masked));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, uv, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment program that reads a subpass input, Unity's framebuffer fetch on Vulkan.
	/// </summary>
	private static byte[] SubpassFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint int2 = b.Vector(b.Int, 2);
		uint image = b.Image(b.Float, SpirvDim.SubpassData, sampled: 2);
		uint attachment = b.Resource(image, 0, 0);
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint zero = b.IntConstant(0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint texel = b.Op(SpirvOp.ImageRead, float4, b.Load(image, attachment), b.Composite(int2, zero, zero));
		b.Store(target, texel);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, target);
		return b.BuildBytes();
	}
}
