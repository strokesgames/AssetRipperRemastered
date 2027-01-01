using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The list of the methods that had a recovered body before the repair. A stub in an assembly on disk looks like a method that returns zero.
/// </summary>
/// <remarks>
/// The file has one line per method with a body, with tabs: the assembly, the full name before any change, and <c>Stub</c> or how the
/// body was recovered. Everything behind that is ignored.
/// </remarks>
internal sealed class RecoveredMethods
{
	/// <summary>
	/// The word for a method without a recovered body.
	/// </summary>
	public const string Stub = "Stub";

	private readonly Dictionary<(string Assembly, string Method), string> states = [];

	/// <summary>
	/// The number of methods in the list.
	/// </summary>
	public int Count => states.Count;

	/// <param name="lines">The lines of the file.</param>
	public RecoveredMethods(IEnumerable<string> lines)
	{
		foreach (string line in lines)
		{
			string[] parts = line.Split('\t', 4);
			(string, string) key = (parts[0], parts[1]);
			// Two methods with the same name and signature only count as recovered if both are.
			if (!states.TryAdd(key, parts[2]) && parts[2] == Stub)
			{
				states[key] = Stub;
			}
		}
	}

	/// <summary>
	/// How the body of a method was recovered, or null if it is a stub or not in the list.
	/// </summary>
	public string? Find(string assembly, string method)
	{
		return states.TryGetValue((assembly, method), out string? state) && state != Stub ? state : null;
	}

	/// <summary>
	/// Whether the list has a method.
	/// </summary>
	public bool Contains(string assembly, string method)
	{
		return states.ContainsKey((assembly, method));
	}

	/// <summary>
	/// Makes the lines for the assemblies of a game that was just loaded.
	/// </summary>
	public static IEnumerable<string> Describe(IEnumerable<AssemblyDefinition> assemblies)
	{
		return assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name))
			.SelectMany(a => a.Modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods)
				.Where(m => m.CilMethodBody is not null)
				.Select(m => $"{a.Name}\t{m.FullName}\t{(Level3OutputFormat.TryGetRecoveredBody(m, out Level3OutputFormat.RecoveredBody? body) ? $"{body.Confidence}:{body.Pattern}" : Stub)}"));
	}
}
