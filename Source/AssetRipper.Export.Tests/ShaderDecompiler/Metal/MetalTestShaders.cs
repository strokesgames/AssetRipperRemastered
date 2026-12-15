using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Builds 2022.3 shader assets whose one pass has Metal programs, as Unity stores them for iOS and macOS builds.
/// </summary>
internal static class MetalTestShaders
{
	/// <summary>
	/// The Unity version of the shaders.
	/// </summary>
	public static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	/// <summary>
	/// A vertex function that passes a position and one texture coordinate through.
	/// </summary>
	public const string PassThroughVertex = MetalTranslation.Header + """
		struct Mtl_VertexIn
		{
		    float4 POSITION0 [[ attribute(0) ]] ;
		    float2 TEXCOORD0 [[ attribute(1) ]] ;
		};
		struct Mtl_VertexOut
		{
		    float4 mtl_Position [[ position, invariant ]];
		    float2 TEXCOORD0 [[ user(TEXCOORD0) ]];
		};
		vertex Mtl_VertexOut xlatMtlMain(Mtl_VertexIn input [[ stage_in ]])
		{
		    Mtl_VertexOut output;
		    output.mtl_Position = input.POSITION0;
		    output.TEXCOORD0.xy = input.TEXCOORD0.xy;
		    return output;
		}
		""";

	/// <summary>
	/// A fragment function that reads the texture coordinate of <see cref="PassThroughVertex"/>.
	/// </summary>
	/// <param name="parameters">Entry function parameters before the stage input, each ending in a comma.</param>
	/// <param name="body">The statements between the output declaration and the return.</param>
	/// <param name="declarations">Program-scope declarations before the entry function.</param>
	public static string Fragment(string parameters, string body, string declarations = "")
	{
		return MetalTranslation.Header + $$"""
			{{declarations}}
			struct Mtl_FragmentIn
			{
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    {{parameters}}
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			{{body}}
			    return output;
			}
			""";
	}

	/// <summary>
	/// Creates a shader with one pass whose programs are <paramref name="programs"/>, each in the blob entry of its index.
	/// </summary>
	/// <param name="buildTarget">The build target of the asset collection.</param>
	/// <param name="programs">The stage, MSL source and keywords of each sub-program.</param>
	/// <param name="normalMaps">Texture properties to declare with the [Normal] flag.</param>
	public static IShader CreateShader(BuildTarget buildTarget, IReadOnlyList<(ShaderType Stage, string Source, string[] Keywords)> programs, params string[] normalMaps)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2022);
		collection.SetLayout(Unity2022, buildTarget, TransferInstructionFlags.NoTransferInstructionFlags);
		IShader shader = collection.CreateShader();
		ISerializedShader parsedForm = shader.ParsedForm!;
		parsedForm.Name = "Test/Metal";
		foreach (string normalMap in normalMaps)
		{
			ISerializedProperty property = parsedForm.PropInfo.Props.AddNew();
			property.Name = normalMap;
			property.Description = normalMap;
			property.Type = (int)SerializedPropertyType.Texture;
			property.Flags = (uint)SerializedPropertyFlag.Normal;
		}
		ISerializedSubShader subShader = parsedForm.SubShaders.AddNew();
		ISerializedPass pass = subShader.Passes.AddNew();
		int programMask = 0;
		foreach ((ShaderType stage, string _, string[] _) in programs)
		{
			programMask |= stage.ToProgramMask();
		}
		pass.ProgramMask = (uint)programMask;

		List<byte[]> entries = [];
		for (int i = 0; i < programs.Count; i++)
		{
			(ShaderType stage, string source, string[] keywords) = programs[i];
			ISerializedProgram program = stage switch
			{
				ShaderType.Vertex => pass.ProgVertex,
				ShaderType.Fragment => pass.ProgFragment,
				ShaderType.Hull => pass.ProgHull,
				_ => throw new ArgumentOutOfRangeException(nameof(programs)),
			};
			AssetList<SerializedPlayerSubProgram> tier = program.PlayerSubPrograms!.Count == 0 ? program.PlayerSubPrograms.AddNew() : program.PlayerSubPrograms[0];
			ISerializedPlayerSubProgram subProgram = tier.AddNew();
			subProgram.BlobIndex = (uint)i;
			ShaderGpuProgramType55 programType = stage == ShaderType.Fragment ? ShaderGpuProgramType55.MetalFS : ShaderGpuProgramType55.MetalVS;
			subProgram.GpuProgramType = (sbyte)programType;
			foreach (string keyword in keywords)
			{
				int index = parsedForm.KeywordNames!.IndexOf(keyword);
				if (index < 0)
				{
					parsedForm.KeywordNames.Add(keyword);
					index = parsedForm.KeywordNames.Count - 1;
				}
				subProgram.KeywordIndices.Add((ushort)index);
			}
			entries.Add(ShaderBlobBuilder.SubProgram2021((int)programType, MetalTranslation.CreateProgramData("xlatMtlMain", source), keywords));
		}

		parsedForm.KeywordFlags = new byte[parsedForm.KeywordNames!.Count];
		byte[] segment = ShaderBlobBuilder.Segment(true, [.. entries]);
		byte[] compressed = ShaderBlobTests.Compress(segment);
		shader.CompressedBlob = compressed;
		shader.Platforms!.Add((uint)GPUPlatform.Metal);
		shader.Offsets_AssetList_AssetList_UInt32!.AddNew().Add(0);
		shader.CompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)compressed.Length);
		shader.DecompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)segment.Length);
		return shader;
	}
}
