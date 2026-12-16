using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Subclasses.BufferBindingParameter;
using AssetRipper.SourceGenerated.Subclasses.ConstantBuffer;
using AssetRipper.SourceGenerated.Subclasses.MatrixParameter;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using AssetRipper.SourceGenerated.Subclasses.VectorParameter;
using ConstantBuffer = AssetRipper.ShaderDecompiler.Blobs.ConstantBuffer;

namespace AssetRipper.Export.Tests.ShaderDecompiler.SrpBatcher;

/// <summary>
/// Builds a Unity 2022.3 shader asset with one sub-shader whose passes are compiled from HLSL sources with d3dcompiler_47.
/// </summary>
/// <remarks>
/// Each pass gets a vertex program <c>vert</c> and a fragment program <c>frag</c>. Unity's constant buffer metadata is
/// rebuilt from the reflection data of each program, with only the members the program uses, and stored as the program's
/// common parameters, as Unity 2021.2 and later do.
/// </remarks>
internal static class SrpBatcherShaderBuilder
{
	private static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	/// <summary>
	/// Creates the shader, one pass per source.
	/// </summary>
	public static IShader CreateShader(params string[] passSources)
	{
		return CreateShader(Unity2022, null, null, passSources);
	}

	/// <summary>
	/// Creates the shader for <paramref name="version"/>, one pass per source, compiling sources that include Unity's
	/// libraries with <paramref name="resolver"/> and the defines Unity sets.
	/// </summary>
	/// <param name="version">The Unity version of the asset.</param>
	/// <param name="resolver">The include resolver, or null when no source includes anything.</param>
	/// <param name="renderPipeline">The value of the sub-shader's RenderPipeline tag, or null for none.</param>
	/// <param name="passSources">The source of each pass.</param>
	public static IShader CreateShader(UnityVersion version, UnityIncludeResolver? resolver, string? renderPipeline, params string[] passSources)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(version);
		collection.SetLayout(version, BuildTarget.NoTarget, TransferInstructionFlags.NoTransferInstructionFlags);
		IShader shader = collection.CreateShader();
		ISerializedShader parsedForm = shader.ParsedForm!;
		parsedForm.Name = "Test/SrpBatcher";
		ISerializedSubShader subShader = parsedForm.SubShaders.AddNew();
		if (renderPipeline is not null)
		{
			subShader.Tags.Tags.Add(new Utf8String("RenderPipeline"), new Utf8String(renderPipeline));
		}

		List<byte[]> entries = [];
		foreach (string source in passSources)
		{
			ISerializedPass pass = subShader.Passes.AddNew();
			AddStage(pass, pass.ProgVertex, source, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50, entries, resolver);
			AddStage(pass, pass.ProgFragment, source, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50, entries, resolver);
			pass.ProgramMask = (uint)(ShaderType.Vertex.ToProgramMask() | ShaderType.Fragment.ToProgramMask());
		}

		parsedForm.KeywordFlags = new byte[parsedForm.KeywordNames!.Count];
		byte[] segment = ShaderBlobBuilder.Segment(true, [.. entries]);
		byte[] compressed = ShaderBlobTests.Compress(segment);
		shader.CompressedBlob = compressed;
		shader.Platforms!.Add((uint)GPUPlatform.D3D11);
		shader.Offsets_AssetList_AssetList_UInt32!.AddNew().Add(0);
		shader.CompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)compressed.Length);
		shader.DecompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)segment.Length);
		return shader;
	}

	private static void AddStage(ISerializedPass pass, ISerializedProgram program, string source, string entryPoint, string profile, ShaderGpuProgramType55 type, List<byte[]> entries, UnityIncludeResolver? resolver)
	{
		D3DCompileResult compiled = resolver is null
			? D3DShaderCompiler.Compile(source, entryPoint, profile, [])
			: D3DShaderCompiler.Compile(source, entryPoint, profile, UnityIncludeResolver.GetDirect3D11Defines(profile, []), resolver.Resolve);
		if (!compiled.Success)
		{
			throw new InvalidOperationException($"{compiled.Messages}\n{source}");
		}
		AssetList<SerializedPlayerSubProgram> tier = program.PlayerSubPrograms!.AddNew();
		ISerializedPlayerSubProgram subProgram = tier.AddNew();
		subProgram.BlobIndex = (uint)entries.Count;
		subProgram.GpuProgramType = (sbyte)type;
		// Unity's header before the container: the version and the texture, constant buffer, sampler and UAV counts, and the input primitive.
		entries.Add(ShaderBlobBuilder.SubProgram2021((int)type, [1, 0, 1, 0, 0, 0, .. compiled.Bytecode]));

		ShaderParameters parameters = ShaderRoundTrip.CreateParameters(DxbcContainer.Parse(compiled.Bytecode));
		ISerializedProgramParameters common = program.CommonParameters!;
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			IConstantBuffer serialized = common.ConstantBuffers.AddNew();
			serialized.NameIndex = GetNameIndex(pass, buffer.Name);
			serialized.Size = buffer.Size;
			foreach (ConstantBufferParameter parameter in buffer.Parameters)
			{
				if (parameter.IsMatrix)
				{
					IMatrixParameter matrix = serialized.MatrixParams.AddNew();
					matrix.NameIndex = GetNameIndex(pass, parameter.Name);
					matrix.OffsetInConstantBuffer = parameter.Index;
					matrix.ArraySize = parameter.ArraySize;
					matrix.Type = (sbyte)parameter.Type;
					matrix.RowCount = (sbyte)parameter.Rows;
				}
				else
				{
					IVectorParameter vector = serialized.VectorParams.AddNew();
					vector.NameIndex = GetNameIndex(pass, parameter.Name);
					vector.OffsetInConstantBuffer = parameter.Index;
					vector.ArraySize = parameter.ArraySize;
					vector.Type = (sbyte)parameter.Type;
					vector.Dim = (sbyte)parameter.Columns;
				}
			}
		}
		foreach (BufferBinding binding in parameters.ConstantBufferBindings)
		{
			IBufferBindingParameter serialized = common.ConstantBufferBindings.AddNew();
			serialized.NameIndex = GetNameIndex(pass, binding.Name);
			serialized.Index = binding.Index;
		}
	}

	private static int GetNameIndex(ISerializedPass pass, string name)
	{
		foreach ((Utf8String existing, int index) in pass.NameIndices)
		{
			if (string.Equals(existing.String, name, StringComparison.Ordinal))
			{
				return index;
			}
		}
		int next = pass.NameIndices.Count;
		pass.NameIndices.Add(new Utf8String(name), next);
		return next;
	}
}
