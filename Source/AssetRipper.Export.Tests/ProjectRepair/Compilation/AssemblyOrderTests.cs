using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests <see cref="AssemblyOrder"/>.
/// </summary>
internal class AssemblyOrderTests
{
	[Test]
	public async Task EachAssemblyComesAfterThoseThatItNeeds()
	{
		ScriptAssembly[] assemblies = [Create("Game", "Beta", "Alpha", "NotHere"), Create("Alpha", "Zeta"), Create("Beta", "Zeta", "Alpha"), Create("Zeta")];

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', AssemblyOrder.Sort(assemblies).Select(assembly => assembly.Name))).IsEqualTo("Zeta Alpha Beta Game");
			await Assert.That(AssemblyOrder.FindCircle(assemblies)).IsEmpty();
		}
	}

	[Test]
	public async Task CircleIsNamedAndStillHasAnOrder()
	{
		ScriptAssembly[] assemblies = [Create("Game", "A"), Create("A", "B", "Library"), Create("B", "C"), Create("C", "A"), Create("Library")];

		using (Assert.Multiple())
		{
			await Assert.That(AssemblyOrder.FindCircle(assemblies)).IsEquivalentTo(["A", "B", "C"]);
			await Assert.That(string.Join(' ', AssemblyOrder.Sort(assemblies).Select(assembly => assembly.Name))).IsEqualTo("C B Library A Game");
		}
	}

	/// <summary>
	/// With one method call per assembly, this chain would end the program.
	/// </summary>
	[Test]
	public async Task LongChainIsSorted()
	{
		const int Count = 50_000;
		ScriptAssembly[] assemblies = [.. Enumerable.Range(0, Count).Select(i => i == Count - 1 ? Create($"A{i}") : Create($"A{i}", $"A{i + 1}"))];

		await Assert.That(AssemblyOrder.Sort(assemblies)[0].Name).IsEqualTo($"A{Count - 1}");
	}

	private static ScriptAssembly Create(string name, params string[] references)
	{
		return new ScriptAssembly(name, null, [], references, [], false);
	}
}
