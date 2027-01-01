namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The order in which the assemblies of a project are compiled.
/// </summary>
internal class ScriptAssemblyTests
{
	[Test]
	public async Task EachAssemblyComesAfterThoseThatItNeeds()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(ScriptAssemblyTests)}_{Guid.NewGuid():N}");
		try
		{
			Write("Assembly-CSharp", null);
			Write("Assembly-CSharp-firstpass", null);
			Write("Alpha", "Zeta\", \"NotHere");
			Write("Zeta", "");
			Directory.CreateDirectory(Path.Combine(folder, "Textures"));

			IReadOnlyList<ScriptAssembly> sorted = ScriptAssembly.Sort(ScriptAssembly.Find([folder]));

			await Assert.That(sorted.Select(a => a.Name).SequenceEqual(["Zeta", "Alpha", "Assembly-CSharp-firstpass", "Assembly-CSharp"])).IsTrue().Because(string.Join(", ", sorted.Select(a => a.Name)));
			await Assert.That(sorted[1].FindNeeded(sorted).Select(a => a.Name)).IsEquivalentTo(["Zeta"]);
			await Assert.That(sorted[3].FindNeeded(sorted).Select(a => a.Name)).IsEquivalentTo(["Zeta", "Alpha", "Assembly-CSharp-firstpass"]);
		}
		finally
		{
			Directory.Delete(folder, true);
		}

		void Write(string name, string? references)
		{
			Directory.CreateDirectory(Path.Combine(folder, name));
			File.WriteAllText(Path.Combine(folder, name, "Script.cs"), "");
			if (references is not null)
			{
				File.WriteAllText(Path.Combine(folder, name, $"{name}.asmdef"), $$"""{ "name": "{{name}}", "references": ["{{references}}"] }""");
			}
		}
	}

	[Test]
	public async Task AssembliesThatNeedEachOtherAreAnError()
	{
		ScriptAssembly[] assemblies = [new ScriptAssembly("A", "", ["B"], []), new ScriptAssembly("B", "", ["A"], [])];

		await Assert.That(() => ScriptAssembly.Sort(assemblies)).Throws<InvalidDataException>();
	}
}
