namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Whether a structured unordered access view is an append or a consume buffer.
/// </summary>
/// <remarks>
/// DXBC declares append, consume and plain structured views the same way; only their use tells them apart. An append
/// buffer allocates its elements with <c>imm_atomic_alloc</c> and a consume buffer takes them with <c>imm_atomic_consume</c>,
/// while a <c>RWStructuredBuffer</c> that moves its own counter has the order preserving counter flag.
/// </remarks>
internal enum UsilCounterBufferKind
{
	/// <summary>
	/// A plain structured view.
	/// </summary>
	None,

	/// <summary>
	/// An <c>AppendStructuredBuffer</c>.
	/// </summary>
	Append,

	/// <summary>
	/// A <c>ConsumeStructuredBuffer</c>.
	/// </summary>
	Consume,
}
