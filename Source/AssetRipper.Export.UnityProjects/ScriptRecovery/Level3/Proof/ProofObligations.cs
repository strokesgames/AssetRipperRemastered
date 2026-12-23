namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The texts of <see cref="ProofObligation"/> for the export report.
/// </summary>
internal static class ProofObligations
{
	/// <summary>
	/// The text of an obligation that could not be shown.
	/// </summary>
	public static string GetText(ProofObligation obligation)
	{
		return obligation switch
		{
			ProofObligation.None => "none",
			ProofObligation.ValidBody => "invalid IL",
			ProofObligation.KnownInstructions => "unknown IL instruction",
			ProofObligation.WitnessShape => "witness does not fit",
			ProofObligation.CutCycles => "loop without a cut point",
			ProofObligation.EntryFacts => "facts on entry",
			ProofObligation.SameEffects => "effects differ",
			ProofObligation.SameResult => "result differs",
			ProofObligation.SameBranches => "branches differ",
			ProofObligation.SameLocals => "locals differ",
			ProofObligation.SameHandlers => "handlers differ",
			ProofObligation.DefinedValues => "undefined value",
			ProofObligation.ConstructorChain => "constructor chain",
			ProofObligation.EmptyCall => "added call has effects",
			ProofObligation.AccessibleMembers => "inaccessible member",
			_ => throw new ArgumentOutOfRangeException(nameof(obligation), obligation, null),
		};
	}
}
