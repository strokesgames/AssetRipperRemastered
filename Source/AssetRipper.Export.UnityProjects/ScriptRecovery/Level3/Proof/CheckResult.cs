namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The verdict of the checker.
/// </summary>
internal sealed class CheckResult
{
	/// <summary>
	/// The verdict that everything was shown.
	/// </summary>
	public static CheckResult Accepted { get; } = new(ProofObligation.None, null);

	/// <summary>
	/// The first obligation that could not be shown.
	/// </summary>
	public ProofObligation Obligation { get; }

	/// <summary>
	/// What exactly did not match, for tests and debugging, or null.
	/// </summary>
	public string? Detail { get; }

	/// <summary>
	/// Whether the body is proven equivalent.
	/// </summary>
	public bool IsAccepted => Obligation is ProofObligation.None;

	private CheckResult(ProofObligation obligation, string? detail)
	{
		Obligation = obligation;
		Detail = detail;
	}

	/// <summary>
	/// The verdict that an obligation could not be shown.
	/// </summary>
	public static CheckResult Rejected(ProofObligation obligation, string detail)
	{
		return obligation is ProofObligation.None
			? throw new ArgumentException("A rejection needs an obligation.", nameof(obligation))
			: new CheckResult(obligation, detail);
	}
}
