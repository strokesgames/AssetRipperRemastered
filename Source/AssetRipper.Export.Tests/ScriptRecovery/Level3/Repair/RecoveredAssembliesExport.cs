using AsmResolver.DotNet;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Writes the recovered assemblies of a game to a folder, before anything of the export has changed them.
/// </summary>
/// <remarks>
/// They are what <see cref="RepairedExportValidation"/> compares a repaired export with. The game is only read. <c>ASSETRIPPER_GAME_BINARY</c>
/// is the path of its <c>GameAssembly.dll</c> or <c>libil2cpp.so</c>, <c>ASSETRIPPER_GAME_METADATA</c> the one of its
/// <c>global-metadata.dat</c>, <c>ASSETRIPPER_ISIL_VERSION</c> its version of Unity and <c>ASSETRIPPER_REPAIR_BEFORE</c> the folder to write.
/// </remarks>
internal class RecoveredAssembliesExport
{
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task RecoveredAssembliesAreWritten()
	{
		string folder = GetInput("ASSETRIPPER_REPAIR_BEFORE");
		List<AssemblyDefinition> assemblies = GameBuild.Recover(GetInput("ASSETRIPPER_GAME_BINARY"), GetInput("ASSETRIPPER_GAME_METADATA"), GetInput("ASSETRIPPER_ISIL_VERSION"));
		Directory.CreateDirectory(folder);
		await File.WriteAllLinesAsync(Path.Combine(folder, "methods.tsv"), RecoveredMethods.Describe(assemblies));
		foreach (AssemblyDefinition assembly in assemblies)
		{
			assembly.ManifestModule!.Write(Path.Combine(folder, $"{assembly.Name}.dll"));
		}
		await Assert.That(Directory.EnumerateFiles(folder, "*.dll").Count()).IsEqualTo(assemblies.Count);
	}

	private static string GetInput(string name)
	{
		string? value = Environment.GetEnvironmentVariable(name);
		Skip.Unless(!string.IsNullOrEmpty(value), "Set ASSETRIPPER_GAME_BINARY, ASSETRIPPER_GAME_METADATA, ASSETRIPPER_ISIL_VERSION and ASSETRIPPER_REPAIR_BEFORE.");
		return value!;
	}
}
