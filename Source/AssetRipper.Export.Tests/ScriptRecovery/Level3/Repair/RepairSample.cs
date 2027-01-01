using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Three versions of a small assembly: before the repair, in the export and compiled from the repaired scripts.
/// </summary>
internal sealed class RepairSample : IDisposable
{
	/// <summary>
	/// The name of the assembly.
	/// </summary>
	public const string Name = "Sample";

	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(RepairSample)}_{Guid.NewGuid():N}");

	/// <summary>
	/// The folder with the version from the scripts.
	/// </summary>
	public string CompiledFolder => Path.Combine(folder, "compiled");

	/// <summary>
	/// Compiles the three versions and compares them.
	/// </summary>
	/// <param name="before">The source of the recovered assembly.</param>
	/// <param name="exported">The same source with the names of the export, or null if they are the same.</param>
	/// <param name="compiled">The repaired source.</param>
	/// <param name="repairs">The changes in the report of the repair.</param>
	/// <param name="stubs">The names of the methods that have no recovered body.</param>
	public async Task<RepairComparison> Compare(string before, string? exported, string compiled, RepairedPlace[]? repairs = null, string[]? stubs = null)
	{
		ManagedFolder recovered = await Compile("before", before);
		ManagedFolder renamed = await Compile("exported", exported ?? before);
		ManagedFolder repaired = await Compile("compiled", compiled);
		IEnumerable<string> methods = recovered.Modules.Single(m => m.Assembly!.Name == Name).GetAllTypes().SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null)
			.Select(m => $"{Name}\t{m.FullName}\t{(stubs?.Contains(m.Name!.Value) is true ? RecoveredMethods.Stub : "High")}");
		RepairComparison result = new(recovered, renamed, repaired, new RecoveredMethods(methods), new RepairList(repairs ?? []), new HashSet<string> { Name });
		result.Compare(recovered.Modules.Single(m => m.Assembly!.Name == Name), 1);
		return result;
	}

	/// <summary>
	/// A change in the report of a repair.
	/// </summary>
	/// <param name="effect">What it does.</param>
	/// <param name="code">The code of the error.</param>
	/// <param name="method">The method.</param>
	public static RepairedPlace CreateChange(RepairEffect effect, string code, string method)
	{
		return new RepairedPlace(Name, $"Assets/Scripts/{Name}/Unit.cs", null, [method], "Test", effect, code, "a message", "a description", null, null);
	}

	/// <summary>
	/// What a comparison says about the only method with a name.
	/// </summary>
	public static MethodResult Find(RepairComparison comparison, string method)
	{
		return comparison.Results.Single(r => r.Method.Contains($"::{method}(", StringComparison.Ordinal));
	}

	private async Task<ManagedFolder> Compile(string version, string source)
	{
		string output = Path.Combine(folder, version);
		Directory.CreateDirectory(output);
		// The folder of a game has a class library with this name.
		string library = Path.Combine(output, "mscorlib.dll");
		File.Copy(typeof(object).Assembly.Location, library);
		await Assert.That(await SourceCompiler.Compile(source, [library], output, Name)).IsEmpty();
		return new ManagedFolder(output);
	}

	public void Dispose()
	{
		Directory.Delete(folder, true);
	}
}
