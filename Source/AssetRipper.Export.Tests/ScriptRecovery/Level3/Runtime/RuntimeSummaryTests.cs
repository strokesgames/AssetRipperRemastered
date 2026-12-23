using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class RuntimeSummaryTests
{
	[Test]
	public async Task EveryOffsetHasAStatus()
	{
		ImmutableArray<(RuntimeOffset, int)> found =
		[
			(RuntimeOffset.ClassStaticFields, 184), (RuntimeOffset.ClassVirtualTable, 320), (RuntimeOffset.ClassVirtualTable, 312), (RuntimeOffset.ClassVirtualTable, 320),
		];
		Dictionary<RuntimeOffset, int> expected = new() { [RuntimeOffset.ClassStaticFields] = 184, [RuntimeOffset.ClassVirtualTable] = 312, [RuntimeOffset.ArrayLength] = 24 };

		Dictionary<string, string> summary = RuntimeSummary.GetOffsets(new RuntimeLayout(expected, found), found).ToDictionary(o => o.Offset, o => o.Status, StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(summary.Count).IsEqualTo(Enum.GetValues<RuntimeOffset>().Length);
			await Assert.That(summary["ClassStaticFields"]).IsEqualTo("proven, 184");
			await Assert.That(summary["ClassVirtualTable"]).IsEqualTo("contradicted, found 312 and 320");
			await Assert.That(summary["ArrayLength"]).IsEqualTo("unproven");
		}
	}

	[Test]
	public async Task OnlyRolesWithAFunctionAreListed()
	{
		SampleBinary binary = new(new SampleGame(), NativePlatform.Windows);

		(string Role, int Count)[] summary = [.. RuntimeSummary.GetHelpers(binary)];

		using (Assert.Multiple())
		{
			await Assert.That(summary).Contains(("AllocateObject", 1));
			await Assert.That(summary.Any(s => s.Role == "ProbeStack")).IsFalse();
		}
	}
}
