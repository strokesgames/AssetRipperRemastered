using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// SPIR-V instructions and built-ins beyond HLSLcc's basic output: the functions DXC writes, attribute evaluation, the
/// coverage mask and conservative depth, wave operations, atomics on storage buffers and images, and composite operations.
/// </summary>
internal class SpirvCoverageTests
{
	private const uint DxcGenerator = 14u << 16;
	private const uint SubgroupScope = 3;
	private const uint DeviceScope = 1;

	private static readonly (uint, VertexComponent)[] PositionAndTexcoord = [(0, VertexComponent.Attrib1), (4, VertexComponent.Attrib2)];

	[Test]
	public async Task InverseAndHyperbolicFunctionsBecomeHlslFunctions()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint int4 = b.Vector(b.Int, 4);
			uint two = b.IntConstant(2);
			uint arcSine = b.Ext(GlslStd450.Asin, float4, value);
			uint arcTangent = b.Ext(GlslStd450.Atan2, float4, value, arcSine);
			uint hyperbolic = b.Ext(GlslStd450.Asinh, float4, arcTangent);
			uint scaled = b.Ext(GlslStd450.Ldexp, float4, hyperbolic, b.Composite(int4, two, two, two, two));
			uint inverse = b.Ext(GlslStd450.Atanh, float4, scaled);
			return b.Ext(GlslStd450.Refract, float4, inverse, value, b.FloatConstant(0.5f));
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("asin(");
			await Assert.That(result.Hlsl).Contains("atan2(");
			await Assert.That(result.Hlsl).Contains("log(");
			await Assert.That(result.Hlsl).Contains("exp2(");
			await Assert.That(result.Hlsl).Contains("refract(");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	[Arguments(GlslStd450.Asin, 0.5f, 0.52359878f)]
	[Arguments(GlslStd450.Acos, 0.5f, 1.04719755f)]
	[Arguments(GlslStd450.Atan, 1.0f, 0.78539816f)]
	[Arguments(GlslStd450.Sinh, 1.0f, 1.17520119f)]
	[Arguments(GlslStd450.Cosh, 1.0f, 1.54308063f)]
	[Arguments(GlslStd450.Tanh, 0.5f, 0.46211716f)]
	[Arguments(GlslStd450.Asinh, 0.5f, 0.48121183f)]
	[Arguments(GlslStd450.Acosh, 2.0f, 1.31695790f)]
	[Arguments(GlslStd450.Atanh, 0.5f, 0.54930614f)]
	public async Task InverseAndHyperbolicFunctionsComputeTheirValues(GlslStd450 function, float x, float expected)
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint y = b.Ext(function, b.Float, b.FloatConstant(x));
			return b.Op(SpirvOp.CompositeConstruct, b.Vector(b.Float, 4), y, y, y, y);
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.GetConstantOutput(fragment)[0]).IsEqualTo(expected).Within(1e-5f);
	}

	[Test]
	public async Task TwoArgumentExtendedFunctionsComputeTheirValues()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint float2 = b.Vector(b.Float, 2);
			uint int2 = b.Vector(b.Int, 2);
			uint angle = b.Ext(GlslStd450.Atan2, b.Float, b.FloatConstant(1.0f), b.FloatConstant(-1.0f));
			uint scaled = b.Ext(GlslStd450.Ldexp, b.Float, b.FloatConstant(1.5f), b.IntConstant(3));
			// refract((0.6, -0.8), (0, 1), 0.5): k = 1 - 0.25 * (1 - 0.64) = 0.91, so (0.3, -0.4 - (sqrt(0.91) - 0.4)).
			uint incident = b.Composite(float2, b.FloatConstant(0.6f), b.FloatConstant(-0.8f));
			uint normal = b.Composite(float2, b.FloatConstant(0.0f), b.FloatConstant(1.0f));
			uint refracted = b.Ext(GlslStd450.Refract, float2, incident, normal, b.FloatConstant(0.5f));
			uint bent = b.Op(SpirvOp.CompositeExtract, b.Float, refracted, 1);
			uint exponents = b.Composite(int2, b.IntConstant(-1), b.IntConstant(2));
			uint halves = b.Ext(GlslStd450.Ldexp, float2, b.Composite(float2, b.FloatConstant(3.0f), b.FloatConstant(3.0f)), exponents);
			uint quarter = b.Op(SpirvOp.CompositeExtract, b.Float, halves, 0);
			return b.Op(SpirvOp.CompositeConstruct, b.Vector(b.Float, 4), angle, scaled, bent, quarter);
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		float[] output = ShaderRoundTrip.GetConstantOutput(fragment);
		using (Assert.Multiple())
		{
			await Assert.That(output[0]).IsEqualTo(2.35619449f).Within(1e-5f).Because("atan2(1, -1) is 3/4 pi");
			await Assert.That(output[1]).IsEqualTo(12.0f).Within(1e-5f).Because("ldexp(1.5, 3) is 1.5 * 2^3");
			await Assert.That(output[2]).IsEqualTo(-0.95393920f).Within(1e-5f);
			await Assert.That(output[3]).IsEqualTo(1.5f).Within(1e-5f).Because("ldexp(3, -1) is 3 / 2");
		}
	}

	[Test]
	public async Task DeterminantsOfTwoThreeAndFourComponentMatricesAreComputed()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint two = Determinant(b, [[3, 1], [2, 5]]);
			uint three = Determinant(b, [[2, 1, 0], [1, 3, 1], [0, 1, 4]]);
			uint four = Determinant(b, [[1, 2, 3, 4], [0, 1, 2, 3], [2, 0, 1, 0], [1, 1, 0, 1]]);
			return b.Op(SpirvOp.CompositeConstruct, float4, two, three, four, b.FloatConstant(1.0f));
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.GetConstantOutput(fragment)).IsEquivalentTo(new float[] { 13, 18, 4, 1 });
	}

	/// <summary>
	/// The determinant of a constant matrix given by its columns.
	/// </summary>
	private static uint Determinant(SpirvBuilder b, float[][] columns)
	{
		uint column = b.Vector(b.Float, columns.Length);
		uint matrix = b.Matrix(column, columns.Length);
		uint[] parts = columns.Select(c => b.Composite(column, c.Select(b.FloatConstant).ToArray())).ToArray();
		return b.Ext(GlslStd450.Determinant, b.Float, b.Composite(matrix, parts));
	}

	[Test]
	public async Task ModfStructSplitsIntoTheFractionAndTheWholePart()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint parts = b.Op(SpirvOp.ExtInst, b.Struct(float4, float4), b.Glsl, (uint)GlslStd450.ModfStruct, value);
			uint fraction = b.Op(SpirvOp.CompositeExtract, float4, parts, 0);
			uint whole = b.Op(SpirvOp.CompositeExtract, float4, parts, 1);
			return b.Op(SpirvOp.FAdd, float4, fraction, whole);
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("trunc(");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ModfOfNegativeAndPositiveValuesKeepsTheSignInBothParts()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint float2 = b.Vector(b.Float, 2);
			uint values = b.Composite(float2, b.FloatConstant(3.25f), b.FloatConstant(-2.75f));
			uint parts = b.Op(SpirvOp.ExtInst, b.Struct(float2, float2), b.Glsl, (uint)GlslStd450.ModfStruct, values);
			uint fraction = b.Op(SpirvOp.CompositeExtract, float2, parts, 0);
			uint whole = b.Op(SpirvOp.CompositeExtract, float2, parts, 1);
			return b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 4), fraction, whole, 0, 1, 2, 3);
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.GetConstantOutput(fragment)).IsEquivalentTo(new float[] { 0.25f, -0.75f, 3, -2 });
	}

	[Test]
	[Arguments(false, "int2(1, -1)")]
	[Arguments(true, "int2(1, -2)")]
	public async Task InterpolationAtACentroidSampleOrOffsetEvaluatesTheInputAttribute(bool dxc, string offset)
	{
		// Both compilers pass the HLSL grid offset as it is, converted to float: HLSLcc DXBC's (1, -1), DXC the int2's (1, -2).
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, input) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint float2 = b.Vector(b.Float, 2);
			b.Generator = dxc ? DxcGenerator : 0;
			uint centroid = b.Ext(GlslStd450.InterpolateAtCentroid, float4, input);
			uint sample = b.Ext(GlslStd450.InterpolateAtSample, float4, input, b.IntConstant(1));
			uint gridOffset = dxc
				? b.Composite(float2, b.FloatConstant(1.0f), b.FloatConstant(-2.0f))
				: b.Composite(float2, b.FloatConstant(1.0f), b.FloatConstant(-1.0f));
			uint shifted = b.Ext(GlslStd450.InterpolateAtOffset, float4, input, gridOffset);
			return b.Op(SpirvOp.FAdd, float4, b.Op(SpirvOp.FAdd, float4, centroid, sample), shifted);
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeCentroid(i.texcoord)");
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeAtSample(i.texcoord, ");
			await Assert.That(result.Hlsl).Contains($"EvaluateAttributeSnapped(i.texcoord, {offset})");
			await Assert.That(result.FragmentReport.Profile).IsEqualTo("ps_5_0");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task InterpolationAtAComputedOffsetConvertsItToTheGrid()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, input) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint float2 = b.Vector(b.Float, 2);
			uint int2 = b.Vector(b.Int, 2);
			b.Generator = DxcGenerator;
			// EvaluateAttributeSnapped(i.texcoord, int2(i.texcoord.zw)): DXC converts the int2 back to float.
			uint grid = b.Op(SpirvOp.ConvertFToS, int2, b.Op(SpirvOp.VectorShuffle, float2, value, value, 2, 3));
			uint offset = b.Op(SpirvOp.ConvertSToF, float2, grid);
			return b.Ext(GlslStd450.InterpolateAtOffset, float4, input, offset);
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeSnapped(i.texcoord, ");
			await Assert.That(result.Hlsl).DoesNotContain("16.0").Because("the offset is already in grid units");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task PerSampleInputsNeedShaderModel5()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint sampleId = b.BuiltIn(SpirvStorageClass.Input, b.Int, SpirvBuiltIn.SampleId);
			b.Decorate(sampleId, SpirvDecoration.Flat);
			interfaceIds.Add(sampleId);
			uint index = b.Op(SpirvOp.ConvertSToF, b.Float, b.Load(b.Int, sampleId));
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, index);
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("SV_SampleIndex");
			await Assert.That(result.FragmentReport.Profile).IsEqualTo("ps_5_0").Because("ps_4_0 has no SV_SampleIndex");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task CoverageMaskOutputIsWrittenAsSvCoverage()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint mask = b.BuiltIn(SpirvStorageClass.Output, b.Array(b.Int, 1), SpirvBuiltIn.SampleMask);
			interfaceIds.Add(mask);
			b.Store(b.Chain(SpirvStorageClass.Output, b.Int, mask, b.IntConstant(0)), b.IntConstant(5));
			return value;
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("uint coverage : SV_Coverage;");
			await Assert.That(result.Hlsl).Contains("oMask = 5");
			await Assert.That(result.Hlsl).DoesNotContain("asfloat(5").Because("the mask is written without conversion");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task CoverageMaskInputIsReadFromSvCoverage()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint mask = b.BuiltIn(SpirvStorageClass.Input, b.Array(b.Int, 1), SpirvBuiltIn.SampleMask);
			b.Decorate(mask, SpirvDecoration.Flat);
			interfaceIds.Add(mask);
			uint bits = b.Load(b.Int, b.Chain(SpirvStorageClass.Input, b.Int, mask, b.IntConstant(0)));
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.ConvertSToF, b.Float, bits));
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains(": SV_Coverage");
			await Assert.That(result.Hlsl).Contains("vCoverage");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task StencilReferenceOutputIsWrittenAsSvStencilRef()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint reference = b.BuiltIn(SpirvStorageClass.Output, b.Int, SpirvBuiltIn.FragStencilRef);
			interfaceIds.Add(reference);
			b.Store(reference, b.IntConstant(7));
			return value;
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains(": SV_StencilRef;");
			await Assert.That(result.Hlsl).Contains("oStencilRef = 7");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task EarlyFragmentTestsModeBecomesEarlyDepthStencil()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((_, value, _, _) => value, mode: 9));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[earlydepthstencil]");
			await Assert.That(result.FragmentReport.Profile).IsEqualTo("ps_5_0").Because("the attribute needs Shader Model 5");
			await Assert.That(result.FragmentReport.Reasons).IsEmpty();
			await Assert.That(result.FragmentReport.Status).IsEqualTo(AssetRipper.ShaderDecompiler.Results.DecompilationStatus.Ok);
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.Convert(fragment, ShaderRoundTrip.CreateParameters(fragment)).ForceEarlyDepthStencil).IsTrue()
			.Because("the recompiled program forces the early depth and stencil tests");
	}

	[Test]
	public async Task DepthGreaterModeWritesAConservativeDepth()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint depth = b.BuiltIn(SpirvStorageClass.Output, b.Float, SpirvBuiltIn.FragDepth);
			interfaceIds.Add(depth);
			b.Store(depth, b.Op(SpirvOp.CompositeExtract, b.Float, value, 2));
			return value;
		}, mode: 14));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("SV_DepthGreaterEqual");
			await Assert.That(result.Hlsl).DoesNotContain(": SV_Depth;");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task WaveAndQuadOperationsBecomeWaveFunctions()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _, interfaceIds) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint uint4 = b.Vector(b.UInt, 4);
			uint scope = b.UIntConstant(SubgroupScope);
			uint laneCount = b.BuiltIn(SpirvStorageClass.Input, b.UInt, SpirvBuiltIn.SubgroupSize);
			b.Decorate(laneCount, SpirvDecoration.Flat);
			interfaceIds.Add(laneCount);
			uint x = b.Op(SpirvOp.CompositeExtract, b.Float, value, 0);
			uint sum = b.Op(SpirvOp.GroupNonUniformFAdd, b.Float, scope, 0, x);
			uint prefix = b.Op(SpirvOp.GroupNonUniformFAdd, b.Float, scope, 1, x);
			uint positive = b.Op(SpirvOp.FOrdGreaterThan, b.Bool, x, b.FloatConstant(0.0f));
			uint ballot = b.Op(SpirvOp.GroupNonUniformBallot, uint4, scope, positive);
			uint count = b.Op(SpirvOp.GroupNonUniformBallotBitCount, b.UInt, scope, 2, ballot);
			uint across = b.Op(SpirvOp.GroupNonUniformQuadSwap, b.Float, scope, x, b.UIntConstant(1));
			uint first = b.Op(SpirvOp.GroupNonUniformElect, b.Bool, scope);
			uint lane = b.Op(SpirvOp.GroupNonUniformShuffle, b.Float, scope, x, b.Load(b.UInt, laneCount));
			uint chosen = b.Op(SpirvOp.Select, b.Float, first, lane, across);
			uint countFloat = b.Op(SpirvOp.ConvertUToF, b.Float, count);
			return b.Op(SpirvOp.CompositeConstruct, float4, sum, prefix, countFloat, chosen);
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("WaveActiveSum(");
			await Assert.That(result.Hlsl).Contains("WavePrefixSum(").Because("an inclusive scan is the exclusive one plus the lane's value");
			await Assert.That(result.Hlsl).Contains("WavePrefixCountBits(");
			await Assert.That(result.Hlsl).Contains("QuadReadAcrossY(");
			await Assert.That(result.Hlsl).Contains("WaveIsFirstLane()");
			await Assert.That(result.Hlsl).Contains("WaveReadLaneAt(");
			await Assert.That(result.Hlsl).Contains("WaveGetLaneCount()");
			await Assert.That(result.Fragment.Program.RequiredFeatures).Contains("WaveMath");
			await Assert.That(result.Fragment.Program.RequiredFeatures).Contains("WaveBallot");
			await Assert.That(result.Fragment.Program.RequiredFeatures).Contains("QuadShuffle");
			await Assert.That(result.Fragment.Program.RequiredFeatures).Contains("WaveBasic");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(ShaderModel6Pragmas.Build([result.Fragment.Program])).Contains("#pragma exclude_renderers gles3 glcore")
				.Because("OpenGL has no wave operations");
		}
	}

	[Test]
	public async Task AtomicsOnAnHlslccStructuredBufferBecomeInterlockedFunctions()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Counters", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// struct { uint value[1]; } _Counters_buf[]: HLSLcc's RWStructuredBuffer<uint>.
			uint float4 = b.Vector(b.Float, 4);
			uint words = b.Array(b.UInt, 1, 4);
			uint element = b.Struct(words);
			b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
			uint array = RuntimeArray(b, element, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint zero = b.IntConstant(0);
			uint first = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, zero, zero, zero);
			uint second = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, b.IntConstant(1), zero, zero);
			uint device = b.UIntConstant(DeviceScope);
			uint none = b.UIntConstant(0);
			uint previous = b.Op(SpirvOp.AtomicIAdd, b.UInt, first, device, none, b.UIntConstant(1));
			b.Op(SpirvOp.AtomicUMax, b.UInt, second, device, none, previous);
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.ConvertUToF, b.Float, previous));
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_Counters_Element> _Counters");
			await Assert.That(result.Hlsl).Contains("InterlockedAdd(_Counters[0u].data[0], 1u, atomic");
			await Assert.That(result.Hlsl).Contains("InterlockedMax(_Counters[1u].data[0], ");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task AtomicsWhoseResultIsUnusedStillCompile()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Counters", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint words = b.Array(b.UInt, 1, 4);
			uint element = b.Struct(words);
			b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
			uint array = RuntimeArray(b, element, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint zero = b.IntConstant(0);
			uint device = b.UIntConstant(DeviceScope);
			uint none = b.UIntConstant(0);
			// HLSLcc writes DXBC's atomic_cmp_store as atomicCompSwap without reading its result.
			uint first = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, zero, zero, zero);
			b.Op(SpirvOp.AtomicCompareExchange, b.UInt, first, device, none, none, b.UIntConstant(1), b.UIntConstant(5));
			uint second = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, b.IntConstant(1), zero, zero);
			b.Op(SpirvOp.AtomicExchange, b.UInt, second, device, none, b.UIntConstant(5));
			uint third = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, b.IntConstant(2), zero, zero);
			b.Do(SpirvOp.AtomicStore, third, device, none, b.UIntConstant(6));
			return value;
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("InterlockedCompareStore(_Counters[0u].data[0], 5u, 1u);");
			await Assert.That(result.Hlsl).Contains("InterlockedExchange(_Counters[1u].data[0], 5u, atomic");
			await Assert.That(result.Hlsl).Contains("InterlockedExchange(_Counters[2u].data[0], 6u, atomic");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FloatAtomicsOnABufferMoveTheBitsThroughTheWord()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Values", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// RWStructuredBuffer<float> from DXC; the exchange and the store are float SPIR-V atomics.
			b.Generator = DxcGenerator;
			uint float4 = b.Vector(b.Float, 4);
			uint array = RuntimeArray(b, b.Float, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint word = b.Chain(SpirvStorageClass.Uniform, b.Float, buffer, b.IntConstant(0), b.UIntConstant(3));
			uint device = b.UIntConstant(DeviceScope);
			uint none = b.UIntConstant(0);
			uint x = b.Op(SpirvOp.CompositeExtract, b.Float, value, 0);
			uint previous = b.Op(SpirvOp.AtomicExchange, b.Float, word, device, none, x);
			b.Do(SpirvOp.AtomicStore, word, device, none, b.FloatConstant(2.5f));
			uint loaded = b.Op(SpirvOp.AtomicLoad, b.Float, word, device, none);
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.FAdd, b.Float, previous, loaded));
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("InterlockedExchange(_Values[3u].data[0], asuint(");
			await Assert.That(result.Hlsl).Contains("data[0], asuint(2.5)").Because("the store writes the bits of 2.5, not 2");
			await Assert.That(result.Hlsl).Contains("asfloat(itmp0.x)").Because("the original value is read back as float bits");
			await Assert.That(result.Hlsl).Contains("InterlockedAdd(_Values[3u].data[0], 0u, atomic").Because("an atomic load adds zero");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FloatAtomicOnAStorageImageIsReportedAsUntranslated()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Depth", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint int2 = b.Vector(b.Int, 2);
			// r32f (format 3), a storage image (sampled 2); Direct3D has no float atomics on typed views.
			uint imageType = b.NewId();
			b.RawType(SpirvOp.TypeImage, imageType, b.Float, (uint)SpirvDim.Dim2D, 0, 0, 0, 2, 3);
			uint image = b.Resource(imageType, 0, 1);
			uint coordinates = b.Op(SpirvOp.ConvertFToS, int2, b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 2), value, value, 0, 1));
			uint texel = b.Op(SpirvOp.ImageTexelPointer, b.Pointer(SpirvStorageClass.Image, b.Float), image, coordinates, b.UIntConstant(0));
			uint x = b.Op(SpirvOp.CompositeExtract, b.Float, value, 0);
			uint previous = b.Op(SpirvOp.AtomicExchange, b.Float, texel, b.UIntConstant(DeviceScope), b.UIntConstant(0), x);
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, previous);
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).Contains(i => i.StartsWith("OpAtomicExchange", StringComparison.Ordinal));
			await Assert.That(result.Hlsl).Contains("// ERROR: unsupported SPIR-V instruction");
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	[Arguments(false, "RWStructuredBuffer<", "InterlockedOr(_Words[")]
	[Arguments(true, "RWByteAddressBuffer", "_Words.InterlockedOr(")]
	public async Task DxcWordBuffersAreByteAddressBuffersOnlyWhenIndexedByByteAddress(bool byteAddress, string declaration, string call)
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Words", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			b.Generator = DxcGenerator;
			uint float4 = b.Vector(b.Float, 4);
			uint array = RuntimeArray(b, b.UInt, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
			if (byteAddress)
			{
				index = b.Op(SpirvOp.ShiftRightLogical, b.UInt, index, b.UIntConstant(2));
			}
			uint word = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, b.IntConstant(0), index);
			b.Op(SpirvOp.AtomicOr, b.UInt, word, b.UIntConstant(DeviceScope), b.UIntConstant(0), b.UIntConstant(4));
			uint loaded = b.Load(b.UInt, word);
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.ConvertUToF, b.Float, loaded));
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains(declaration);
			await Assert.That(result.Hlsl).Contains(call);
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task StoreToAWritableDxcWordBufferBecomesAStructuredStore()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Words", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			b.Generator = DxcGenerator;
			uint array = RuntimeArray(b, b.UInt, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint word = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, b.IntConstant(0), b.UIntConstant(3));
			b.Store(word, b.UIntConstant(9));
			return value;
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_Words_Element> _Words");
			await Assert.That(result.Hlsl).Contains("_Words[3u].data[0] = 9u;");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(fragment.Program.Instructions.Select(i => i.Opcode)).Contains(Opcode.store_structured);
	}

	[Test]
	public async Task StoreToAWritableDxcByteAddressBufferBecomesARawStore()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Words", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			b.Generator = DxcGenerator;
			uint array = RuntimeArray(b, b.UInt, 4);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint address = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
			uint word = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, b.IntConstant(0), b.Op(SpirvOp.ShiftRightLogical, b.UInt, address, b.UIntConstant(2)));
			b.Store(word, b.UIntConstant(9));
			return value;
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWByteAddressBuffer _Words");
			await Assert.That(result.Hlsl).Contains("_Words.Store(");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(fragment.Program.Instructions.Select(i => i.Opcode)).Contains(Opcode.store_raw);
	}

	[Test]
	public async Task StoreOfAVectorToADxcStructuredBufferWritesEveryWordOfTheElement()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Points", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// RWStructuredBuffer<float4>: DXC keeps the vector element, 16 bytes apart.
			b.Generator = DxcGenerator;
			uint float4 = b.Vector(b.Float, 4);
			uint array = RuntimeArray(b, float4, 16);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
			b.Store(b.Chain(SpirvStorageClass.Uniform, float4, buffer, b.IntConstant(0), index), value);
			return value;
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_Points_Element> _Points");
			await Assert.That(result.Hlsl).Contains("uint data[4];");
			await Assert.That(result.Hlsl).Contains(".data[0] = asuint(");
			await Assert.That(result.Hlsl).Contains(".data[3] = asuint(").Because("each float of the vector is stored as its bits");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(fragment.Program.Instructions.Select(i => i.Opcode)).Contains(Opcode.store_structured);
	}

	[Test]
	public async Task StoreToAnHlslccStructuredBufferUnderAConditionKeepsTheBranch()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Words", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// struct { uint value[2]; } _Words_buf[]: HLSLcc's structured buffer of two words, written only for some pixels.
			uint words = b.Array(b.UInt, 2, 4);
			uint element = b.Struct(words);
			b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
			uint array = RuntimeArray(b, element, 8);
			uint buffer = StorageBuffer(b, array, 0, 1);
			uint zero = b.IntConstant(0);
			uint x = b.Op(SpirvOp.CompositeExtract, b.Float, value, 0);
			uint condition = b.Op(SpirvOp.FOrdLessThan, b.Bool, x, b.FloatConstant(0.5f));
			uint write = b.NewId();
			uint merge = b.NewId();
			b.Do(SpirvOp.SelectionMerge, merge, 0);
			b.Do(SpirvOp.BranchConditional, condition, write, merge);
			b.Label(write);
			uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, x);
			uint second = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, index, zero, b.IntConstant(1));
			b.Store(second, b.Op(SpirvOp.Bitcast, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 1)));
			b.Do(SpirvOp.Branch, merge);
			b.Label(merge);
			return value;
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_Words_Element> _Words");
			await Assert.That(result.Hlsl).Contains("uint data[2];");
			await Assert.That(result.Hlsl).Contains(".data[1] = ");
			await Assert.That(result.Hlsl).Contains("[branch] if (").Because("a condition around a memory write must stay a branch");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(fragment.Program.Instructions.Select(i => i.Opcode)).Contains(Opcode.store_structured);
	}

	[Test]
	public async Task DxcStructuredBufferOfVectorsIsReadByMemberOffsets()
	{
		ShaderParameters parameters = new();
		parameters.Buffers.Add(new BufferBinding("_Points", VulkanTestPrograms.FragmentBinding(0, 1), 0));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// StructuredBuffer<float4>: DXC keeps the vector element, 16 bytes apart.
			b.Generator = DxcGenerator;
			uint float4 = b.Vector(b.Float, 4);
			uint array = RuntimeArray(b, float4, 16);
			uint buffer = StorageBuffer(b, array, 0, 1);
			b.Decorate(buffer, SpirvDecoration.NonWritable);
			uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
			uint point = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, buffer, b.IntConstant(0), index));
			uint z = b.Load(b.Float, b.Chain(SpirvStorageClass.Uniform, b.Float, buffer, b.IntConstant(0), index, b.IntConstant(2)));
			return b.Op(SpirvOp.VectorTimesScalar, float4, point, z);
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("StructuredBuffer<_Points_Element> _Points");
			await Assert.That(result.Hlsl).Contains("uint data[4];");
			await Assert.That(result.Hlsl).Contains(".data[2]").Because("component 2 is 8 bytes into the element");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task DxcStructuredBufferOfAnArrayOfVectorsIsReadByTheArrayStride()
	{
		ShaderParameters parameters = new();
		parameters.Buffers.Add(new BufferBinding("_Pairs", VulkanTestPrograms.FragmentBinding(0, 1), 0));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			// StructuredBuffer<struct { float4 values[2]; }>: element 1 of the array is 16 bytes into the element.
			b.Generator = DxcGenerator;
			uint float4 = b.Vector(b.Float, 4);
			uint values = b.Array(float4, 2, 16);
			uint element = b.Struct(values);
			b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
			uint array = RuntimeArray(b, element, 32);
			uint buffer = StorageBuffer(b, array, 0, 1);
			b.Decorate(buffer, SpirvDecoration.NonWritable);
			uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
			uint second = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, buffer, b.IntConstant(0), index, b.IntConstant(0), b.IntConstant(1)));
			return b.Op(SpirvOp.FMul, float4, second, value);
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("uint data[8];");
			await Assert.That(result.Hlsl).Contains(".data[4]");
			await Assert.That(result.Hlsl).Contains(".data[7]");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task AtomicOnASingleChannelStorageImageUsesAScalarView()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Heat", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint int2 = b.Vector(b.Int, 2);
			// r32ui (format 33), a storage image (sampled 2).
			uint imageType = b.NewId();
			b.RawType(SpirvOp.TypeImage, imageType, b.UInt, (uint)SpirvDim.Dim2D, 0, 0, 0, 2, 33);
			uint image = b.Resource(imageType, 0, 1);
			uint coordinates = b.Op(SpirvOp.ConvertFToS, int2, b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 2), value, value, 0, 1));
			uint texel = b.Op(SpirvOp.ImageTexelPointer, b.Pointer(SpirvStorageClass.Image, b.UInt), image, coordinates, b.UIntConstant(0));
			uint previous = b.Op(SpirvOp.AtomicIAdd, b.UInt, texel, b.UIntConstant(DeviceScope), b.UIntConstant(0), b.UIntConstant(1));
			return b.Op(SpirvOp.VectorTimesScalar, float4, value, b.Op(SpirvOp.ConvertUToF, b.Float, previous));
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWTexture2D<uint> _Heat");
			await Assert.That(result.Hlsl).Contains("InterlockedAdd(_Heat[");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task StorageImageOfAShaderWithTwoRenderTargetsIsBoundAfterThem()
	{
		// A pixel shader's unordered access views share their slots with the render targets: u0 and u1 are taken.
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Log", VulkanTestPrograms.FragmentBinding(0, 1), 1));

		VulkanTestPrograms.Result result = Decompile(VulkanTestPrograms.TwoTargetsAndAStorageImageFragment(), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWTexture2D<float4> _Log : register(u2);");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FragmentStageWithoutOutputsReturnsNothing()
	{
		// A pass that only counts pixels in a storage buffer declares no output variable.
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Counts", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		// struct { uint value[1]; } _Counts_buf[]: HLSLcc's RWStructuredBuffer<uint>.
		uint words = b.Array(b.UInt, 1, 4);
		uint element = b.Struct(words);
		b.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
		uint array = RuntimeArray(b, element, 4);
		uint buffer = StorageBuffer(b, array, 0, 1);
		uint zero = b.IntConstant(0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint index = b.Op(SpirvOp.ConvertFToU, b.UInt, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
		uint counter = b.Chain(SpirvStorageClass.Uniform, b.UInt, buffer, zero, index, zero, zero);
		b.Op(SpirvOp.AtomicIAdd, b.UInt, counter, b.UIntConstant(DeviceScope), b.UIntConstant(0), b.UIntConstant(1));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input);

		VulkanTestPrograms.Result result = Decompile(b.BuildBytes(), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("void frag(");
			await Assert.That(result.Hlsl).DoesNotContain("SV_Target").Because("the original writes no color target");
			await Assert.That(result.Hlsl).Contains("InterlockedAdd(_Counts[");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
			await Assert.That(result.FragmentReport.Reasons).IsEmpty();
			await Assert.That(result.FragmentReport.Status).IsEqualTo(AssetRipper.ShaderDecompiler.Results.DecompilationStatus.Ok);
		}
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		using (Assert.Multiple())
		{
			await Assert.That(fragment.OutputSignature.Elements).IsEmpty();
			await Assert.That(fragment.Program.Instructions.Select(i => i.Opcode)).Contains(o => o is Opcode.atomic_iadd or Opcode.imm_atomic_iadd);
		}
	}

	[Test]
	public async Task ReadOfASingleChannelStorageImageFillsTheMissingChannels()
	{
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Mask", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint int2 = b.Vector(b.Int, 2);
			// r32f (format 3).
			uint imageType = b.NewId();
			b.RawType(SpirvOp.TypeImage, imageType, b.Float, (uint)SpirvDim.Dim2D, 0, 0, 0, 2, 3);
			uint image = b.Resource(imageType, 0, 1);
			uint coordinates = b.Op(SpirvOp.ConvertFToS, int2, b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 2), value, value, 0, 1));
			uint texel = b.Op(SpirvOp.ImageRead, float4, b.Load(imageType, image), coordinates);
			return b.Op(SpirvOp.FMul, float4, value, texel);
		}), parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWTexture2D<float> _Mask");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task DynamicInsertCompositeSelectAndLogicalCopyAreConverted()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint pair = b.Array(float4, 2);
			uint index = b.Op(SpirvOp.ConvertFToS, b.Int, b.Op(SpirvOp.CompositeExtract, b.Float, value, 3));
			uint inserted = b.Op(SpirvOp.VectorInsertDynamic, float4, value, b.FloatConstant(2.0f), index);
			uint first = b.Op(SpirvOp.CompositeConstruct, pair, value, inserted);
			uint second = b.Op(SpirvOp.CompositeConstruct, pair, inserted, value);
			uint condition = b.Op(SpirvOp.FOrdGreaterThan, b.Bool, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0), b.FloatConstant(0.5f));
			uint selected = b.Op(SpirvOp.Select, pair, condition, first, second);
			uint copied = b.Op(SpirvOp.CopyLogical, pair, selected);
			return b.Op(SpirvOp.FAdd, float4, b.Op(SpirvOp.CompositeExtract, float4, copied, 0), b.Op(SpirvOp.CompositeExtract, float4, copied, 1));
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task DynamicInsertCompositeSelectAndLogicalCopyComputeTheirValues()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint pair = b.Array(float4, 2);
			uint value = b.Op(SpirvOp.CompositeConstruct, float4, b.FloatConstant(1.0f), b.FloatConstant(2.0f), b.FloatConstant(3.0f), b.FloatConstant(4.0f));
			uint index = b.Op(SpirvOp.ConvertFToS, b.Int, b.FloatConstant(2.0f));
			uint inserted = b.Op(SpirvOp.VectorInsertDynamic, float4, value, b.FloatConstant(9.0f), index);
			uint first = b.Op(SpirvOp.CompositeConstruct, pair, value, inserted);
			uint second = b.Op(SpirvOp.CompositeConstruct, pair, inserted, value);
			uint condition = b.Op(SpirvOp.FOrdGreaterThan, b.Bool, b.FloatConstant(1.0f), b.FloatConstant(0.5f));
			uint selected = b.Op(SpirvOp.Select, pair, condition, first, second);
			uint copied = b.Op(SpirvOp.CopyLogical, pair, selected);
			return b.Op(SpirvOp.CompositeExtract, float4, copied, 1);
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.GetConstantOutput(fragment)).IsEquivalentTo(new float[] { 1, 2, 9, 4 })
			.Because("the selected pair is (value, inserted), and 9 is inserted at index 2");
	}

	[Test]
	[Arguments(0x8u | 0x40u | 0x800u)]
	[Arguments(0x8u | 0x40u | 0x100u | 0x400u | 0x800u)]
	[Arguments(0x8u | 0x100u)]
	public async Task MemoryBarrierAndDemotionAreConverted(uint semantics)
	{
		// DXC's DeviceMemoryBarrier (uniform and image memory), glslang's memoryBarrier() (all memory, which HLSLcc writes),
		// and a barrier on workgroup memory only: a pixel shader can only have DeviceMemoryBarrier.
		VulkanTestPrograms.Result result = Decompile(Fragment((b, value, _) =>
		{
			b.Do(SpirvOp.MemoryBarrier, b.UIntConstant(DeviceScope), b.UIntConstant(semantics));
			uint condition = b.Op(SpirvOp.FOrdLessThan, b.Bool, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0), b.FloatConstant(0.0f));
			uint demote = b.NewId();
			uint merge = b.NewId();
			b.Do(SpirvOp.SelectionMerge, merge, 0);
			b.Do(SpirvOp.BranchConditional, condition, demote, merge);
			b.Label(demote);
			b.Do(SpirvOp.DemoteToHelperInvocation);
			b.Do(SpirvOp.Branch, merge);
			b.Label(merge);
			return value;
		}));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("DeviceMemoryBarrier();");
			await Assert.That(result.Hlsl).DoesNotContain("AllMemoryBarrier");
			await Assert.That(result.Hlsl).DoesNotContain("GroupMemoryBarrier");
			await Assert.That(result.Hlsl).Contains("discard;");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task MemoryBarrierInAVertexStageIsLeftOut()
	{
		// Direct3D's barrier functions are for pixel and compute shaders only.
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint position = b.Location(SpirvStorageClass.Input, float4, 0);
		uint texcoord = b.Location(SpirvStorageClass.Input, float4, 1);
		uint output = b.BuiltIn(SpirvStorageClass.Output, float4, SpirvBuiltIn.Position);
		uint varying = b.Location(SpirvStorageClass.Output, float4, 0, "vs_TEXCOORD0");
		(uint main, _) = b.BeginFunction(b.Void);
		b.Do(SpirvOp.MemoryBarrier, b.UIntConstant(DeviceScope), b.UIntConstant(0x8 | 0x40));
		b.Store(output, b.Load(float4, position));
		b.Store(varying, b.Load(float4, texcoord));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Vertex, main, position, texcoord, output, varying);
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(b.BuildBytes(), Fragment((_, value, _) => value)), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("MemoryBarrier");
			await Assert.That(result.Vertex.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task SpecializationConstantOperationsUseTheDefaultValues()
	{
		VulkanTestPrograms.Result result = Decompile(Fragment((b, _, _) =>
		{
			uint float4 = b.Vector(b.Float, 4);
			uint specialized = b.NewId();
			b.RawType(SpirvOp.SpecConstant, b.Int, specialized, 3);
			uint sum = b.NewId();
			b.RawType(SpirvOp.SpecConstantOp, b.Int, sum, (uint)SpirvOp.IAdd, specialized, b.IntConstant(2));
			uint shifted = b.NewId();
			b.RawType(SpirvOp.SpecConstantOp, b.Int, shifted, (uint)SpirvOp.ShiftLeftLogical, sum, b.IntConstant(1));
			uint value = b.Op(SpirvOp.ConvertSToF, b.Float, shifted);
			return b.Op(SpirvOp.CompositeConstruct, float4, value, value, value, value);
		}));

		await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		(_, DxbcContainer fragment) = VulkanTestPrograms.Compile(result);
		await Assert.That(ShaderRoundTrip.GetConstantOutput(fragment)).IsEquivalentTo(new float[] { 10, 10, 10, 10 }).Because("(3 + 2) << 1");
	}

	private static VulkanTestPrograms.Result Decompile(byte[] fragment, ShaderParameters? parameters = null)
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), fragment), PositionAndTexcoord);
		return VulkanTestPrograms.Decompile(data, parameters ?? new ShaderParameters());
	}

	/// <summary>
	/// A fragment stage that computes its color from the varying with <paramref name="body"/>, which gets the builder, the
	/// loaded varying and the varying's pointer.
	/// </summary>
	private static byte[] Fragment(Func<SpirvBuilder, uint, uint, uint> body)
	{
		return Fragment((b, value, input, _) => body(b, value, input));
	}

	/// <summary>
	/// A fragment stage that computes its color from the varying with <paramref name="body"/>, which can add interface
	/// variables to the list it gets, with the execution mode <paramref name="mode"/> when it is not 0.
	/// </summary>
	private static byte[] Fragment(Func<SpirvBuilder, uint, uint, List<uint>, uint> body, uint mode = 0)
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		List<uint> interfaceIds = [input, target];
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint color = body(b, value, input, interfaceIds);
		b.Store(target, color);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, [.. interfaceIds]);
		if (mode != 0)
		{
			b.ExecutionMode(main, mode);
		}
		return b.BuildBytes();
	}

	/// <summary>
	/// A runtime array of <paramref name="element"/> with an array stride.
	/// </summary>
	private static uint RuntimeArray(SpirvBuilder b, uint element, int stride)
	{
		uint array = b.NewId();
		b.RawType(SpirvOp.TypeRuntimeArray, array, element);
		b.Decorate(array, SpirvDecoration.ArrayStride, (uint)stride);
		return array;
	}

	/// <summary>
	/// A writable storage buffer holding <paramref name="array"/>, in the BufferBlock form glslang and DXC write for Vulkan 1.0.
	/// </summary>
	private static uint StorageBuffer(SpirvBuilder b, uint array, uint set, uint binding)
	{
		uint block = b.Struct(array);
		b.Decorate(block, SpirvDecoration.BufferBlock);
		b.MemberDecorate(block, 0, SpirvDecoration.Offset, 0);
		return b.Resource(block, set, binding, SpirvStorageClass.Uniform);
	}
}
