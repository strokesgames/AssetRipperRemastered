using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Builds Unity Vulkan sub-programs from SPIR-V modules and runs them through the decompiler and the compiler.
/// </summary>
internal static class VulkanTestPrograms
{
	public static readonly UnityVersion Unity6 = new(6000, 0, 79);

	/// <summary>
	/// The Unity binding number of a vertex stage resource.
	/// </summary>
	public static int VertexBinding(int set, int binding)
	{
		return (0x04 << 24) | (set << 16) | binding;
	}

	/// <summary>
	/// The Unity binding number of a fragment stage resource.
	/// </summary>
	public static int FragmentBinding(int set, int binding)
	{
		return (0x08 << 24) | (set << 16) | binding;
	}

	/// <summary>
	/// The program data Unity stores: a header word, six stage slots and the stages, the fragment stage first as Unity
	/// writes them, and an optional geometry stage last.
	/// </summary>
	public static byte[] ProgramData(byte[]? vertex, byte[]? fragment, int slotCount = 6, byte[]? geometry = null)
	{
		int tableEnd = 4 + slotCount * 8;
		byte[] header = new byte[16];
		int fragmentOffset = tableEnd + header.Length;
		int vertexOffset = fragmentOffset + (fragment?.Length ?? 0);
		int geometryOffset = vertexOffset + (vertex?.Length ?? 0);
		ShaderBlobBuilder builder = new();
		builder.Int(0x02000060);
		for (int slot = 0; slot < slotCount; slot++)
		{
			(int offset, int size) = slot switch
			{
				0 when vertex is not null => (vertexOffset, vertex.Length),
				1 when fragment is not null => (fragmentOffset, fragment.Length),
				4 when geometry is not null => (geometryOffset, geometry.Length),
				_ => (0, 0),
			};
			builder.Int(offset).Int(size);
		}
		builder.Bytes(header);
		if (fragment is not null)
		{
			builder.Bytes(fragment);
		}
		if (vertex is not null)
		{
			builder.Bytes(vertex);
		}
		if (geometry is not null)
		{
			builder.Bytes(geometry);
		}
		return builder.ToArray();
	}

	/// <summary>
	/// A sub-program entry of a Unity 2021.2 or later blob holding <paramref name="programData"/>, read back as the decompiler reads it.
	/// </summary>
	public static ShaderSubProgramData SubProgram(byte[] programData, params (uint Source, VertexComponent Target)[] channels)
	{
		ShaderBlobBuilder builder = new ShaderBlobBuilder()
			.Int(202012090)
			.Int(25)
			.Int(10).Int(2).Int(0).Int(3)
			.Strings()
			.ByteArray(programData)
			.Int(0)
			.Int(channels.Length);
		foreach ((uint source, VertexComponent target) in channels)
		{
			builder.Int((int)source).Int((int)target);
		}
		return ShaderSubProgramData.Read(new ShaderBlobReader(builder.ToArray()), Unity6);
	}

	/// <summary>
	/// The decompiled stages of a program and the HLSL written from them.
	/// </summary>
	public sealed record class Result(Dx11ConvertedProgram Vertex, StageReport VertexReport, Dx11ConvertedProgram Fragment, StageReport FragmentReport, string Hlsl);

	/// <summary>
	/// Decompiles both stages and writes them as one HLSL program.
	/// </summary>
	/// <param name="data">The sub-program.</param>
	/// <param name="parameters">Unity's parameters of the sub-program.</param>
	/// <param name="normalMapTextures">The textures sampled as normal maps in RGB form, or null for none.</param>
	public static Result Decompile(ShaderSubProgramData data, ShaderParameters parameters, IReadOnlyCollection<string>? normalMapTextures = null)
	{
		StageReport vertexReport = new("Vertex", "SPIRV", 0);
		StageReport fragmentReport = new("Fragment", "SPIRV", 0);
		Dx11ConvertedProgram vertex = VulkanProgramConverter.Convert(data, parameters, Unity6, ShaderType.Vertex, vertexReport, normalMapTextures);
		Dx11ConvertedProgram fragment = VulkanProgramConverter.Convert(data, parameters, Unity6, ShaderType.Fragment, fragmentReport, normalMapTextures);
		string hlsl = ShaderRoundTrip.Write(vertex.Program, vertex.Parameters, fragment.Program, fragment.Parameters);
		return new Result(vertex, vertexReport, fragment, fragmentReport, hlsl);
	}

