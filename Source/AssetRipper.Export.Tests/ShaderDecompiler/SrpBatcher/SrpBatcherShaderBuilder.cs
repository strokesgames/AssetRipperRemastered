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
	/// The keyword sets of a pass with one variant and no keywords.
	/// </summary>
	private static readonly string[][] NoKeywords = [[]];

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
		return CreateShader(version, resolver, renderPipeline, passSources.Select(s => (s, NoKeywords)).ToArray());
	}

	/// <summary>
	/// Creates the shader for <paramref name="version"/>, one pass per entry of <paramref name="passes"/> with one variant per
	/// keyword set: the pass's source compiled with those keywords defined.
	/// </summary>
	/// <remarks>
	/// The constant buffers of a pass's first variant become the common parameters of its programs, so the variants of a pass
	/// must read the same members.
	/// </remarks>
	/// <param name="version">The Unity version of the asset.</param>
	/// <param name="resolver">The include resolver, or null when no source includes anything.</param>
	/// <param name="renderPipeline">The value of the sub-shader's RenderPipeline tag, or null for none.</param>
	/// <param name="passes">The source and the keyword sets of each pass.</param>
	public static IShader CreateShader(UnityVersion version, UnityIncludeResolver? resolver, string? renderPipeline, params (string Source, string[][] KeywordSets)[] passes)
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
		foreach ((string source, string[][] keywordSets) in passes)
		{
			ISerializedPass pass = subShader.Passes.AddNew();
			for (int i = 0; i < keywordSets.Length; i++)
			{
				Variant variant = new(source, keywordSets[i], resolver, i == 0);
				AddStage(parsedForm, pass, pass.ProgVertex, variant, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50, entries);
				AddStage(parsedForm, pass, pass.ProgFragment, variant, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50, entries);
			}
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

	/// <summary>
	/// One variant of a pass.
	/// </summary>
	/// <param name="Source">The pass's source.</param>
	/// <param name="Keywords">The keywords of the variant, defined when the source is compiled.</param>
	/// <param name="Resolver">The include resolver, or null.</param>
	/// <param name="StoresParameters">Whether the variant's constant buffers become the common parameters of the programs.</param>
	private sealed record class Variant(string Source, string[] Keywords, UnityIncludeResolver? Resolver, bool StoresParameters);

	private static void AddStage(ISerializedShader parsedForm, ISerializedPass pass, ISerializedProgram program, Variant variant, string entryPoint, string profile, ShaderGpuProgramType55 type, List<byte[]> entries)
	{
		D3DCompileResult compiled = variant.Resolver is null
			? D3DShaderCompiler.Compile(variant.Source, entryPoint, profile, variant.Keywords)
			: D3DShaderCompiler.Compile(variant.Source, entryPoint, profile, UnityIncludeResolver.GetDirect3D11Defines(profile, variant.Keywords), variant.Resolver.Resolve);
		if (!compiled.Success)
		{
			throw new InvalidOperationException($"{compiled.Messages}\n{variant.Source}");
		}
		AssetList<SerializedPlayerSubProgram> tier = program.PlayerSubPrograms!.Count > 0 ? program.PlayerSubPrograms[0] : program.PlayerSubPrograms.AddNew();
		ISerializedPlayerSubProgram subProgram = tier.AddNew();
		subProgram.BlobIndex = (uint)entries.Count;
		subProgram.GpuProgramType = (sbyte)type;
		foreach (string keyword in variant.Keywords)
		{
			int index = parsedForm.KeywordNames!.IndexOf(keyword);
			if (index < 0)
			{
				parsedForm.KeywordNames.Add(keyword);
				index = parsedForm.KeywordNames.Count - 1;
			}
			subProgram.KeywordIndices.Add((ushort)index);
		}
		// Unity's header before the container: the version and the texture, constant buffer, sampler and UAV counts, and the input primitive.
		entries.Add(ShaderBlobBuilder.SubProgram2021((int)type, [1, 0, 1, 0, 0, 0, .. compiled.Bytecode], variant.Keywords));
		if (!variant.StoresParameters)
		{
			return;
		}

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
