using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Tests.ShaderRecovery;

/// <summary>
/// Exports in-memory games through <see cref="ExportHandler"/> with the shader settings on and off.
/// </summary>
internal class ShaderRecoveryExportTests
{
	private const string ShaderFile = "/output/ExportedProject/Assets/Shader/Example.shader";
	private const string JsonReport = "/output/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json";
	private const string MarkdownReport = "/output/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.md";

	[Test]
	public async Task WithTheSettingOffShadersAreDummiesAndNoReportIsWritten()
	{
		VirtualFileSystem fileSystem = Export(CreateGame(), new FullConfiguration());

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderFile)).Contains("//DummyShaderTextExporter");
			await Assert.That(fileSystem.Directory.Exists("/output/AuxiliaryFiles/ShaderRecovery")).IsFalse();
		}
	}

	[Test]
	public async Task ShaderWithoutProgramsFallsBackAndIsReported()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.EnableShaderDecompilation = true;

		VirtualFileSystem fileSystem = Export(CreateGame(), settings);
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement root = json.RootElement;
		JsonElement shader = root.GetProperty("shaders").EnumerateArray().Single();

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderFile)).Contains("//DummyShaderTextExporter");
			await Assert.That(root.GetProperty("beta").GetBoolean()).IsTrue();
			await Assert.That(root.GetProperty("totals").GetProperty("shaders").GetInt32()).IsEqualTo(1);
			await Assert.That(root.GetProperty("totals").GetProperty("dummyFallback").GetInt32()).IsEqualTo(1);
			await Assert.That(root.GetProperty("totals").GetProperty("decompiled").GetInt32()).IsEqualTo(0);
			await Assert.That(shader.GetProperty("name").GetString()).IsEqualTo("Custom/Example");
			await Assert.That(shader.GetProperty("path").GetString()).IsEqualTo("Assets/Shader/Example.shader");
			await Assert.That(shader.GetProperty("output").GetString()).IsEqualTo("DummyFallback");
			await Assert.That(shader.GetProperty("status").GetString()).IsEqualTo("Failed");
			await Assert.That(shader.GetProperty("reasons")[0].GetString()).IsEqualTo("The shader has no programs for a supported platform.");
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("| Custom/Example | Assets/Shader/Example.shader |");
		}
	}

	[Test]
	public async Task YamlShaderFormatIsNotReplaced()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.ShaderExportMode = ShaderExportMode.Yaml;
		settings.ExportSettings.EnableShaderDecompilation = true;

		VirtualFileSystem fileSystem = Export(CreateGame(), settings);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists(ShaderFile)).IsFalse();
			await Assert.That(fileSystem.File.Exists("/output/ExportedProject/Assets/Shader/Example.asset")).IsTrue();
			await Assert.That(fileSystem.File.Exists(JsonReport)).IsFalse();
		}
	}

	[Test]
	public async Task ShaderGraphReconstructionAloneChangesNothing()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.EnableShaderGraphReconstruction = true;

		VirtualFileSystem fileSystem = Export(CreateGame(), settings);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllText(ShaderFile)).Contains("//DummyShaderTextExporter");
			await Assert.That(fileSystem.File.Exists(JsonReport)).IsFalse();
		}
	}

	[Test]
	public async Task ReportOfAnEarlierExportIsNotWrittenAgain()
	{
		GameData game = CreateGame();
		FullConfiguration settings = new();
		settings.ExportSettings.EnableShaderDecompilation = true;
		ExportHandler handler = new(settings);
		VirtualFileSystem fileSystem = new();
		handler.Export(game, "first", fileSystem);
		settings.ExportSettings.EnableShaderDecompilation = false;
		handler.Export(game, "second", fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists("/first/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json")).IsTrue();
			await Assert.That(fileSystem.File.Exists("/second/AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json")).IsFalse();
		}
	}

	[Test]
	public async Task ShaderGraphCandidateIsListedWhenReconstructionIsOn()
	{
		GameData game = CreateGame(shader => DecompiledShaderExporterTests.AddShaderGraphTags(shader));
		FullConfiguration settings = new();
		settings.ExportSettings.EnableShaderDecompilation = true;
		settings.ExportSettings.EnableShaderGraphReconstruction = true;

		VirtualFileSystem fileSystem = Export(game, settings);
		using JsonDocument json = JsonDocument.Parse(fileSystem.File.ReadAllText(JsonReport));
		JsonElement root = json.RootElement;
		JsonElement graph = root.GetProperty("shaders")[0].GetProperty("shaderGraph");

		using (Assert.Multiple())
		{
			await Assert.That(root.GetProperty("shaderGraphReconstruction").GetBoolean()).IsTrue();
			await Assert.That(root.GetProperty("totals").GetProperty("shaderGraphCandidates").GetInt32()).IsEqualTo(1);
			await Assert.That(graph.GetProperty("evidence").GetString()).IsEqualTo("ShaderGraphShader tag");
			await Assert.That(fileSystem.File.ReadAllText(MarkdownReport)).Contains("## Shader Graphs");
		}
	}

	private static GameData CreateGame(Action<IShader>? configure = null)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 62));
		IShader shader = collection.CreateShader();
		shader.Name = "Example";
		shader.ParsedForm!.Name = "Custom/Example";
		configure?.Invoke(shader);
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private static VirtualFileSystem Export(GameData game, FullConfiguration settings)
	{
		VirtualFileSystem fileSystem = new();
		new ExportHandler(settings).Export(game, "output", fileSystem);
		return fileSystem;
	}
}
