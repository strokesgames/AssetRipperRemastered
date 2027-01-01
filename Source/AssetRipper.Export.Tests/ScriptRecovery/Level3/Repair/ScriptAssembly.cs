using System.Text.Json;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The scripts of one assembly in an exported project.
/// </summary>
/// <param name="Name">The name of the assembly.</param>
/// <param name="Folder">The folder with its scripts.</param>
/// <param name="References">The assemblies that its definition names, or null for an assembly without a definition, which sees all others.</param>
/// <param name="Libraries">The additional libraries of the framework that <c>csc.rsp</c> names.</param>
internal sealed record ScriptAssembly(string Name, string Folder, IReadOnlyList<string>? References, IReadOnlyList<string> Libraries)
{
	private const string FirstPass = "-firstpass";
	private const string Predefined = "Assembly-CSharp";

	/// <summary>
	/// Reads all assemblies below some folders, sorted by name. Each has a folder with its own name.
	/// </summary>
	public static IReadOnlyList<ScriptAssembly> Find(IEnumerable<string> roots)
	{
		List<ScriptAssembly> result = [];
		foreach (string folder in roots.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories))
		{
			string name = Path.GetFileName(folder);
			string definition = Path.Combine(folder, $"{name}.asmdef");
			bool hasDefinition = File.Exists(definition);
			if ((hasDefinition || name.StartsWith(Predefined, StringComparison.Ordinal)) && Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Any())
			{
				// For an assembly without a definition, Unity only reads the file directly below Assets.
				string? response = new[] { Path.Combine(folder, "csc.rsp"), Path.Combine(folder, "..", "..", "csc.rsp") }.Take(hasDefinition ? 1 : 2).FirstOrDefault(File.Exists);
				string[] libraries = response is not null ? [.. File.ReadLines(response).Where(l => l.StartsWith("-r:", StringComparison.Ordinal)).Select(l => l[3..].Trim('"'))] : [];
				result.Add(new ScriptAssembly(name, folder, hasDefinition ? ReadReferences(definition) : null, libraries));
			}
		}
		return [.. result.OrderBy(a => a.Name, StringComparer.Ordinal)];
	}

	/// <summary>
	/// Sorts assemblies so that each one comes after all those that it needs.
	/// </summary>
	public static IReadOnlyList<ScriptAssembly> Sort(IReadOnlyList<ScriptAssembly> assemblies)
	{
		List<ScriptAssembly> result = [];
		HashSet<string> done = new(StringComparer.Ordinal);
		while (result.Count < assemblies.Count)
		{
			ScriptAssembly[] ready = [.. assemblies.Where(a => !done.Contains(a.Name) && a.FindNeeded(assemblies).All(n => done.Contains(n.Name)))];
			if (ready.Length == 0)
			{
				throw new InvalidDataException($"These assemblies need each other: {string.Join(", ", assemblies.Select(a => a.Name).Where(n => !done.Contains(n)))}");
			}
			result.AddRange(ready);
			done.UnionWith(ready.Select(a => a.Name));
		}
		return result;
	}

	/// <summary>
	/// The assemblies among some others that this one can use.
	/// </summary>
	public IEnumerable<ScriptAssembly> FindNeeded(IEnumerable<ScriptAssembly> assemblies)
	{
		return References is not null
			? assemblies.Where(a => a.References is not null && a.Name != Name && References.Contains(a.Name, StringComparer.Ordinal))
			: assemblies.Where(a => a.Name != Name && (a.References is not null || a.Name.EndsWith(FirstPass, StringComparison.Ordinal) && !Name.EndsWith(FirstPass, StringComparison.Ordinal)));
	}

	private static string[] ReadReferences(string definition)
	{
		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(definition));
		return document.RootElement.TryGetProperty("references", out JsonElement references)
			? [.. references.EnumerateArray().Select(r => r.GetString()!)]
			: [];
	}
}
