namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// What occurs anywhere inside a term.
/// </summary>
/// <remarks>
/// A term knows its contents when it is created, so an obligation such as "no undefined value reaches the generated code" costs one
/// comparison and cannot miss a deeply nested occurrence.
/// </remarks>
[Flags]
internal enum TermContents
{
	None = 0,
	/// <summary>A <see cref="TermKind.Undefined"/> value.</summary>
	Undefined = 1 << 0,
	/// <summary>The <see cref="TermKind.StackPointer"/>, so the term is or depends on a native stack address.</summary>
	StackAddress = 1 << 1,
	/// <summary>A <see cref="TermKind.Runtime"/> value, which IL cannot name.</summary>
	RuntimeValue = 1 << 2,
	/// <summary>An integer or floating-point operation on a reference.</summary>
	ReferenceArithmetic = 1 << 3,
	/// <summary>A <see cref="TermKind.Symbol"/>.</summary>
	Symbol = 1 << 4,
	/// <summary>A <see cref="TermKind.Load"/>, so the term depends on when it is evaluated.</summary>
	Load = 1 << 5,

	/// <summary>Everything that must not reach the generated code.</summary>
	Inexpressible = Undefined | StackAddress | RuntimeValue | ReferenceArithmetic,
}
