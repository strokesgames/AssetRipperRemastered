using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;

/// <summary>
/// Rebuilds High Definition Render Pipeline Lit and Unlit graphs (HDRP's <c>HDLitSubTarget</c> and <c>HDUnlitSubTarget</c>).
/// </summary>
/// <remarks>
/// The blackboard and the shared steps are the Universal reconstruction's; the target settings come from the material
/// properties HDRP adds (<see cref="HighDefinitionTargetReader"/>), the passes are HDRP's (<see cref="HighDefinitionPasses"/>),
/// their pipeline state is resolved (<see cref="HighDefinitionPipelineState"/>) and the blocks are read where HDRP writes them
/// (<see cref="HighDefinitionSurfaceExtractor"/>). The graph is written with HDRP's target objects.
/// </remarks>
internal static class HighDefinitionGraphReconstruction
{
	private const string TransparentKeyword = "_SURFACE_TYPE_TRANSPARENT";
	private const string AlphaTestKeyword = "_ALPHATEST_ON";
	private const string DoubleSidedKeyword = "_DOUBLESIDED_ON";

	/// <summary>
	/// Reconstructs a High Definition graph into <paramref name="result"/>.
	/// </summary>
	/// <param name="shader">The shader.</param>
	/// <param name="parsed">Its parsed form.</param>
	/// <param name="kind">The High Definition Lit or Unlit target.</param>
	/// <param name="blob">The blob of <paramref name="platform"/>.</param>
	/// <param name="platform">Direct3D 11 or Vulkan.</param>
	/// <param name="result">Receives the graph, the blocks, the notes and the status.</param>
	public static void Reconstruct(IShader shader, ISerializedShader parsed, GraphTargetKind kind, ShaderPlatformBlob blob, GPUPlatform platform, ShaderGraphReconstructionReport result)
	{
		Dictionary<string, float> defaults = new(StringComparer.Ordinal);
		Dictionary<string, float[]> materialDefaults = new(StringComparer.Ordinal);
		foreach (ISerializedProperty property in parsed.PropInfo.Props)
		{
			defaults.TryAdd(property.Name.String, property.DefValue_0_);
			if (HighDefinitionTargetReader.Injected.Contains(property.Name.String))
			{
				materialDefaults.TryAdd(property.Name.String, [property.DefValue_0_, property.DefValue_1_, property.DefValue_2_, property.DefValue_3_]);
			}
		}
		bool transparent = defaults.GetValueOrDefault("_SurfaceType") != 0;
		bool alphaTest = defaults.GetValueOrDefault("_AlphaCutoffEnable") != 0;
		List<string> preferred = [];
		if (alphaTest)
		{
			preferred.Add(AlphaTestKeyword);
		}
		if (defaults.GetValueOrDefault("_DoubleSidedEnable") != 0)
		{
			preferred.Add(DoubleSidedKeyword);
		}
		List<string> colorPreferred = [.. preferred];
		if (transparent)
		{
			colorPreferred.Add(TransparentKeyword);
		}

		HashSet<string> propertyNames = new(parsed.PropInfo.Props.Select(p => p.Name.String), StringComparer.Ordinal);
		SgExpressionFactory factory = new();
		HighDefinitionPipelineState state = new(factory, materialDefaults);
		GraphProgramLoader loader = new(parsed, blob, platform, shader.Collection.Version, shader.Collection.Platform, factory, propertyNames)
		{
			CameraRelative = true,
			Resolve = state.Apply,
		};
		HighDefinitionPasses passes = new();
		bool lit = kind == GraphTargetKind.HighDefinitionLit;
		passes.Surface = HighDefinitionPasses.Load(loader, HighDefinitionPasses.Find(parsed, lit ? "GBuffer" : "ForwardOnly"), lit ? preferred : colorPreferred, true);
		// With alpha clipping the depth passes discard; HDRP's GBuffer pass then tests depth for equality instead of clipping again.
		passes.Depth = HighDefinitionPasses.Load(loader, HighDefinitionPasses.Find(parsed, lit ? "DepthOnly" : "DepthForwardOnly"), preferred, alphaTest);
		passes.ShadowCaster = HighDefinitionPasses.Load(loader, HighDefinitionPasses.Find(parsed, "ShadowCaster"), preferred, alphaTest);
		if (lit && transparent)
		{
			passes.Forward = HighDefinitionPasses.Load(loader, HighDefinitionPasses.Find(parsed, "Forward"), colorPreferred, true);
		}
		if (passes.Surface is null)
		{
			result.Notes.Add($"Pass {(lit ? "GBuffer" : "ForwardOnly")}: no {(platform == GPUPlatform.Vulkan ? "Vulkan" : "Direct3D 11")} variant.");
		}

		foreach (GraphPassProgram pass in passes.All)
		{
			NoteProblems(pass, result);
		}

		GraphTargetSettings settings = HighDefinitionTargetReader.Read(parsed, kind, loader.Keywords, passes.All.Any(p => p.IsTessellated));
		List<string> propertyNotes = [];
		List<GraphKeyword> keywords = [];
		List<GraphProperty> properties = GraphPropertyReader.Read(parsed, loader.PerMaterialWidths, loader.Keywords, keywords, propertyNotes, HighDefinitionTargetReader.Injected);
		HashSet<string> textureNames = new(properties.Where(p => p.IsTexture).Select(p => p.ReferenceName), StringComparer.Ordinal);

		SurfaceExtractor shared = new(factory, textureNames, settings);
		HighDefinitionSurfaceExtractor extractor = new(factory, shared, settings);
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = extractor.Extract(kind, passes);
		bool unsupportedMaterial = extractor.MaterialFeature > 0;
		if (unsupportedMaterial)
		{
			string material = extractor.MaterialFeature switch
			{
				1 => "Subsurface Scattering",
				2 => "Translucent",
				3 => "Subsurface Scattering with transmission",
				4 => "Anisotropy",
				5 => "Iridescence",
				_ => $"feature {extractor.MaterialFeature.ToString(CultureInfo.InvariantCulture)}",
			};
			result.Notes.Add($"The GBuffer pass encodes the material type {material}; the graph is rebuilt with the Standard material type, without the blocks of that type (such as thickness, transmission or the diffusion profile).");
		}

		(string path, string assetName) = ShaderGraphReconstruction.SplitName(parsed.Name.String);
		result.AssetName = assetName;
		GraphDocument document = new(parsed.Name.String, path, settings);
		document.Properties.AddRange(properties);
		document.Keywords.AddRange(keywords);
		GraphPassSet roles = new();
		roles.Other.AddRange(passes.All);
		ShaderGraphReconstruction.Build(document, factory, blocks, roles, result);
		if (unsupportedMaterial && result.Status is ShaderGraphReconstructionStatus.Nodes or ShaderGraphReconstructionStatus.NodesAndCode)
		{
			result.Status = ShaderGraphReconstructionStatus.Partial;
		}

		result.Properties.AddRange(properties.Select(ShaderGraphReconstruction.Describe));
		result.Properties.AddRange(keywords.Select(k => $"{k.ReferenceName} (\"{k.DisplayName}\"): boolean keyword, default {(k.DefaultOn ? "on" : "off")}"));
		result.Properties.AddRange(propertyNotes);
		result.TargetSettings.AddRange(HighDefinitionTargetReader.Describe(settings));
		result.TargetSettings.AddRange(settings.Notes);
		result.SettingNotes.AddRange(propertyNotes);
		if (keywords.Count > 0)
		{
			result.Notes.Add("The graph's keywords are on the blackboard, but the surface was read from one variant: the values other keyword states compute are not in the graph.");
		}
		result.Notes.Add("HDRP's pipeline state was resolved for an ordinary perspective camera without decals, off-screen rendering or ray tracing.");
	}

	private static void NoteProblems(GraphPassProgram program, ShaderGraphReconstructionReport result)
	{
		foreach (string problem in program.Problems)
		{
			result.Notes.Add($"Pass {program.Name}: {problem}");
		}
		if (program.Fragment?.HasUnsupportedInstructions == true || program.Vertex?.HasUnsupportedInstructions == true)
		{
			result.Notes.Add($"Pass {program.Name} has instructions the converter does not translate; the registers they write keep earlier values, so values that depend on them may be wrong.");
		}
		if (program.Fragment?.HasConditionalReturn == true)
		{
			result.Notes.Add($"Pass {program.Name} returns early under a condition; its outputs may be incomplete.");
		}
	}
}
