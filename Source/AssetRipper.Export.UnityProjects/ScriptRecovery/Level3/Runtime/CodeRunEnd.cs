namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What ends a <see cref="CodeRun"/>.
/// </summary>
internal enum CodeRunEnd
{
	/// <summary>Nothing: the code goes on at the next address.</summary>
	Continues,
	/// <summary>A return.</summary>
	Return,
	/// <summary>A jump to a known address.</summary>
	Jump,
	/// <summary>A jump through a pointer in memory whose address is known.</summary>
	JumpThroughPointer,
	/// <summary>A jump to an address that the code computes.</summary>
	ComputedJump,
	/// <summary>A jump that is only taken under a condition.</summary>
	ConditionalJump,
	/// <summary>A call of a known address.</summary>
	Call,
	/// <summary>A call through a pointer in memory whose address is known.</summary>
	CallThroughPointer,
	/// <summary>A call of an address that the code computes, or of the system.</summary>
	ComputedCall,
	/// <summary>An instruction that ends the program.</summary>
	Trap,
	/// <summary>Bytes that are not in the file or are no instruction.</summary>
	Unreadable,
}
