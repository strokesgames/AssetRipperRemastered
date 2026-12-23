using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Proves the recovered methods that only calculate one number from another and that the comparison cannot decide, such as divisions by
/// constants, by trying every value. This takes minutes.
/// </summary>
internal class NumberFunctionValidation
{
	/// <summary>
	/// Both bodies give the same number for every value of the argument.
	/// </summary>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task NumbersAreTheSameForAllValues()
	{
		GameBuild build = GameBuild.Load();
		List<string> different = [];
		List<string> same = [];
		foreach (MethodDefinition method in build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)).SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			// What the comparison of the bodies has decided needs no values.
			if (Level3OutputFormat.TryGetRecoveredBody(method, out _) && build.FindOriginal(method) is { } original
				&& NumberFunctionComparison.IsNumberFunction(method, original) && NumberFunctionComparison.IsNumberFunction(method, method.CilMethodBody!)
				&& build.Compare(method, original, out _) is BodyComparison.Undecided)
			{
				long? value = NumberFunctionComparison.FindDifference(method, original, method.CilMethodBody!);
				(value is null ? same : different).Add(value is null ? method.FullName : $"{method.FullName}: {value}");
			}
		}

		string summary = $"Unity {build.Version}: {same.Count} functions the same for all values, {different.Count} different";
		File.WriteAllLines(build.Output, [summary, .. different.Select(d => $"Different: {d}"), .. same.Select(s => $"Same: {s}")]);
		TestContext.Current?.Output.WriteLine(summary);
		await Assert.That(different.Where(d => !ExecutionValidation.KnownDifferences.Keys.Any(k => d.StartsWith(k, StringComparison.Ordinal)))).IsEmpty();
	}
}
