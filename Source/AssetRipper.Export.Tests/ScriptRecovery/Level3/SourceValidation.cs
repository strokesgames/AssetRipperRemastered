using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;
using ICSharpCode.Decompiler.CSharp;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Follows the recovered bodies to the end of an export: the scripts are printed, compiled again and compared with the bodies.
/// </summary>
/// <remarks>
/// A body can be proven and its source still be wrong, because C# cannot say everything that IL can. A call that skips an override, a
/// number with unusual bits or a field that an export has renamed are such cases. <c>ASSETRIPPER_MONO_MANAGED</c> has to name the
/// assemblies of a Mono build, because the source needs a class library that is not stripped.
/// </remarks>
internal class SourceValidation
{
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task TheSourceDoesWhatTheBodiesDo()
	{
		GameBuild build = GameBuild.Load();
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(SourceValidation)}_{Guid.NewGuid():N}");
		string compiled = Path.Combine(folder, "compiled");
		Directory.CreateDirectory(compiled);
		StringBuilder details = new();
		SortedDictionary<string, int> results = new(StringComparer.Ordinal);
		List<string> errors = [];
		List<string> different = [];
		BodyExecution execution = new(build.Model, build.OriginalFolder, 50, TimeSpan.FromSeconds(10));
		try
		{
			AssemblyDefinition[] game = [.. build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name))];
			await Compile(build.Version, build.OriginalFolder, build.Assemblies, game, folder, compiled, errors);
			if (errors.Count == 0)
			{
				BuildComparison comparison = new(build.Model, new ManagedFolder(compiled));
				Dictionary<MethodDefinition, CilMethodBody> undecided = [];
				HashSet<MethodDefinition> parts = [];
				foreach (MethodDefinition method in game.SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
				{
					if (!Level3OutputFormat.TryGetRecoveredBody(method, out _))
					{
						continue;
					}
					if (IsPartOfIterator(method, out bool isStart, out bool hasCode))
					{
						// A newer compiler makes another class of the same source, so only the values of an iterator can be compared.
						string iterator = hasCode ? "Part of an iterator" : "Iterator without code";
						results[iterator] = results.GetValueOrDefault(iterator) + 1;
						if (hasCode && comparison.FindBody(method) is { } compiledPart)
						{
							undecided.Add(method, compiledPart);
							if (!isStart)
							{
								parts.Add(method);
							}
						}
						continue;
					}
					string result = Compare(comparison, method, details);
					results[result] = results.GetValueOrDefault(result) + 1;
					if (result is nameof(BodyComparison.Different))
					{
						different.Add(method.FullName);
					}
					else if (result is nameof(BodyComparison.Undecided))
					{
						undecided.Add(method, comparison.FindBody(method)!);
					}
				}
				// What nobody can decide by reading has to run: the compiled source against the original. Iterators run in any case.
				foreach (AssemblyDefinition assembly in game)
				{
					execution.Run(assembly, undecided.GetValueOrDefault, parts.Contains);
				}
				details.AppendLine($"The undecided ones: {execution.GetSummary()}");
				foreach ((string method, string difference) in execution.Different)
				{
					details.AppendLine($"Runs differently: {method}: {difference}");
				}
				execution.Unproven.ForEach(u => details.AppendLine($"{u.Verdict}: {u.Method.FullName}: {u.Note}"));
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}

		string summary = $"Unity {build.Version}: {errors.Count} errors, {string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"))}";
		File.WriteAllText(build.Output, $"{summary}{Environment.NewLine}{string.Join(Environment.NewLine, errors)}{Environment.NewLine}{details}");
		TestContext.Current?.Output.WriteLine(summary);
		using (Assert.Multiple())
		{
			await Assert.That(errors).IsEmpty();
			await Assert.That(different.Except(SampleScripts.KnownSourceDifferences.Keys)).IsEmpty();
			await Assert.That(execution.Different.Keys.Except(ExecutionValidation.KnownDifferences.Keys)).IsEmpty();
			await Assert.That(results.GetValueOrDefault(nameof(BodyComparison.Identical))).IsGreaterThan(0);
		}
	}

	/// <summary>
	/// Prints and compiles the scripts of a game.
	/// </summary>
	/// <param name="version">The version of Unity.</param>
	/// <param name="original">The folder with the assemblies that the source needs.</param>
	/// <param name="assemblies">All assemblies of the game.</param>
	/// <param name="game">The assemblies to print.</param>
	/// <param name="folder">Where to put the source.</param>
	/// <param name="compiled">Where to put the new assemblies next to all others.</param>
	/// <param name="errors">Gets what goes wrong.</param>
	internal static async Task Compile(string version, string original, IEnumerable<AssemblyDefinition> assemblies, IReadOnlyList<AssemblyDefinition> game, string folder, string compiled, List<string> errors)
	{
		BaseManager manager = new(_ => { });
		foreach (AssemblyDefinition assembly in assemblies)
		{
			manager.Add(assembly);
		}
		new ObfuscationRepairProcessor().Process(new GameData(new GameBundle(), UnityVersion.Parse(version), manager, null));
		foreach (string file in Directory.EnumerateFiles(original, "*.dll"))
		{
			File.Copy(file, Path.Combine(compiled, Path.GetFileName(file)));
		}

		HashSet<string> names = [.. game.Select(a => a.Name!.Value)];
		foreach (string name in names)
		{
			ScriptDecompiler decompiler = new(manager);
			decompiler.ScriptContentLevel = ScriptContentLevel.Level3;
			decompiler.ScriptingBackend = ScriptingBackend.IL2Cpp;
			decompiler.LanguageVersion = LanguageVersion.CSharp9_0;
			decompiler.IsDecompiledAssembly = names.Contains;
			string sources = Path.Combine(folder, "source", name);
			Directory.CreateDirectory(sources);
			decompiler.DecompileWholeProject(game.Single(a => a.Name == name), sources, LocalFileSystem.Instance);
			string[] references = [.. Directory.EnumerateFiles(original, "*.dll").Where(f => Path.GetFileNameWithoutExtension(f) != name)];
			errors.AddRange(decompiler.Errors);
			errors.AddRange((await SourceCompiler.CompileFiles(Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories), references, compiled, name)).Select(e => $"{name}: {e}"));
		}
	}

	/// <summary>
	/// Whether a method belongs to an iterator that the source shows as one.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="isStart">Whether it is the method that the source has.</param>
	/// <param name="hasCode">Whether the source has the code of the iterator.</param>
	private static bool IsPartOfIterator(MethodDefinition method, out bool isStart, out bool hasCode)
	{
		TypeDefinition type = method.DeclaringType!;
		TypeDefinition? states = type.NestedTypes.FirstOrDefault(t => SourceNames.IsIteratorOf(method, t));
		isStart = states is not null;
		states ??= SourceNames.FindIterators(type).Any(s => Level3OutputFormat.TryGetRecoveredBody(s, out _)) ? type : null;
		hasCode = states is not null && Level3OutputFormat.TryGetRecoveredBody(states.Methods.Single(m => m.Name == "MoveNext"), out _);
		return states is not null;
	}

	/// <summary>
	/// Compares a recovered body with the one that the compiler made of its source.
	/// </summary>
	private static string Compare(BuildComparison comparison, MethodDefinition method, StringBuilder details)
	{
		if (comparison.FindBody(method) is not { } body)
		{
			if (!SourceNames.CanName(method))
			{
				// A newer compiler numbers its own classes and methods in another way.
				return "Generated by the compiler";
			}
			details.AppendLine($"Missing {method.FullName}");
			return "Missing";
		}
		BodyComparison result = comparison.Compare(method, body, out string? detail);
		if (result is BodyComparison.Different or BodyComparison.Undecided)
		{
			details.AppendLine($"{result} {method.FullName}: {detail}");
			details.AppendLine($"    recovered: {string.Join(" ; ", method.CilMethodBody!.Instructions.Select(i => i.ToString()))}");
			details.AppendLine($"    compiled:  {string.Join(" ; ", body.Instructions.Select(i => i.ToString()))}");
		}
		return result.ToString();
	}
}
