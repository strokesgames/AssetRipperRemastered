using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Scripts.SourceFixes;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that a game cannot choose where its files land by the names in it.
/// </summary>
internal class SafeFileNameTests
{
	private const string Library = "Game.Tools";

	[Test]
	[Arguments("Assembly-CSharp", "Assembly-CSharp")]
	[Arguments("Assembly - CSharp - firstpass", "Assembly - CSharp - firstpass")]
	[Arguments("Unity.InputSystem.ForUI", "Unity.InputSystem.ForUI")]
	[Arguments("Größe,[1]", "Größe,[1]")]
	[Arguments("..\\..\\pwn", ".._.._pwn")]
	[Arguments("../pwn", ".._pwn")]
	[Arguments("x/y", "x_y")]
	[Arguments("C:x", "C_x")]
	[Arguments("..", ".._")]
	[Arguments(".", "._")]
	[Arguments("", "_")]
	[Arguments("name ", "name _")]
	[Arguments("a\0b\nc", "a_b_c")]
	public async Task ANameBecomesOneFile(string name, string expected)
	{
		await Assert.That(SafeFileName.Get(name)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(ScriptExportMode.Decompiled, "../../../../pwn")]
	[Arguments(ScriptExportMode.Hybrid, "../../../../pwn")]
	[Arguments(ScriptExportMode.Decompiled, "..\\..\\..\\..\\pwn")]
	[Arguments(ScriptExportMode.Hybrid, "x/y")]
	public async Task AnAssemblyStaysInsideOfTheExport(ScriptExportMode mode, string name)
	{
		FaultyGame game = await FaultyGame.Create(loaded => loaded.Modules[Library].Assembly!.Name = name, (Library, "namespace Game { public class Tool { public int Size; } }"), ("Assembly-CSharp", "public class Player { }"));
		LoadedGame loaded = game.Load();
		loaded.Settings.ExportSettings.ScriptExportMode = mode;
		ExportHandler handler = new(loaded.Settings);
		handler.Process(loaded.Data);
		VirtualFileSystem files = new();
		handler.Export(loaded.Data, "/output/one/two", files);

		string safe = SafeFileName.Get(name);
		string[] written = [.. files.Directory.EnumerateFiles("/", "*", SearchOption.AllDirectories)];
		using (Assert.Multiple())
		{
			await Assert.That(written.Where(file => !file.StartsWith("/output/one/two/", StringComparison.Ordinal))).IsEmpty();
			await Assert.That(written).Contains($"/output/one/two/AuxiliaryFiles/GameAssemblies/{safe}.dll");
			await Assert.That(written).Contains(mode is ScriptExportMode.Hybrid
				? $"/output/one/two/ExportedProject/Assets/Plugins/{safe}.dll"
				: $"/output/one/two/ExportedProject/Assets/Scripts/{safe}/{safe}.asmdef");
		}
	}
}
