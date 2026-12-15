namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The operation of a <see cref="UsilInstructionType.AtomicOperation"/>, stored as its last source operand.
/// </summary>
internal enum UsilAtomicOperation
{
	/// <summary>InterlockedAdd (atomic_iadd).</summary>
	Add,
	/// <summary>InterlockedAnd (atomic_and).</summary>
	And,
	/// <summary>InterlockedOr (atomic_or).</summary>
	Or,
	/// <summary>InterlockedXor (atomic_xor).</summary>
	Xor,
	/// <summary>InterlockedMax on int (atomic_imax).</summary>
	MaxSigned,
	/// <summary>InterlockedMin on int (atomic_imin).</summary>
	MinSigned,
	/// <summary>InterlockedMax on uint (atomic_umax).</summary>
	MaxUnsigned,
	/// <summary>InterlockedMin on uint (atomic_umin).</summary>
	MinUnsigned,
	/// <summary>InterlockedExchange (imm_atomic_exch).</summary>
	Exchange,
	/// <summary>InterlockedCompareExchange (imm_atomic_cmp_exch): the compare value, then the new value.</summary>
	CompareExchange,
	/// <summary>InterlockedCompareStore (atomic_cmp_store): the compare value, then the new value.</summary>
	CompareStore,
}
