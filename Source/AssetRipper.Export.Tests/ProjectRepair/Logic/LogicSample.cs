using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Logic;

/// <summary>
/// A game with one small assembly, and the same assembly compiled from the scripts of an export.
/// </summary>
internal sealed class LogicSample : IDisposable
{
	/// <summary>
	/// The name of the assembly.
	/// </summary>
	public const string Name = "Sample";

	private const string Second = nameof(Second);

	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(LogicSample)}_{Guid.NewGuid():N}");
	private readonly LogicCheck check;

	/// <summary>
	/// The names of the methods that had no code.
	/// </summary>
	public string[] Stubs { get; set; } = [];

	/// <summary>
	/// The names of the methods in files that changed.
	/// </summary>
	public string[] Touched { get; set; } = [];

	/// <summary>
	/// The names of the methods that were emptied or removed.
	/// </summary>
	public string[] Replaced { get; set; } = [];

	/// <summary>
	/// The full names of the methods that got another start.
	/// </summary>
	public Dictionary<string, RepairEffect> Effects { get; } = [];

	private string Game => Path.Combine(folder, "game");

	private string Scripts => Path.Combine(folder, "scripts");

	private string CoreLibrary => Path.Combine(Game, "mscorlib.dll");

	public LogicSample()
	{
		Directory.CreateDirectory(Game);
		Directory.CreateDirectory(Scripts);
		// The folder of a game has a class library with this name.
		File.Copy(typeof(object).Assembly.Location, CoreLibrary);
		check = new LogicCheck([CoreLibrary], [], [], Game);
		check.WorkerCount = 2;
	}

	/// <summary>
	/// Compiles both versions and compares them.
	/// </summary>
	/// <param name="before">The source of the game.</param>
	/// <param name="after">The source after the repair.</param>
	/// <param name="change">Changes the assembly of the game, because C# cannot say everything that it can have.</param>
	/// <param name="second">The source of another assembly of the game, which can use the first one, or null if there is none.</param>
	public async Task<IReadOnlyList<MethodLogic>> Check(string before, string after, Action<ModuleDefinition>? change = null, string? second = null)
	{
		await Compile(before, Game);
		if (change is not null)
		{
			string path = Path.Combine(Game, $"{Name}.dll");
			ModuleDefinition module = ModuleDefinition.FromBytes(await File.ReadAllBytesAsync(path));
			change.Invoke(module);
			module.Write(path);
		}
		if (second is not null)
		{
			await Compile(second, Game, Second, $"{Name}.dll");
		}
		await SetScripts(after);
		return CheckAgain();
	}

	/// <summary>
	/// Compiles another version of the scripts.
	/// </summary>
	public Task SetScripts(string source)
	{
		return Compile(source, Scripts);
	}

	/// <summary>
	/// Compares the versions that there are.
	/// </summary>
	public IReadOnlyList<MethodLogic> CheckAgain(ExportControl? control = null)
	{
		return check.Check([CreateQuestion(Name)], control);
	}

	/// <summary>
	/// The answer for the only method with a name.
	/// </summary>
	/// <param name="answers">All answers.</param>
	/// <param name="name">The name, or the type and the name with <c>::</c> between them.</param>
	public static MethodLogic Find(IEnumerable<MethodLogic> answers, string name)
	{
		return answers.Single(a => a.Method.Contains(name.Contains("::", StringComparison.Ordinal) ? $"{name}(" : $"::{name}(", StringComparison.Ordinal));
	}

	/// <summary>
	/// Compiles the scripts of the second assembly and asks only for this one.
	/// </summary>
	public async Task<IReadOnlyList<MethodLogic>> CheckSecond(string after)
	{
		await Compile(after, Scripts, Second, $"{Name}.dll");
		return check.Check([CreateQuestion(Second)], null);
	}

	private LogicQuestion CreateQuestion(string name)
	{
		ModuleDefinition module = ModuleDefinition.FromBytes(File.ReadAllBytes(Path.Combine(Game, $"{name}.dll")));
		MethodDefinition[] methods = [.. module.GetAllTypes().SelectMany(t => t.Methods)];
		return new LogicQuestion(name, Path.Combine(Scripts, $"{name}.dll"), GetTokens(Stubs), GetTokens(Touched), GetTokens(Replaced),
			Effects.ToDictionary(e => methods.Single(m => m.FullName.Contains(e.Key, StringComparison.Ordinal)).MetadataToken.ToInt32(), e => e.Value));

		HashSet<int> GetTokens(string[] names)
		{
			return [.. methods.Where(m => names.Contains(m.Name!.Value) || names.Contains($"{m.DeclaringType!.Name}::{m.Name}")).Select(m => m.MetadataToken.ToInt32())];
		}
	}

	private async Task Compile(string source, string output, string name = Name, params string[] references)
	{
		await Assert.That(await SourceCompiler.Compile(source, [CoreLibrary, .. references.Select(r => Path.Combine(output, r))], output, name)).IsEmpty();
	}

	public void Dispose()
	{
		Directory.Delete(folder, true);
	}
}
