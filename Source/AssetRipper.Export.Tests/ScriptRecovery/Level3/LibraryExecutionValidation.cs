using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Does what <see cref="ExecutionValidation"/> does, for the libraries of a build.
/// </summary>
/// <remarks>
/// <c>ASSETRIPPER_MONO_MANAGED</c> has to name the stripped assemblies that IL2CPP compiled. A method that needs a real engine or real
/// data soon throws, so the report counts how many ran completely.
/// </remarks>
internal class LibraryExecutionValidation
{
	/// <summary>
	/// The libraries whose bodies run in <see cref="LibraryBodiesRunLikeTheOriginalOnes"/> if <c>ASSETRIPPER_ASSEMBLIES</c> names no others.
	/// </summary>
	/// <remarks>
	/// They have thousands of methods that people wrote for games. The class library is not among them, because there can only be one, and
	/// neither is the input system, which works on memory of its own.
	/// </remarks>
	private const string Libraries = "Cinemachine,Newtonsoft.Json,Unity.Postprocessing.Runtime,Unity.TextMeshPro,Unity.Timeline,UnityEngine.UI";

	/// <summary>
	/// The bodies that do something else in each run, each with the reason.
	/// </summary>
	private static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal)
	{
		["System.Boolean Cinemachine.CinemachineInputProvider+<>c__DisplayClass7_0::<ResolveForPlayer>b__1(UnityEngine.InputSystem.InputAction)"] = "it makes a random id",
		["System.Void UnityEngine.UI.LayoutRebuilder::ForceRebuildLayoutImmediate(UnityEngine.RectTransform)"] = "it stores the number of an object",
		["System.Void UnityEngine.UI.LayoutRebuilder::Initialize(UnityEngine.RectTransform)"] = "it stores the number of an object",
		["System.Void UnityEngine.UI.LayoutRebuilder::MarkLayoutRootForRebuild(UnityEngine.RectTransform)"] = "it stores the number of an object",
		["System.UInt32 UnityEngine.Rendering.PostProcessing.ColorUtilities::ToHex(UnityEngine.Color)"] = "no rule says what a negative number becomes, and the recovered body has what the processor of the build does",
	};

	/// <summary>
	/// The bodies that the engine recovers from libraries, which exports never use, do the same as the original ones too.
	/// </summary>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task LibraryBodiesRunLikeTheOriginalOnes()
	{
		GameBuild build = GameBuild.Load();
		GameEngine engine = GameEngine.Create(build.Context)!;
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		string[] names = (Environment.GetEnvironmentVariable("ASSETRIPPER_ASSEMBLIES") ?? Libraries).Split(',');
		BodyExecution execution = new(build.Model, build.OriginalFolder, int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNS"), out int runs) ? runs : 30, TimeSpan.FromSeconds(1)) { Listener = d => File.AppendAllText(build.Output, d + Environment.NewLine) };
		File.Delete(build.Output);
		foreach (AssemblyDefinition assembly in build.Assemblies.Where(a => names.Contains(a.Name?.Value)))
		{
			ConcurrentDictionary<MethodDefinition, CilMethodBody> bodies = new();
			Parallel.ForEach(assembly.Modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null && (filter is null || m.FullName.Contains(filter, StringComparison.Ordinal))), method =>
			{
				if (engine.Recover(method).IsRecovered)
				{
					bodies[method] = method.CilMethodBody!;
				}
			});
			execution.Run(assembly, bodies.GetValueOrDefault);
			TestContext.Current?.Output.WriteLine($"{assembly.Name}: {execution.GetSummary()}");
		}

		File.WriteAllLines(build.Output, [execution.GetSummary(), .. execution.Different.Select(d => $"Different: {d.Key}: {d.Value}"), .. execution.Unproven.Select(u => $"{u.Verdict}: {u.Method.FullName}: {u.Note}"), .. execution.Slowest.Select(s => $"{s.Time.TotalSeconds:F1} s: {s.Method}")]);
		await Assert.That(execution.Different.Keys.Except(KnownDifferences.Keys)).IsEmpty();
	}
}