	/// <summary>
	/// Compiles both entry points of the HLSL with the profiles the decompiler chose. Skips off Windows.
	/// </summary>
	public static (DxbcContainer Vertex, DxbcContainer Fragment) Compile(Result result)
	{
		DxbcContainer vertex = ShaderRoundTrip.Compile(result.Hlsl, result.VertexReport.EntryPoint, result.VertexReport.Profile);
		DxbcContainer fragment = ShaderRoundTrip.Compile(result.Hlsl, result.FragmentReport.EntryPoint, result.FragmentReport.Profile);
		return (vertex, fragment);
	}

	/// <summary>
	/// An unlit textured shader in the form HLSLcc and glslang give it: a vertex stage that transforms the position by two
	/// matrices stored as vec4 arrays, passes the scaled UV on and flips Y at the end, and a fragment stage that multiplies a
	/// texture sample by a color.
	/// </summary>
	public static (byte[] Vertex, byte[] Fragment) UnlitTextured()
	{
		return (UnlitVertex(), UnlitFragment());
	}

	/// <summary>
	/// The parameters Unity records for <see cref="UnlitTextured"/>: per-stage globals and a combined image sampler.
	/// </summary>
	public static ShaderParameters UnlitParameters()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("VGlobals3940265687", 144, false,
		[
			new ConstantBufferParameter("unity_ObjectToWorld", ShaderParamType.Float, 4, 4, true, 0, 0),
			new ConstantBufferParameter("unity_MatrixVP", ShaderParamType.Float, 4, 4, true, 0, 64),
			new ConstantBufferParameter("_MainTex_ST", ShaderParamType.Float, 1, 4, false, 0, 128),
		], []));
		parameters.ConstantBuffers.Add(new ConstantBuffer("PGlobals3940265687", 16, false,
		[
			new ConstantBufferParameter("_Color", ShaderParamType.Float, 1, 4, false, 0, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("VGlobals3940265687", VertexBinding(1, 1), 0));
		parameters.ConstantBufferBindings.Add(new BufferBinding("PGlobals3940265687", FragmentBinding(1, 0), 0));
		parameters.Textures.Add(new TextureParameter("_MainTex", FragmentBinding(0, 0), -1, false, 2));
		return parameters;
	}

	private static byte[] UnlitVertex()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint float2 = b.Vector(b.Float, 2);
		uint rows = b.Array(float4, 4, 16);
		(uint globals, _) = b.UniformBlock(1, 1, (rows, 0), (rows, 64), (float4, 128));
		uint position = b.Location(SpirvStorageClass.Input, float4, 0);
		uint uv = b.Location(SpirvStorageClass.Input, float2, 1);
		uint perVertex = b.Struct(float4, b.Float);
		b.MemberDecorate(perVertex, 0, SpirvDecoration.BuiltIn, (uint)SpirvBuiltIn.Position);
		b.MemberDecorate(perVertex, 1, SpirvDecoration.BuiltIn, (uint)SpirvBuiltIn.PointSize);
		b.Decorate(perVertex, SpirvDecoration.Block);
		uint output = b.Variable(SpirvStorageClass.Output, perVertex);
		uint uvOut = b.Location(SpirvStorageClass.Output, float2, 0, "vs_TEXCOORD0");
		uint zero = b.IntConstant(0);
		uint one = b.IntConstant(1);
		uint two = b.IntConstant(2);
		uint three = b.IntConstant(3);
		uint yLane = b.UIntConstant(1);

		(uint main, _) = b.BeginFunction(b.Void);
		uint p = b.Load(float4, position);
		uint world = Transform(b, float4, globals, zero, p, [zero, one, two, three], true);
		uint clip = Transform(b, float4, globals, one, world, [zero, one, two, three], false);
		b.Store(b.Chain(SpirvStorageClass.Output, float4, output, zero), clip);
		uint st = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, globals, two));
		uint scale = b.Op(SpirvOp.VectorShuffle, float2, st, st, 0, 1);
		uint offset = b.Op(SpirvOp.VectorShuffle, float2, st, st, 2, 3);
		uint scaled = b.Op(SpirvOp.FMul, float2, b.Load(float2, uv), scale);
		b.Store(uvOut, b.Op(SpirvOp.FAdd, float2, scaled, offset));
		uint y = b.Load(b.Float, b.Chain(SpirvStorageClass.Output, b.Float, output, zero, yLane));
		b.Store(b.Chain(SpirvStorageClass.Output, b.Float, output, zero, yLane), b.Op(SpirvOp.FNegate, b.Float, y));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Vertex, main, position, uv, output, uvOut);
		return SmolvEncoder.Encode(b.Build());
	}

	/// <summary>
	/// Row 0 * v.x + row 1 * v.y + row 2 * v.z + row 3 (times v.w unless <paramref name="affine"/>), reading the rows of a
	/// matrix stored as a vec4 array.
	/// </summary>
	private static uint Transform(SpirvBuilder b, uint float4, uint globals, uint member, uint vector, uint[] rows, bool affine)
	{
		uint result = 0;
		for (int i = 0; i < 4; i++)
		{
			uint row = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, globals, member, rows[i]));
			uint term = affine && i == 3 ? row : b.Op(SpirvOp.FMul, float4, row, b.Op(SpirvOp.VectorShuffle, float4, vector, vector, (uint)i, (uint)i, (uint)i, (uint)i));
			result = i == 0 ? term : b.Op(SpirvOp.FAdd, float4, result, term);
		}
		return result;
	}

	private static byte[] UnlitFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint float2 = b.Vector(b.Float, 2);
		uint sampledImage = b.SampledImage(b.Image(b.Float, SpirvDim.Dim2D));
		uint texture = b.Resource(sampledImage, 0, 0);
		(uint globals, _) = b.UniformBlock(1, 0, (float4, 0));
		uint uv = b.Location(SpirvStorageClass.Input, float2, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint sample = b.Op(SpirvOp.ImageSampleImplicitLod, float4, b.Load(sampledImage, texture), b.Load(float2, uv));
		uint color = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, globals, b.IntConstant(0)));
		b.Store(target, b.Op(SpirvOp.FMul, float4, sample, color));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, uv, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// A pass-through vertex stage that writes the position and one vec4 varying, for fragment stage tests.
	/// </summary>
	public static byte[] PassThroughVertex()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint position = b.Location(SpirvStorageClass.Input, float4, 0);
		uint texcoord = b.Location(SpirvStorageClass.Input, float4, 1);
		uint output = b.BuiltIn(SpirvStorageClass.Output, float4, SpirvBuiltIn.Position);
		uint varying = b.Location(SpirvStorageClass.Output, float4, 0, "vs_TEXCOORD0");
		(uint main, _) = b.BeginFunction(b.Void);
		b.Store(output, b.Load(float4, position));
		b.Store(varying, b.Load(float4, texcoord));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Vertex, main, position, texcoord, output, varying);
		return b.BuildBytes();
	}

	/// <summary>
	/// A fragment stage that writes the varying to two render targets and to a storage image at set 0, binding 1.
	/// </summary>
	/// <remarks>
	/// A pixel shader's unordered access views share their slots with the render targets, so u0 and u1 are taken.
	/// </remarks>
	public static byte[] TwoTargetsAndAStorageImageFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint int2 = b.Vector(b.Int, 2);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint first = b.Location(SpirvStorageClass.Output, float4, 0);
		uint second = b.Location(SpirvStorageClass.Output, float4, 1);
		uint imageType = b.NewId();
		b.RawType(SpirvOp.TypeImage, imageType, b.Float, (uint)SpirvDim.Dim2D, 0, 0, 0, 2, 1);
		uint image = b.Resource(imageType, 0, 1);
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint coordinates = b.Op(SpirvOp.ConvertFToS, int2, b.Op(SpirvOp.VectorShuffle, b.Vector(b.Float, 2), value, value, 0, 1));
		b.Do(SpirvOp.ImageWrite, b.Load(imageType, image), coordinates, value);
		b.Store(first, value);
		b.Store(second, value);
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, first, second);
		return b.BuildBytes();
	}
}
