using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Generates methods again whose original is known, and follows them all the way: to IL, to C#, and through the C# compiler back to IL.
/// </summary>
/// <remarks>
/// All tests need a folder of compiled assemblies with a complete core library, for example that of a Mono build.
/// </remarks>
internal class CompiledCodeTests
{
	private const string FolderVariable = "ASSETRIPPER_LEVEL3_MANAGED";
	private const string OutputVariable = "ASSETRIPPER_LEVEL3_OUTPUT";
	private const string RoundsVariable = "ASSETRIPPER_EMIT_ROUNDS";

	[Test]
	[Explicit]
	public async Task GeneratedBodiesDoWhatTheOriginalsDo()
	{
		CompiledCode code = new(GetFolder());
		int total = 0;
		int generated = 0;
		List<string> different = [];
		List<string> stubs = [];
		SortedDictionary<string, int> reasons = new(StringComparer.Ordinal);
		foreach (ManagedMethod method in code.Assemblies.SelectMany(code.GetMethods))
		{
			total++;
			string? result = code.Regenerate(method, out GeneratedBody? _);
			if (result is null)
			{
				generated++;
			}
			else if (result.StartsWith("different", StringComparison.Ordinal))
			{
				different.Add($"{method}: {result}");
			}
			else
			{
				string reason = result;
				if (result.StartsWith("stub", StringComparison.Ordinal))
				{
					reason = string.Join(' ', result.Split(' ').Take(2));
					stubs.Add($"{method}: {result}");
				}
				reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
			}
		}

		StringBuilder summary = new();
		summary.AppendLine($"{generated} of {total} methods generated again, {different.Count} different");
		foreach ((string reason, int count) in reasons.OrderByDescending(p => p.Value))
		{
			summary.AppendLine($"{count,7} {reason}");
		}
		Report("generated.txt", summary + string.Join('\n', different.Concat(stubs)));
		using (Assert.Multiple())
		{
			await Assert.That(different).IsEmpty();
			await Assert.That(generated).IsGreaterThan(0);
		}
	}

	/// <summary>
	/// Replaces all bodies that can be generated, prints each assembly and compiles it.
	/// </summary>
	/// <remarks>
	/// Some assemblies do not compile even with their original methods, because the decompiler cannot print a declaration. They are
	/// left out. Methods of generated classes are not compared: a newer compiler generates them differently.
	/// </remarks>
	[Test]
	[Explicit]
	public async Task GeneratedBodiesCompileToWhatTheOriginalsDo()
	{
		string folder = GetFolder();
		string output = GetOutput();
		CompiledCode code = new(folder);
		int same = 0;
		List<string> problems = [];
		StringBuilder summary = new();
		foreach (AssemblyDefinition assembly in code.Assemblies.Where(a => !IsFramework(a.Name!)))
		{
			string name = assembly.Name!;
			string[] references = [.. Directory.EnumerateFiles(folder, "*.dll").Where(f => Path.GetFileNameWithoutExtension(f) != name)];
			SourcePrinter printer = new();
			foreach (string file in Directory.EnumerateFiles(folder, "*.dll"))
			{
				printer.Add(file);
			}
			if (await SourceCompiler.FindErrors(printer.Print(name), references, Path.Combine(output, "before"), name) is not [])
			{
				summary.AppendLine($"{name}: the original does not compile");
				continue;
			}
			printer.Errors.Clear();
			Dictionary<string, string> meanings = new(StringComparer.Ordinal);
			foreach (ManagedMethod method in code.GetMethods(assembly).ToArray())
			{
				string meaning = code.Describe(method);
				if (code.Regenerate(method, out GeneratedBody? body) is null)
				{
					new GeneratedBodyImporter().Attach(method.Definition, body!);
					if (SourceNames.CanName(method.Definition))
					{
						meanings.Add(GetKey(method), meaning);
					}
				}
			}
			printer.Add(assembly.ManifestModule!);
			string text = printer.Print(name);
			List<string> errors = await SourceCompiler.FindErrors(text, references, Path.Combine(output, "after"), name) ?? ["the declarations do not compile"];
			errors.AddRange(printer.Errors);
			if (errors.Count == 0)
			{
				errors = await SourceCompiler.Compile(text, references, Path.Combine(output, "compiled"), name);
				same += meanings.Count;
				errors.AddRange(FindDifferences(new CompiledCode(folder, Path.Combine(output, "compiled", $"{name}.dll")), name, meanings));
			}
			summary.AppendLine($"{name}: {meanings.Count} methods, {errors.Count} problems");
			problems.AddRange(errors.Select(e => $"{name}: {e}"));
		}

		Report("compiled.txt", $"{same} methods, {problems.Count} problems\n{summary}{string.Join('\n', problems)}");
		using (Assert.Multiple())
		{
			await Assert.That(problems).IsEmpty();
			await Assert.That(same).IsGreaterThan(0);
		}
	}

