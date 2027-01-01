using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ProjectRepair.Editors;

/// <summary>
/// Tests the symbols that <see cref="EditorSymbols"/> defines.
/// </summary>
internal class EditorSymbolsTests
{
	[Test]
	[Arguments("2020.3.48f1", "UNITY_2020_3_48", "UNITY_2020_3_OR_NEWER", "UNITY_2021_1_OR_NEWER")]
	[Arguments("2021.2.3f1", "UNITY_2021_2", "UNITY_2021_2_OR_NEWER", "UNITY_2021_3_OR_NEWER")]
	[Arguments("6000.3.30f1", "UNITY_6000", "UNITY_6000_3_OR_NEWER", "UNITY_6000_4_OR_NEWER")]
	[Arguments("6000.9.1f1", "UNITY_6000", "UNITY_6000_9_OR_NEWER", "UNITY_7000_0_OR_NEWER")]
	[Arguments("7000.0.0a23", "UNITY_7000_0_0", "UNITY_6000_7_OR_NEWER", "UNITY_2020_4_OR_NEWER")]
	public async Task SymbolsEndWithTheVersionOfTheEditor(string version, string own, string last, string tooNew)
	{
		IReadOnlyList<string> symbols = EditorSymbols.Get(UnityVersion.Parse(version), true);

		using (Assert.Multiple())
		{
			await Assert.That(symbols).Contains(own);
			await Assert.That(symbols).Contains("UNITY_5_3_OR_NEWER");
			await Assert.That(symbols).Contains(last);
			await Assert.That(symbols).DoesNotContain(tooNew);
			await Assert.That(symbols).Contains("UNITY_EDITOR");
			await Assert.That(symbols.Distinct().Count()).IsEqualTo(symbols.Count);
		}
	}

	[Test]
	public async Task SymbolsNameTheClassLibrary()
	{
		UnityVersion version = UnityVersion.Parse("2022.3.62f3");

		using (Assert.Multiple())
		{
			await Assert.That(EditorSymbols.Get(version, true)).Contains("NET_4_6");
			await Assert.That(EditorSymbols.Get(version, true)).DoesNotContain("NET_STANDARD");
			await Assert.That(EditorSymbols.Get(version, false)).Contains("NET_STANDARD");
			await Assert.That(EditorSymbols.Get(version, false)).DoesNotContain("NET_4_6");
			await Assert.That(EditorSymbols.Get(UnityVersion.Parse("7000.0.0a23"), true)).DoesNotContain("ENABLE_MONO");
		}
	}
}
