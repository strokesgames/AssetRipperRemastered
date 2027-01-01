using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Gives the answers of a test in the place of Unity.
/// </summary>
internal sealed class FakeUnity(params UnityProofResult[] answers) : IUnityProof
{
	/// <summary>
	/// What the check of the libraries finds.
	/// </summary>
	public List<string> Refusals { get; } = [];

	/// <summary>
	/// What the check finds that does not have to be wrong.
	/// </summary>
	public IReadOnlyList<string> LibraryNotes { get; init; } = [];

	public int Starts { get; private set; }

	public IReadOnlyList<string> CheckLibraries(ExportControl? control)
	{
		control?.Checkpoint();
		return Refusals;
	}

	public UnityProofResult Run(ScriptProject project, ExportControl? control)
	{
		control?.Checkpoint();
		return answers[Starts++];
	}
}
