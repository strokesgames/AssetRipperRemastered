using AsmResolver.DotNet;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.LibraryFixes;

internal class ClassLibraryKeyTests
{
	/// <summary>
	/// The key of System in the class library of IL2CPP players. Its short form is 7cec85d7bea7798e.
	/// </summary>
	private const string PlayerKey = "00240000048000009400000006020000002400005253413100040000010001008D56C76F9E8649383049F383C44BE0EC204181822A6C31CF5EB7EF486944D032188EA1D3920763712CCB12D75FB77E9811149E6148E5D32FBAAB37611C1878DDC19E20EF135D0CB2CFF2BFEC3D115810C3D9069638FE4BE215DBF795861920E5AB6F7DB2E2CEEF136AC23D5DD2BF031700AEC232F6C6B1C785B4305C123B37AB";
	private const string EditorKey = "00000000000000000400000000000000";
	private const string OtherKey = "0024000004800000940000000602000000240000525341310004000001000100B5FC90E7027F67871E773A8FDE8938C81DD402BA65B9201D60593E96C492651E889CC13F1415EBB53FAC1131AE0BD333C5EE6021672D9718EA31A8AEBD0DA0072F25D87DBA6FC90FFD598ED4DA35E44C398C454307E8E33B8426143DAEC9F596836F97C8F74750E5975C64E2189F45DEF46B2A2B1247ADC3652BF5C308055DA9";

	private const string ClassLibrary = "namespace Old { public class Line { public int Length; } }";
	private const string Library = "public class Shop { public Old.Line Waiting = new Old.Line(); }";
	private const string Scripts = "public static class User { public static int Count(Shop shop) { return shop.Waiting.Length; } }";

	[Test]
	public async Task ScriptsCanUseALibraryWithTypesOfTheClassLibrary()
	{
		using LibraryGame game = new();
		AssemblyDefinition system = await game.AddLibrary("System", ClassLibrary, path => SetKey(path, path, PlayerKey));
		AssemblyDefinition shop = await game.AddLibrary("Shop", Library);
		await Assert.That(GetToken(system)).IsEqualTo("7cec85d7bea7798e");
		string editorLibrary = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(game.GetOriginalPath("System"))!, "editor")).FullName, "System.dll");
		SetKey(game.GetOriginalPath("System"), editorLibrary, EditorKey);

		List<string> before = await game.CompileScripts(Scripts, editorLibrary);
		game.Process(new ClassLibraryKeyProcessor());
		List<string> after = await game.CompileScripts(Scripts, editorLibrary);

		using (Assert.Multiple())
		{
			await Assert.That(before.Any(error => error.Contains("CS0012", StringComparison.Ordinal))).IsTrue().Because("otherwise this test shows nothing");
			await Assert.That(after).IsEmpty();
			// The assemblies of the game still fit together.
			await Assert.That(GetToken(system)).IsEqualTo("b77a5c561934e089");
			await Assert.That(shop.ManifestModule!.AssemblyReferences.Where(reference => reference.Name == "System").Select(GetToken)).IsEquivalentTo(["b77a5c561934e089"]);
			await Assert.That(await game.CompileScripts(Scripts)).IsEmpty();
		}
	}

	[Test]
	public async Task OtherLibrariesKeepTheirKey()
	{
		using LibraryGame game = new();
		AssemblyDefinition other = await game.AddLibrary("Newtonsoft.Json", ClassLibrary, path => SetKey(path, path, OtherKey));
		AssemblyDefinition shop = await game.AddLibrary("Shop", Library);

		game.Process(new ClassLibraryKeyProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(GetToken(other)).IsEqualTo("31bf3856ad364e35");
			await Assert.That(shop.ManifestModule!.AssemblyReferences.Where(reference => reference.Name == "Newtonsoft.Json").Select(GetToken)).IsEquivalentTo(["31bf3856ad364e35"]);
		}
	}

	private static string GetToken(AssemblyDescriptor assembly)
	{
		return assembly.GetPublicKeyToken() is { } token ? Convert.ToHexStringLower(token) : "";
	}

	private static void SetKey(string path, string newPath, string key)
	{
		AssemblyDefinition assembly = AssemblyDefinition.FromBytes(File.ReadAllBytes(path), createRuntimeContext: false);
		assembly.PublicKey = Convert.FromHexString(key);
		assembly.HasPublicKey = true;
		assembly.Write(newPath);
	}
}
