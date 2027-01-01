using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using System.Collections.Concurrent;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// What the report of a repair says about the methods that it has emptied or removed.
/// </summary>
/// <remarks>
/// Only these two effects excuse a method. After every other repair the methods have to do the same as before, also after one that says it
/// has only taken away an attribute.
/// </remarks>
internal sealed class RepairList
{
	private readonly Dictionary<(string Assembly, string Method), (RepairVerdict Verdict, string Reason)> entries = [];
	private readonly ConcurrentDictionary<(string Assembly, string Method), bool> used = [];

	/// <summary>
	/// The number of methods in the list.
	/// </summary>
	public int Count => entries.Count;

	/// <summary>
	/// The entries that no method had.
	/// </summary>
	public IEnumerable<string> Unused => entries.Keys.Where(k => !used.ContainsKey(k)).Select(k => $"{k.Assembly} {k.Method}").Order(StringComparer.Ordinal);

	/// <param name="changes">The changes in the report. A method can be emptied first and removed later.</param>
	public RepairList(IEnumerable<RepairedPlace> changes)
	{
		foreach (RepairedPlace change in changes.Where(c => c.Effect is RepairEffect.EmptiesBody or RepairEffect.RemovesMember).OrderBy(c => c.Effect))
		{
			foreach (string method in change.Methods)
			{
				entries[(change.Assembly, method)] = (change.Effect is RepairEffect.EmptiesBody ? RepairVerdict.ReplacedByRepair : RepairVerdict.RemovedByRepair, change.Code);
			}
		}
	}

	/// <summary>
	/// Reads the file <c>AuxiliaryFiles/ProjectRepair/RepairReport.json</c> of an export.
	/// </summary>
	/// <exception cref="InvalidDataException">The file is of another version of the program.</exception>
	public static RepairList Read(string path)
	{
		ProjectRepairResult? result = ProjectRepairResult.FromJson(File.ReadAllText(path));
		return result is { Format: ProjectRepairResult.CurrentFormat }
			? new RepairList(result.Changes)
			: throw new InvalidDataException($"The report has the format {result?.Format}, not {ProjectRepairResult.CurrentFormat}.");
	}

	/// <summary>
	/// What the repair has done to a method, or null.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <param name="method">The full name of the method in the export.</param>
	/// <param name="reason">Why it did that, which is the code of the error.</param>
	public RepairVerdict? Find(string assembly, string method, out string reason)
	{
		if (!entries.TryGetValue((assembly, method), out (RepairVerdict Verdict, string Reason) entry))
		{
			reason = "";
			return null;
		}
		used[(assembly, method)] = true;
		reason = entry.Reason;
		return entry.Verdict;
	}
}
