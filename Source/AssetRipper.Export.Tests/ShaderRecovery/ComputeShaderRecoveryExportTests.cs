using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.ShaderDecompiler.Compute;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Shaders.Decompilation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Classes.ClassID_937362698;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// Exports in-memory games with a compute shader through <see cref="ExportHandler"/>, with the Decompilation format and without.
/// </summary>
internal class ComputeShaderRecoveryExportTests
{
	private const string ComputeFile = "/output/ExportedProject/Assets/ComputeShader/Pattern.compute";
	private const string AssetFile = "/output/ExportedProject/Assets/ComputeShader/Pattern.asset";
	private const string JsonReport = "/output/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json";
	private const string MarkdownReport = "/output/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.md";
	private const string VfxManagerFile = "/output/ExportedProject/ProjectSettings/VFXManager.asset";

	private const string PatternSource = """
		RWTexture2D<float4> _Result;
		float4 _Color;
		[numthreads(8, 8, 1)]
		void CSPattern(uint3 id : SV_DispatchThreadID)
		{
			_Result[id.xy] = _Color * (float)(id.x & 1u);
		}
		""";

	[Test]
	public async Task DecompiledComputeShaderIsAComputeFileWithAComputeShaderImporter()
	{
		byte[] code = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		VirtualFileSystem fileSystem = Export(CreateGame(collection => ComputeTestShaders.Create(collection, "Pattern", ComputeRenderer.Direct3D11,
			("CSPattern", [new ComputeTestShaders.Program(code, [""], [("_Color", 0, 4, 0)], [("_Result", 0, 2)])], []))), DecompileSettings());
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement root = json.RootElement;
		JsonElement entry = root.GetProperty("computeShaders").EnumerateArray().Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ComputeFile)).Contains("#pragma kernel CSPattern DECOMPILED_KERNEL_0");
			await Assert.That(fileSystem.File.ReadAllText($"{ComputeFile}.meta")).Contains("ComputeShaderImporter:");
			await Assert.That(fileSystem.File.Exists(AssetFile)).IsFalse();
			await Assert.That(entry.GetProperty("name").GetString()).IsEqualTo("Pattern");
			await Assert.That(entry.GetProperty("path").GetString()).IsEqualTo("Assets/ComputeShader/Pattern.compute");
			await Assert.That(entry.GetProperty("output").GetString()).IsEqualTo(nameof(ShaderExportOutput.Decompiled));
			await Assert.That(entry.GetProperty("status").GetString()).IsEqualTo(nameof(DecompilationStatus.Ok));
			await Assert.That(entry.GetProperty("passDetails")[0].GetProperty("kind").GetString()).IsEqualTo("Kernel");
			await Assert.That(root.GetProperty("computeShaderTotals").GetProperty("decompiled").GetInt32()).IsEqualTo(1);
			await Assert.That(root.GetProperty("totals").GetProperty("shaders").GetInt32()).IsEqualTo(0);
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("| Pattern | Assets/ComputeShader/Pattern.compute | D3D11 | 1 | 1 / 1 | Ok | Decompiled |");
		}
	}

	[Test]
	public async Task ComputeShaderWithOnlyVulkanKernelsIsExportedAsAComputeFile()
	{
		VulkanComputeKernels kernel = new();
		uint output = kernel.StorageBuffer("_Out_origX0X", 0, 1, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		kernel.Builder.Store(kernel.Word(output, id, 0), id);
		ComputeTestShaders.Program program = new(kernel.End(function, 8, 8, 1), [""], [], [("_Out", VulkanComputeKernels.ViewBinding(0), -1)]);
		VirtualFileSystem fileSystem = Export(CreateGame(collection => ComputeTestShaders.Create(collection, "Pattern", ComputeRenderer.Vulkan,
			("CSPattern", [program], []))), DecompileSettings());
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement entry = json.RootElement.GetProperty("computeShaders").EnumerateArray().Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ComputeFile)).Contains("// Compute shader decompiled from its Vulkan programs");
			await Assert.That(fileSystem.File.ReadAllText(ComputeFile)).Contains("[numthreads(8, 8, 1)]");
			await Assert.That(fileSystem.File.ReadAllText($"{ComputeFile}.meta")).Contains("ComputeShaderImporter:");
			await Assert.That(fileSystem.File.Exists(AssetFile)).IsFalse();
			await Assert.That(entry.GetProperty("platform").GetString()).IsEqualTo("Vulkan");
			await Assert.That(entry.GetProperty("output").GetString()).IsEqualTo(nameof(ShaderExportOutput.Decompiled));
			await Assert.That(entry.GetProperty("status").GetString()).IsEqualTo(nameof(DecompilationStatus.Ok));
		}
	}

	[Test]
	public async Task ReferencesToTheComputeShaderPointAtTheComputeFile()
	{
		byte[] code = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		VirtualFileSystem fileSystem = Export(CreateGame(collection =>
		{
			IComputeShader shader = ComputeTestShaders.Create(collection, "Pattern", ComputeRenderer.Direct3D11,
				("CSPattern", [new ComputeTestShaders.Program(code, [""], [("_Color", 0, 4, 0)], [("_Result", 0, 2)])], []));
			IVFXManager manager = collection.CreateVFXManager();
			manager.IndirectShaderP = shader;
			return shader;
		}), DecompileSettings());
		string meta = fileSystem.File.ReadAllText($"{ComputeFile}.meta");
		string guid = Regex.Match(meta, "^guid: ([0-9a-f]{32})$", RegexOptions.Multiline).Groups[1].Value;

		using (Assert.Multiple())
		{
			await Assert.That(guid).IsNotEmpty();
			await Assert.That(fileSystem.File.ReadAllText(VfxManagerFile)).Contains($"m_IndirectShader: {{fileID: 7200000, guid: {guid}, type: 3}}");
		}
	}

	[Test]
	public async Task ComputeShaderExportedAsBeforeCountsNoWrittenKernelVariants()
	{
		VirtualFileSystem fileSystem = Export(CreateGame(collection => ComputeTestShaders.Create(collection, "Pattern", ComputeRenderer.Direct3D11,
			("CSBroken", [new ComputeTestShaders.Program([1, 2, 3, 4, 5, 6, 7, 8], [""], [], [])], []))), DecompileSettings());
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement root = json.RootElement;
		JsonElement entry = root.GetProperty("computeShaders").EnumerateArray().Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists(AssetFile)).IsTrue();
			await Assert.That(entry.GetProperty("output").GetString()).IsEqualTo(nameof(ShaderExportOutput.AssetFallback));
			await Assert.That(entry.GetProperty("variantsFound").GetInt32()).IsEqualTo(1);
			await Assert.That(entry.GetProperty("variantsEmitted").GetInt32()).IsEqualTo(0);
			await Assert.That(entry.GetProperty("variantsFailed").GetInt32()).IsEqualTo(0);
			await Assert.That(entry.GetProperty("passDetails")[0].GetProperty("variantsEmitted").GetInt32()).IsEqualTo(0);
			await Assert.That(entry.GetProperty("passDetails")[0].GetProperty("status").GetString()).IsEqualTo(nameof(DecompilationStatus.Failed));
			await Assert.That(root.GetProperty("computeShaderTotals").GetProperty("variantsEmitted").GetInt32()).IsEqualTo(0);
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("Kernel variants written / found: 0 / 1.");
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("| Pattern |  | D3D11 | 1 | 0 / 1 | Failed | AssetFallback |");
		}
	}

	[Test]
	public async Task ComputeShaderThatCannotBeDecompiledIsExportedAsBefore()
	{
		VirtualFileSystem fileSystem = Export(CreateGame(EmptyShader), DecompileSettings());
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement entry = json.RootElement.GetProperty("computeShaders").EnumerateArray().Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists(AssetFile)).IsTrue();
			await Assert.That(fileSystem.File.Exists(ComputeFile)).IsFalse();
			await Assert.That(entry.GetProperty("output").GetString()).IsEqualTo(nameof(ShaderExportOutput.AssetFallback));
			await Assert.That(entry.GetProperty("status").GetString()).IsEqualTo(nameof(DecompilationStatus.Failed));
			await Assert.That(entry.GetProperty("reasons")[0].GetString()).IsEqualTo("The compute shader has no compiled kernels.");
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("## Compute shaders");
		}
	}

	[Test]
	public async Task WithAnotherFormatComputeShadersAreExportedAsBefore()
	{
		VirtualFileSystem fileSystem = Export(CreateGame(EmptyShader), new FullConfiguration());

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists(AssetFile)).IsTrue();
			await Assert.That(fileSystem.File.Exists(ComputeFile)).IsFalse();
			await Assert.That(fileSystem.Directory.Exists("/output/AuxiliaryFiles/ShaderRecovery")).IsFalse();
		}
	}

	[Test]
	public async Task DecompilerExceptionsFallBackToTheAsset()
	{
		ShaderRecoveryReport report = new(ComputeTestShaders.Version, ShaderExportMode.Decompile, false, null);
		DecompiledComputeShaderExporter exporter = new(report, _ => throw new InvalidDataException("broken kernel"));
		IComputeShader shader = EmptyShader(AssetCreator.CreateCollection(ComputeTestShaders.Version));

		bool created = exporter.TryCreateCollection(shader, out IExportCollection? collection);
		ShaderRecoveryEntry entry = report.GetComputeShaderEntries().Single();

		using (Assert.Multiple())
		{
			await Assert.That(created).IsFalse();
			await Assert.That(collection).IsNull();
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.AssetFallback);
			await Assert.That(entry.Reasons.Single()).IsEqualTo("The decompiler failed: InvalidDataException: broken kernel");
			await Assert.That(SkipReport.ForExport(shader).GetItems().Single().Reason).IsEqualTo("broken kernel");
		}
	}

	private static IComputeShader EmptyShader(ProcessedAssetCollection collection)
	{
		IComputeShader shader = collection.CreateComputeShader();
		shader.Name = "Pattern";
		return shader;
	}

	private static FullConfiguration DecompileSettings()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.ShaderExportMode = ShaderExportMode.Decompile;
		return settings;
	}

	private static GameData CreateGame(Func<ProcessedAssetCollection, IComputeShader> create)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(ComputeTestShaders.Version);
		create(collection);
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private static VirtualFileSystem Export(GameData game, FullConfiguration settings)
	{
		VirtualFileSystem fileSystem = new();
		new ExportHandler(settings).Export(game, "output", fileSystem);
		return fileSystem;
	}
}
