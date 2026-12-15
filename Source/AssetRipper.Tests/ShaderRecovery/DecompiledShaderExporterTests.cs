using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Shaders.Decompilation;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using ShaderGraphDetector = AssetRipper.ShaderDecompiler.ShaderGraph.ShaderGraphDetector;
using UniversalShaderGraphReconstructor = AssetRipper.ShaderDecompiler.ShaderGraph.UniversalShaderGraphReconstructor;

namespace AssetRipper.Tests.ShaderRecovery;

/// <summary>
/// Calls <see cref="DecompiledShaderExporter"/> directly with fake decompiler results.
/// </summary>
internal class DecompiledShaderExporterTests
{
	private const string ShaderPath = "/project/Assets/Shader/Example.shader";
	private const string DecompiledText = "Shader \"Custom/Example\" {\n\tSubShader {\n\t}\n}\n";
	private static readonly UnityVersion Version = new(2022, 3, 62);

	[Test]
	public async Task DecompiledTextIsWrittenWhenDecompilationSucceeds()
	{
		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, bool exported) = Export(CreateShader(), _ => Result(DecompilationStatus.Ok, DecompiledText));

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText);
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Decompiled);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(entry.Name).IsEqualTo("Custom/Example");
			await Assert.That(entry.Platform).IsEqualTo("D3D11");
			await Assert.That(entry.Passes.Count).IsEqualTo(1);
			await Assert.That(entry.VariantsEmitted).IsEqualTo(2);
		}
	}

	[Test]
	public async Task FailedDecompilationFallsBackToTheDummyShader()
	{
		ShaderDecompilationResult failed = Result(DecompilationStatus.Failed, DecompiledText);
		failed.Reasons.Add("The shader has no programs for a supported platform.");

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, bool exported) = Export(CreateShader(), _ => failed);
		string text = fileSystem.File.ReadAllText(ShaderPath);

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(text).Contains("//DummyShaderTextExporter");
			await Assert.That(text).StartsWith("Shader \"Custom/Example\"");
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.DummyFallback);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(entry.Reasons).Contains("The shader has no programs for a supported platform.");
		}
	}

	[Test]
	public async Task FailedShaderNamesTheMostCommonPassReason()
	{
		ShaderDecompilationResult failed = Result(DecompilationStatus.Failed, DecompiledText);
		PassReport pass = failed.Passes[0];
		pass.Status = DecompilationStatus.Failed;
		foreach (VariantReport variant in pass.Variants)
		{
			variant.Status = DecompilationStatus.Failed;
			StageReport stage = new("Vertex", "DX11VertexSM50", 0);
			stage.Status = DecompilationStatus.Failed;
			stage.Reasons.Add("DxbcException: The container holds a DXIL (Shader Model 6) program, which is not supported.");
			variant.Stages.Add(stage);
		}

		(_, ShaderRecoveryEntry entry, _) = Export(CreateShader(), _ => failed);

		await Assert.That(entry.Reasons.Single()).IsEqualTo("No pass could be decompiled. Most common reason: Vertex: DxbcException: The container holds a DXIL (Shader Model 6) program, which is not supported.");
	}

	[Test]
	public async Task DecompilerExceptionFallsBackToTheDummyShader()
	{
		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, bool exported) = Export(CreateShader(), _ => throw new InvalidDataException("broken blob"));

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).Contains("//DummyShaderTextExporter");
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.DummyFallback);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(entry.Reasons.Single()).IsEqualTo("The decompiler failed: InvalidDataException: broken blob");
		}
	}

	[Test]
	public async Task EmptyTextFallsBackToTheDummyShader()
	{
		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(CreateShader(), _ => Result(DecompilationStatus.Ok, ""));

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).Contains("//DummyShaderTextExporter");
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.DummyFallback);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Failed).Because("an empty decompilation must never be reported as a success");
			await Assert.That(entry.Reasons).Contains("The decompiler wrote no ShaderLab.");
		}
	}

	[Test]
	public async Task PartialShaderIsExportedDecompiledAndReportedAsPartial()
	{
		ShaderDecompilationResult partial = Result(DecompilationStatus.Partial, DecompiledText);
		PassReport pass = partial.Passes[0];
		pass.Status = DecompilationStatus.Partial;
		pass.UnsupportedStages.Add("Geometry");
		VariantReport variant = pass.Variants[1];
		variant.Status = DecompilationStatus.Failed;
		StageReport stage = new("Fragment", "DX11PixelSM50", 3);
		stage.Status = DecompilationStatus.Failed;
		stage.Reasons.Add("DxbcException: The container holds a DXIL (Shader Model N) program, which is not supported.");
		variant.Stages.Add(stage);

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(CreateShader(), _ => partial);
		ShaderRecoveryPass reported = entry.Passes.Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText);
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Decompiled);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(reported.VariantsFailed).IsEqualTo(1);
			await Assert.That(reported.UnsupportedStages).Contains("Geometry");
			await Assert.That(reported.Reasons.Single().Reason).IsEqualTo("Fragment: DxbcException: The container holds a DXIL (Shader Model N) program, which is not supported.");
		}
	}

	[Test]
	public async Task ShaderWithoutPassesIsReportedAsNothingToDecompile()
	{
		ShaderDecompilationResult empty = Result(DecompilationStatus.Ok, DecompiledText);
		empty.Passes.Clear();

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(CreateShader(), _ => empty);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText);
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Decompiled);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Skipped).Because("a shader without programs must not count as a complete decompilation");
		}
	}

	[Test]
	public async Task ProjectsBeforeUnity56GetTheDummyShader()
	{
		int calls = 0;
		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(CreateShader(new UnityVersion(5, 5, 6)), _ =>
		{
			calls++;
			return Result(DecompilationStatus.Ok, DecompiledText);
		}, new UnityVersion(5, 5, 6));

		using (Assert.Multiple())
		{
			await Assert.That(calls).IsEqualTo(0);
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).Contains("//DummyShaderTextExporter");
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.DummyFallback);
			await Assert.That(entry.Reasons.Single()).Contains("Unity 5.6");
		}
	}

	[Test]
	public async Task ShaderWithSourceTextIsWrittenAsItIs()
	{
		const string Source = "Shader \"Legacy/Source\" { SubShader { Pass { Color (1,1,1,1) } } }";
		IShader shader = AssetCreator.CreateCollection(new UnityVersion(5, 4, 6)).CreateShader();
		shader.Script = Source;
		int calls = 0;

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ =>
		{
			calls++;
			return Result(DecompilationStatus.Ok, DecompiledText);
		}, new UnityVersion(5, 4, 6));

		using (Assert.Multiple())
		{
			await Assert.That(calls).IsEqualTo(0);
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(Source);
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Source);
			await Assert.That(entry.Status).IsEqualTo(DecompilationStatus.Skipped);
		}
	}

	[Test]
	public async Task ShaderGraphCandidateIsReportedUnavailableWithoutAReconstructor()
	{
		IShader shader = CreateShader();
		AddShaderGraphTags(shader);

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true);

		using (Assert.Multiple())
		{
			await Assert.That(entry.ShaderGraph).IsNotNull();
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Unavailable);
			await Assert.That(entry.ShaderGraph.TargetId).IsEqualTo("UniversalLitSubTarget");
			await Assert.That(fileSystem.File.Exists("/project/Assets/Shader/Example (Reconstructed).shadergraph")).IsFalse();
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Decompiled);
		}
	}

	[Test]
	public async Task OrdinaryShaderGetsNoShaderGraphEntryWithoutAReconstructor()
	{
		(_, ShaderRecoveryEntry entry, _) = Export(CreateShader(), _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true);

		await Assert.That(entry.ShaderGraph).IsNull();
	}

	[Test]
	public async Task ReconstructedShaderGraphIsWrittenNextToTheShader()
	{
		IShader shader = CreateShader();
		AddShaderGraphTags(shader);
		FakeShaderGraphReconstructor reconstructor = new(() => FakeShaderGraphReconstructor.Graph(DecompilationStatus.Partial, "{ \"m_Type\": \"UnityEditor.ShaderGraph.GraphData\" }"));

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true, reconstructor: reconstructor);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText("/project/Assets/Shader/Example (Reconstructed).shadergraph")).Contains("GraphData");
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText).Because("the decompiled shader stays the asset that materials reference");
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Partial);
			await Assert.That(entry.ShaderGraph.FilePath).IsEqualTo("/project/Assets/Shader/Example (Reconstructed).shadergraph");
			await Assert.That(reconstructor.Origins.Single()?.Evidence).IsEqualTo("ShaderGraphShader tag");
		}
	}

	[Test]
	public async Task ShaderGraphReconstructorFailureKeepsTheDecompiledShader()
	{
		IShader shader = CreateShader();
		AddShaderGraphTags(shader);
		FakeShaderGraphReconstructor reconstructor = new(() => throw new NotSupportedException("custom function node"));

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, bool exported) = Export(shader, _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true, reconstructor: reconstructor);

		using (Assert.Multiple())
		{
			await Assert.That(exported).IsTrue();
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText);
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Failed);
			await Assert.That(entry.ShaderGraph.Reasons.Single()).IsEqualTo("The reconstructor failed: NotSupportedException: custom function node");
			await Assert.That(fileSystem.File.Exists("/project/Assets/Shader/Example (Reconstructed).shadergraph")).IsFalse();
		}
	}

	[Test]
	public async Task EmptyShaderGraphIsReportedAsFailedAndNotWritten()
	{
		IShader shader = CreateShader();
		AddShaderGraphTags(shader);
		FakeShaderGraphReconstructor reconstructor = new(() => FakeShaderGraphReconstructor.Graph(DecompilationStatus.Ok, ""));

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true, reconstructor: reconstructor);

		using (Assert.Multiple())
		{
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Failed);
			await Assert.That(fileSystem.File.Exists("/project/Assets/Shader/Example (Reconstructed).shadergraph")).IsFalse();
		}
	}

	[Test]
	public async Task ShaderFromAnotherEditorWithShaderGraphsMaterialEditorIsListedButNotReconstructed()
	{
		// Amplify Shader Editor's URP shaders copy Shader Graph's material editor and fallback but name their passes differently.
		IShader shader = CreateShader();
		shader.ParsedForm!.CustomEditorName = "UnityEditor.ShaderGraphUnlitGUI";
		shader.ParsedForm.FallbackName = "Hidden/Shader Graph/FallbackError";
		ISerializedSubShader subShader = shader.ParsedForm.SubShaders.AddNew();
		subShader.Tags.Tags.Add("RenderPipeline", "UniversalPipeline");
		subShader.Tags.Tags.Add("UniversalMaterialType", "Unlit");
		foreach (string pass in (string[])["Forward", "DepthOnly", "DepthNormals", "ShadowCaster"])
		{
			subShader.Passes.AddNew().State.Name = pass;
		}

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ => Result(DecompilationStatus.Ok, DecompiledText), reconstructShaderGraphs: true, reconstructor: new UniversalShaderGraphReconstructor());

		using (Assert.Multiple())
		{
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Failed);
			await Assert.That(entry.ShaderGraph.Evidence).IsEqualTo("material editor UnityEditor.ShaderGraphUnlitGUI");
			await Assert.That(entry.ShaderGraph.TargetId).IsEmpty().Because("the Universal tags are not taken as the target of a graph nothing else confirms");
			await Assert.That(entry.ShaderGraph.Reasons[0]).IsEqualTo(ShaderGraphDetector.UnconfirmedEditorReason);
			await Assert.That(entry.ShaderGraph.FilePath).IsEmpty();
			await Assert.That(fileSystem.File.Exists("/project/Assets/Shader/Example (Reconstructed).shadergraph")).IsFalse();
			await Assert.That(fileSystem.File.ReadAllText(ShaderPath)).IsEqualTo(DecompiledText);
		}
	}

	[Test]
	public async Task OrdinaryShaderThatWasNotDecompiledGetsNoShaderGraphEntry()
	{
		FakeShaderGraphReconstructor reconstructor = new(() => FakeShaderGraphReconstructor.Graph(DecompilationStatus.Skipped, ""));

		(_, ShaderRecoveryEntry failed, _) = Export(CreateShader(), _ => throw new InvalidDataException("broken blob"), reconstructShaderGraphs: true, reconstructor: reconstructor);
		(_, ShaderRecoveryEntry tooOld, _) = Export(CreateShader(new UnityVersion(5, 5, 6)), _ => Result(DecompilationStatus.Ok, DecompiledText), new UnityVersion(5, 5, 6), reconstructShaderGraphs: true, reconstructor: reconstructor);

		using (Assert.Multiple())
		{
			await Assert.That(failed.ShaderGraph).IsNull().Because("a shader without Shader Graph evidence is not a failed Shader Graph");
			await Assert.That(tooOld.ShaderGraph).IsNull();
			await Assert.That(reconstructor.Origins).IsEmpty();
		}
	}

	[Test]
	public async Task ShaderGraphOfAShaderThatWasNotDecompiledIsStillReconstructed()
	{
		IShader shader = CreateShader();
		AddShaderGraphTags(shader);
		FakeShaderGraphReconstructor reconstructor = new(() => FakeShaderGraphReconstructor.Graph(DecompilationStatus.Ok, "{ \"m_Type\": \"UnityEditor.ShaderGraph.GraphData\" }"));

		(VirtualFileSystem fileSystem, ShaderRecoveryEntry entry, _) = Export(shader, _ => throw new InvalidDataException("broken blob"), reconstructShaderGraphs: true, reconstructor: reconstructor);
		ShaderDecompilationResult given = reconstructor.Decompilations.Single();

		using (Assert.Multiple())
		{
			await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.DummyFallback);
			await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Reconstructed);
			await Assert.That(fileSystem.File.Exists("/project/Assets/Shader/Example (Reconstructed).shadergraph")).IsTrue();
			await Assert.That(given.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(given.Reasons).Contains("The decompiler failed: InvalidDataException: broken blob");
		}
	}

	[Test]
	public async Task GraphFileThatCannotBeWrittenIsReportedAsFailedAndTheExportGoesOn()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(GraphFileThatCannotBeWrittenIsReportedAsFailedAndTheExportGoesOn)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string shaderPath = Path.Combine(folder, "Example.shader");
			// A folder that takes the graph's file name makes the graph write fail.
			Directory.CreateDirectory(Path.Combine(folder, $"Example{DecompiledShaderExporter.ShaderGraphFileSuffix}"));
			IShader shader = CreateShader();
			AddShaderGraphTags(shader);
			FakeShaderGraphReconstructor reconstructor = new(() => FakeShaderGraphReconstructor.Graph(DecompilationStatus.Ok, "{ \"m_Type\": \"UnityEditor.ShaderGraph.GraphData\" }"));
			ShaderRecoveryReport report = new(Version, ShaderExportMode.Dummy, true, reconstructor.Name);
			DecompiledShaderExporter exporter = new(report, true, reconstructor, _ => Result(DecompilationStatus.Ok, DecompiledText));

			bool exported = exporter.Export(new TestExportContainer(shader.Collection, Version), shader, shaderPath, LocalFileSystem.Instance);
			ShaderRecoveryEntry entry = report.GetEntries().Single();

			using (Assert.Multiple())
			{
				await Assert.That(exported).IsTrue();
				await Assert.That(File.ReadAllText(shaderPath)).IsEqualTo(DecompiledText);
				await Assert.That(entry.Output).IsEqualTo(ShaderExportOutput.Decompiled);
				await Assert.That(entry.ShaderGraph!.Outcome).IsEqualTo(ShaderGraphOutcome.Failed);
				await Assert.That(entry.ShaderGraph.FilePath).IsEmpty();
				await Assert.That(entry.ShaderGraph.Reasons[0]).StartsWith("The Shader Graph step failed: ");
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	internal static IShader CreateShader(UnityVersion? version = null)
	{
		IShader shader = AssetCreator.CreateCollection(version ?? Version).CreateShader();
		shader.ParsedForm!.Name = "Custom/Example";
		return shader;
	}

	internal static void AddShaderGraphTags(IShader shader)
	{
		ISerializedSubShader subShader = shader.ParsedForm!.SubShaders.AddNew();
		subShader.Tags.Tags.Add("RenderPipeline", "UniversalPipeline");
		subShader.Tags.Tags.Add("ShaderGraphShader", "true");
		subShader.Tags.Tags.Add("ShaderGraphTargetId", "UniversalLitSubTarget");
	}

	/// <summary>
	/// A D3D11 result with one pass of two written variants.
	/// </summary>
	internal static ShaderDecompilationResult Result(DecompilationStatus status, string text)
	{
		ShaderDecompilationResult result = new("Custom/Example");
		result.Platform = SourceGenerated.Extensions.Enums.Shader.GPUPlatform.D3D11;
		result.AvailablePlatforms.Add(SourceGenerated.Extensions.Enums.Shader.GPUPlatform.D3D11);
		result.Status = status;
		result.Text = text;
		PassReport pass = new(0, 0, "Pass", "Forward");
		pass.VariantsFound = 2;
		pass.VariantsEmitted = 2;
		VariantReport plain = new([]);
		plain.Emitted = true;
		VariantReport fog = new(["FOG_LINEAR"]);
		fog.Emitted = true;
		pass.Variants.Add(plain);
		pass.Variants.Add(fog);
		result.Passes.Add(pass);
		return result;
	}

	private static (VirtualFileSystem FileSystem, ShaderRecoveryEntry Entry, bool Exported) Export(
		IShader shader,
		Func<IShader, ShaderDecompilationResult> decompile,
		UnityVersion? exportVersion = null,
		bool reconstructShaderGraphs = false,
		IShaderGraphReconstructor? reconstructor = null)
	{
		ShaderRecoveryReport report = new(exportVersion ?? Version, ShaderExportMode.Dummy, reconstructShaderGraphs, reconstructor?.Name);
		DecompiledShaderExporter exporter = new(report, reconstructShaderGraphs, reconstructor, decompile);
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Assets/Shader");
		bool exported = exporter.Export(new TestExportContainer(shader.Collection, exportVersion ?? Version), shader, ShaderPath, fileSystem);
		return (fileSystem, report.GetEntries().Single(), exported);
	}
}
