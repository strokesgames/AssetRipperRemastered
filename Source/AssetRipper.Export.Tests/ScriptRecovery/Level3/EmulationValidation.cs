using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Primitives;
using LibCpp2IL;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Runs the machine code of a game in an emulator, next to IL code for the same methods, and compares what they do.
/// </summary>
/// <remarks>
/// The engine and its proof read machine code with the same classes, and for a real game there is no original source. A mistake in reading an
/// instruction or a structure of the runtime could deceive both. The emulator shares nothing with them. It has to prove itself first, on a
/// build with known source: there, <see cref="MachineCodeDoesWhatTheOriginalCodeDoes"/> compares the machine code with the IL that it was made
/// of. A game never starts here, and its library is only read. <c>ASSETRIPPER_RUNS</c> is the number of runs per method, and <c>ASSETRIPPER_METHOD</c> is a part of the
/// names of the methods to run. With <c>ASSETRIPPER_CALLS_FAIL=1</c>, some calls end with an exception, so that handlers run too.
/// </remarks>
internal class EmulationValidation
{
	private const string Requirements = "Needs an IL2CPP build for Windows with x86-64. Set ASSETRIPPER_ISIL_INPUT (folder with GameAssembly.dll and global-metadata.dat), ASSETRIPPER_ISIL_VERSION and ASSETRIPPER_ISIL_OUTPUT";
	private const string NoCheck = "IL2CPP only checks one end of the range";

	/// <summary>
	/// The methods whose machine code does something else than the IL that it was made of, each with the reason.
	/// </summary>
	private static readonly Dictionary<string, string> KnownDifferences = new(StringComparer.Ordinal)
	{
		["System.Byte Truth.Conversions::CheckedToByte(System.Int32)"] = NoCheck,
		["System.Byte Truth.Edges::CheckedByte(System.Int32)"] = NoCheck,
		["System.UInt32 Truth.Edges::CheckedUnsigned(System.Int32)"] = "IL2CPP makes no check for this conversion",
		["System.Void Truth.Divisions::DivisionUnused(System.Int32, System.Int32)"] = "the native compiler removes a division whose result nobody uses, and its exception with it",
	};

	/// <summary>
	/// The machine code does the same as the original IL. Every other difference is a mistake of the emulator.
	/// </summary>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task MachineCodeDoesWhatTheOriginalCodeDoes()
	{
		string folder = GetInput("ASSETRIPPER_ORIGINAL_IL", "ASSETRIPPER_ORIGINAL_IL (the assemblies that IL2CPP has compiled, from the backup folder of the build)");
		EmulationRun run = Compare(LoadContext(out byte[] binary), binary, [.. FindGameModules(folder)], _ => true, out List<string> different);
		using (Assert.Multiple())
		{
			await Assert.That(different.Except(KnownDifferences.Keys)).IsEmpty();
			await Assert.That(run.Verdicts.GetValueOrDefault(nameof(WitnessVerdict.TheSame))).IsGreaterThan(0);
		}
	}

	/// <summary>
	/// The recovered bodies do the same as the machine code.
	/// </summary>
	/// <remarks>
	/// With <c>ASSETRIPPER_RECOVERED_IL</c>, the assemblies come from that folder, for example from a compiler. Then all bodies count, also
	/// stubs, unless <c>ASSETRIPPER_METHODS</c> names a file with the full names of those to run.
	/// </remarks>
	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task RecoveredCodeDoesWhatTheMachineCodeDoes()
	{
		EmulationRun run;
		List<string> different;
		if (Environment.GetEnvironmentVariable("ASSETRIPPER_RECOVERED_IL") is { Length: > 0 } folder)
		{
			HashSet<string>? names = Environment.GetEnvironmentVariable("ASSETRIPPER_METHODS") is { Length: > 0 } list ? [.. File.ReadLines(list)] : null;
			run = Compare(LoadContext(out byte[] binary), binary, [.. FindGameModules(folder)], m => names?.Contains(m.FullName) ?? true, out different);
		}
		else
		{
			GameBuild build = GameBuild.Load();
			ModuleDefinition[] modules = [.. build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)).SelectMany(a => a.Modules)];
			run = Compare(LoadContext(out byte[] binary), binary, modules, m => Level3OutputFormat.TryGetRecoveredBody(m, out _), out different);
		}
		using (Assert.Multiple())
		{
			await Assert.That(different).IsEmpty();
			await Assert.That(run.Verdicts.GetValueOrDefault(nameof(WitnessVerdict.TheSame))).IsGreaterThan(0);
		}
	}

	private static EmulationRun Compare(LibCpp2IlContext context, byte[] binary, ModuleDefinition[] modules, Predicate<MethodDefinition> isWanted, out List<string> different)
	{
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		IlNames names = new(modules, []);
		WitnessGame game = CreateGame();
		EmulationRun run = new(game, int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNS"), out int runs) ? runs : 30, CreateGame);
		different = [];
		string output = GetInput("ASSETRIPPER_ISIL_OUTPUT", Requirements);
		using (StreamWriter writer = new(output))
		{
			// A run over a large game takes long, so nothing of it may get lost.
			writer.AutoFlush = true;
			foreach (EmulationRun.Entry entry in modules.SelectMany(m => run.Run(m, d => isWanted(d) && (filter is null || d.FullName.Contains(filter, StringComparison.Ordinal)))))
			{
				writer.WriteLine(entry);
				if (entry.Result is { Verdict: WitnessVerdict.Different })
				{
					different.Add(entry.Method.FullName);
				}
			}
			writer.WriteLine(run.GetSummary());
		}
		TestContext.Current?.Output.WriteLine(run.GetSummary());
		return run;

		WitnessGame CreateGame()
		{
			// The emulated code changes the bytes of the library, so every game needs its own.
			WitnessGame created = new([.. binary], context);
			created.References.Names = names;
			created.Border.IsFailing = Environment.GetEnvironmentVariable("ASSETRIPPER_CALLS_FAIL") == "1";
			return created;
		}
	}

	private static LibCpp2IlContext LoadContext(out byte[] binary)
	{
		string folder = GetInput("ASSETRIPPER_ISIL_INPUT", Requirements);
		string library = Path.Combine(folder, "GameAssembly.dll");
		Skip.Unless(File.Exists(library), Requirements);
		binary = File.ReadAllBytes(library);
		return LibCpp2IlMain.InitializeAsContext(binary, File.ReadAllBytes(Path.Combine(folder, "global-metadata.dat")), UnityVersion.Parse(GetInput("ASSETRIPPER_ISIL_VERSION", Requirements)));
	}

	private static IEnumerable<ModuleDefinition> FindGameModules(string folder)
	{
		return Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal).Where(f => Level3OutputFormat.IsGameAssembly(Path.GetFileNameWithoutExtension(f))).Select(f => ModuleDefinition.FromFile(f));
	}

	private static string GetInput(string name, string requirements)
	{
		string? value = Environment.GetEnvironmentVariable(name);
		Skip.Unless(!string.IsNullOrEmpty(value), requirements);
		return value!;
	}
}