	/// <summary>
	/// Prints and compiles made-up methods, whose statements are in an order that a person would not choose.
	/// </summary>
	[Test]
	[Explicit]
	public async Task RandomMethodsCompileToWhatTheyDo()
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable(RoundsVariable), out int value) ? value : 2000;
		string folder = GetFolder();
		string output = Path.Combine(GetOutput(), "random");
		SampleGame game = new();
		// The compiler wants offsets for the fields of such a structure.
		game.FindType("Overlay").Definition!.IsExplicitLayout = false;
		AccessRules access = new(game.Model);
		BodyGenerator generator = new(new BodyPlanner(game.Model, access, new FixedSummaries()), new IlWriter(game.Model, access));
		Random random = new(1);
		Dictionary<string, string> meanings = new(StringComparer.Ordinal);
		for (int round = 0; round < rounds; round++)
		{
			LiftedMethod method = RandomMethod.Create(game, random, $"Random{round}");
			GeneratedBody body = generator.Generate(method);
			LiftedMethod actual = StraightLineEvaluator.Read(game.Model, method.Method, body.Body, new TermFactory(EngineLimits.Default), []);
			meanings.Add(GetKey(method.Method), MeaningText.Describe(actual));
			new GeneratedBodyImporter().Attach(method.Method.Definition, body);
		}
		MissingBodies.Add(game);

		SourcePrinter printer = new(game.Scripts, game.ObjectConstructor.Definition.DeclaringModule!);
		string[] references = [Path.Combine(folder, "mscorlib.dll")];
		List<string> problems = await SourceCompiler.Compile(printer.Print("Assembly-CSharp"), references, output, "Assembly-CSharp");
		problems.AddRange(printer.Errors);
		if (problems.Count == 0)
		{
			problems.AddRange(FindDifferences(new CompiledCode(folder, Path.Combine(output, "Assembly-CSharp.dll")), "Assembly-CSharp", meanings));
		}

		Report("random.txt", $"{meanings.Count} methods, {problems.Count} problems\n{string.Join('\n', problems)}");
		await Assert.That(problems).IsEmpty();
	}

	/// <summary>
	/// Prints and compiles methods that return a constant. The decompiler writes many numbers as fractions or as parts of pi.
	/// </summary>
	[Test]
	[Explicit]
	public async Task ConstantsCompileToThemselves()
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable(RoundsVariable), out int value) ? value : 2000;
		string folder = GetFolder();
		string output = Path.Combine(GetOutput(), "constants");
		EmissionFixture fixture = new();
		fixture.Game.FindType("Overlay").Definition!.IsExplicitLayout = false;
		ManagedType single = fixture.Game.Single;
		ManagedType real = fixture.Game.Model.GetManagedType(fixture.Game.Scripts.CorLibTypeFactory.Double);
		Dictionary<string, string> meanings = new(StringComparer.Ordinal);
		double[] numbers =
		[
			0, -0.0, 1, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, double.MaxValue, double.MinValue, float.Epsilon, float.MaxValue,
			Math.PI, Math.PI / 180, 180 / Math.PI, -Math.PI / 2, Math.Tau, Math.E, 1.0 / 3, 0.1, 1e-7, 1e10, 16777217, 9007199254740993,
		];
		foreach (double number in numbers)
		{
			Add(single, t => t.Constant(NumberConstants.GetNativeBits((float)number), 32));
			Add(real, t => t.Constant(NumberConstants.GetNativeBits(number), 64));
			Add(real, t => t.Constant(NumberConstants.GetNativeBits((double)(float)number), 64));
		}
		foreach (string text in new string[] { "", " ", "\"quoted\"", "back\\slash", "line\r\nline\nline\rline", "\0\a\b\t\v\f\u001b", "{0:X} {{", "\u0085\u2028\u2029\u200B\uFEFF", "\U0001F600", "e\u0301" })
		{
			Add(fixture.Game.Model.StringType, t => t.StringLiteral(text));
		}
		Random random = new(1);
		for (int i = 0; i < rounds; i++)
		{
			ulong bits = unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue));
			uint half = unchecked((uint)bits);
			Add(fixture.Game.Int64, t => t.Constant(bits >> (i % 64), 64));
			if (NumberConstants.FindSingle(half) is not null)
			{
				Add(single, t => t.Constant(half, 32));
			}
			if (NumberConstants.FindDouble(bits) is not null)
			{
				Add(real, t => t.Constant(bits, 64));
			}
			// Numbers that a person would write.
			double simple = random.Next(-1000, 1000) / (double)random.Next(1, 1000);
			Add(single, t => t.Constant(NumberConstants.GetNativeBits((float)simple), 32));
			Add(real, t => t.Constant(NumberConstants.GetNativeBits(simple), 64));
		}
		MissingBodies.Add(fixture.Game);

		SourcePrinter printer = new(fixture.Game.Scripts, fixture.Game.ObjectConstructor.Definition.DeclaringModule!);
		List<string> problems = await SourceCompiler.Compile(printer.Print("Assembly-CSharp"), [Path.Combine(folder, "mscorlib.dll")], output, "Assembly-CSharp");
		problems.AddRange(printer.Errors);
		if (problems.Count == 0)
		{
			problems.AddRange(FindDifferences(new CompiledCode(folder, Path.Combine(output, "Assembly-CSharp.dll")), "Assembly-CSharp", meanings));
		}

		Report("constants.txt", $"{meanings.Count} constants, {problems.Count} problems\n{string.Join('\n', problems)}");
		await Assert.That(problems).IsEmpty();

		void Add(ManagedType type, Func<TermFactory, Term> create)
		{
			ManagedMethod method = fixture.AddMethod($"Constant{meanings.Count}", type);
			LiftedMethod lifted = EmissionFixture.Lift(method, (terms, _) => create(terms));
			new GeneratedBodyImporter().Attach(method.Definition, fixture.Generate(lifted));
			meanings.Add(GetKey(method), MeaningText.Describe(lifted));
		}
	}

	/// <summary>
	/// The methods of an assembly that do not do what they should.
	/// </summary>
	private static IEnumerable<string> FindDifferences(CompiledCode code, string assembly, Dictionary<string, string> meanings)
	{
		Dictionary<string, ManagedMethod> methods = code.GetMethods(code.Assemblies.Single(a => a.Name == assembly)).ToDictionary(GetKey, StringComparer.Ordinal);
		foreach ((string name, string expected) in meanings)
		{
			string actual = methods.TryGetValue(name, out ManagedMethod? method) ? code.Describe(method) : "no such method";
			if (actual != expected)
			{
				yield return $"{name}\n{expected}\ncompiles to\n{actual}";
			}
		}
	}

	/// <summary>
	/// A text that no other method has. Conversion operators can differ in the return type alone.
	/// </summary>
	private static string GetKey(ManagedMethod method)
	{
		return $"{method.ReturnType} {method}";
	}

	private static string GetFolder()
	{
		string? folder = Environment.GetEnvironmentVariable(FolderVariable);
		Skip.Unless(!string.IsNullOrEmpty(folder), $"Needs a folder of compiled assemblies in {FolderVariable}.");
		return folder!;
	}

	private static string GetOutput()
	{
		string output = Environment.GetEnvironmentVariable(OutputVariable) is { Length: > 0 } path
			? path
			: Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(CompiledCodeTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(output);
		return output;
	}

	private static void Report(string file, string text)
	{
		TestContext.Current?.Output.WriteLine(text.Length > 10000 ? text[..10000] : text);
		File.WriteAllText(Path.Combine(GetOutput(), file), text);
	}

	private static bool IsFramework(string name)
	{
		return name is "mscorlib" or "System" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal);
	}
}
