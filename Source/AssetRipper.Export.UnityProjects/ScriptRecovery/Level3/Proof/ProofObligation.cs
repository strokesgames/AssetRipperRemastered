namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What the checker has to show about a body.
/// </summary>
internal enum ProofObligation
{
	/// <summary>Nothing is open.</summary>
	None,
	/// <summary>The body is valid IL: a stack that is never too short, and operands of the right type.</summary>
	ValidBody,
	/// <summary>The body has no instruction whose meaning the evaluator does not know.</summary>
	KnownInstructions,
	/// <summary>The witness fits the body: one cut point per block, with an empty evaluation stack.</summary>
	WitnessShape,
	/// <summary>Every cycle of the IL contains a cut point.</summary>
	CutCycles,
	/// <summary>The facts on entry to a block hold on every way into it.</summary>
	EntryFacts,
	/// <summary>The effects are the same, in the same order.</summary>
	SameEffects,
	/// <summary>The return value or exception is the same.</summary>
	SameResult,
	/// <summary>The same branches are taken under the same conditions.</summary>
	SameBranches,
	/// <summary>An exception from each effect goes to the same handler, and the locals hold there what the cut point of the handler claims.</summary>
	SameHandlers,
	/// <summary>The locals hold at the next cut point what it claims.</summary>
	SameLocals,
	/// <summary>No value depends on something undefined, on a native address or on a reference used as a number.</summary>
	DefinedValues,
	/// <summary>A constructor calls exactly one constructor of its base or its own type on <c>this</c>, before any branch.</summary>
	ConstructorChain,
	/// <summary>A call that the machine code does not have goes to a method that does nothing.</summary>
	EmptyCall,
	/// <summary>C# code in this method may use every member that the body names.</summary>
	AccessibleMembers,
}
