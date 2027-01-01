using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using System.ComponentModel;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// Checks the libraries of a real project with the tools of a real editor, and lets the editor open a copy of its scripts.
/// </summary>
/// <remarks>
/// It needs these environment variables: <c>ASSETRIPPER_PROOF_PROJECT</c> is the project, <c>ASSETRIPPER_PROOF_EDITOR</c> the folder of the
/// editor, and <c>ASSETRIPPER_PROOF_OUTPUT</c> a file for the result, beside which the copy is made. With <c>ASSETRIPPER_PROOF_UNITY=0</c>, only
/// the libraries are checked. <c>ASSETRIPPER_PROOF_EXPECTED</c> is the state that has to come out.
/// </remarks>
internal class UnityProofValidation
{
	[Test]
	[Explicit]
	public async Task UnityAnswers()
	{
		string? projectPath = Environment.GetEnvironmentVariable("ASSETRIPPER_PROOF_PROJECT");
		string? editorPath = Environment.GetEnvironmentVariable("ASSETRIPPER_PROOF_EDITOR");
		string? outputPath = Environment.GetEnvironmentVariable("ASSETRIPPER_PROOF_OUTPUT");
		Skip.Unless(!string.IsNullOrEmpty(projectPath) && !string.IsNullOrEmpty(editorPath) && !string.IsNullOrEmpty(outputPath), "A project, an editor and an output are needed.");

		bool isMac = OperatingSystem.IsMacOS();
		string data = isMac ? Path.Combine(editorPath!, "Unity.app", "Contents") : Path.Combine(editorPath!, "Editor", "Data");
		string program = isMac ? Path.Combine(data, "MacOS", "Unity") : Path.Combine(editorPath!, "Editor", OperatingSystem.IsWindows() ? "Unity.exe" : "Unity");
		UnityEditorInstallation editor = new(Path.GetFileName(Path.TrimEndingDirectorySeparator(editorPath!)), editorPath!, program, data);
		string work = Path.Combine($"{outputPath}.repair", "Work");
		ProjectFiles files = new(projectPath!, work);
		ScriptProject project = ProjectScan.Read(projectPath!);
		IUnityProof proof = UnityProofFactory.Create(editor, files, project);
		DateTime start = DateTime.Now;
		List<string> report = [$"{editor.Version}: {project.Assemblies.Count} assemblies, {project.Assemblies.Sum(assembly => assembly.Sources.Count)} scripts, {project.Libraries.Count} libraries"];

		Stopwatch time = Stopwatch.StartNew();
		IReadOnlyList<string> refusals = proof.CheckLibraries(null);
		report.Add($"libraries checked in {time.Elapsed.TotalSeconds:0.0} s, {refusals.Count} refused");
		report.AddRange(refusals.Select(refusal => $"  refused: {refusal}"));
		report.AddRange(proof.LibraryNotes.Select(note => $"  note: {note}"));

		string state = refusals.Count > 0 ? nameof(UnityProofState.Refused) : nameof(UnityProofState.Accepted);
		if (Environment.GetEnvironmentVariable("ASSETRIPPER_PROOF_UNITY") is not "0")
		{
			time.Restart();
			UnityProofResult result = proof.Run(project, null);
			state = result.State.ToString();
			report.Add($"Unity: {result.State} in {time.Elapsed.TotalSeconds:0.0} s, {result.Errors.Count} errors. {result.Message}");
			report.AddRange(result.Errors.Select(error => $"  error: {error}"));
			report.AddRange(result.Refusals.Select(refusal => $"  refused: {refusal}"));
			report.Add($"copy: {result.ShadowProject}");
		}
		await Task.Delay(TimeSpan.FromSeconds(3));
		report.AddRange(FindPrograms(editorPath!, start).Select(name => $"still running: {name}"));
		await File.WriteAllLinesAsync(outputPath!, report);

		string? expected = Environment.GetEnvironmentVariable("ASSETRIPPER_PROOF_EXPECTED");
		await Assert.That(state).IsEqualTo(string.IsNullOrEmpty(expected) ? nameof(UnityProofState.Accepted) : expected).Because(string.Join('\n', report));
	}

	/// <summary>
	/// The programs from the folder of the editor that were started after a moment.
	/// </summary>
	private static IEnumerable<string> FindPrograms(string editorPath, DateTime start)
	{
		string folder = Path.GetFullPath(editorPath);
		IReadOnlyList<(int Id, int ParentId)> table = ProcessTable.Read();
		foreach (Process process in Process.GetProcesses())
		{
			string? found = null;
			using (process)
			{
				try
				{
					if (process.StartTime >= start && process.MainModule?.FileName is { } path && Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase))
					{
						int parentId = table.FirstOrDefault(entry => entry.Id == process.Id).ParentId;
						found = $"{process.ProcessName} ({process.Id}), started at {process.StartTime:HH:mm:ss} by {parentId}";
					}
				}
				catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
				{
					// It belongs to the system or has ended.
				}
			}
			if (found is not null)
			{
				yield return found;
			}
		}
	}
}
