namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The operation of a <see cref="UsilInstruction"/>.
/// </summary>
internal enum UsilInstructionType
{
	Move,
	MoveConditional,
	Add,
	Subtract,
	Multiply,
	Divide,
	MultiplyAdd,

	And,
	Or,
	Xor,
	Not,

	ShiftLeft,
	ShiftRight,

	Floor,
	Ceiling,
	Round,
	Truncate,
	IntToFloat,
	UIntToFloat,
	FloatToInt,
	FloatToUInt,
	Negate,
	Clamp,
	ClampUInt,

	Minimum,
	Maximum,

	SquareRoot,
	SquareRootReciprocal,

	ToThePower,
	Logarithm2,
	/// <summary>
	/// Base-2 exponent (DXBC exp).
	/// </summary>
	Exponent2,

	Sine,
	Cosine,

	DotProduct2,
	DotProduct3,
	DotProduct4,

	Reciprocal,
	Fractional,

	/// <summary>
	/// Integer remainder (the second result of DXBC udiv).
	/// </summary>
	Remainder,
	/// <summary>
	/// Bit field insert (DXBC bfi): width, offset, insert, base.
	/// </summary>
	BitFieldInsert,
	/// <summary>
	/// Unsigned bit field extract (DXBC ubfe): width, offset, value.
	/// </summary>
	BitFieldExtractUnsigned,
	/// <summary>
	/// Signed bit field extract (DXBC ibfe): width, offset, value.
	/// </summary>
	BitFieldExtractSigned,
	BitReverse,
	CountBits,
	FirstBitLow,
	/// <summary>
	/// The position of the highest set bit counted from the least significant bit, or -1 when no bit is set (HLSL
	/// firstbithigh on a uint, GLSL findMSB).
	/// </summary>
	FirstBitHigh,
	/// <summary>
	/// The position of the highest bit that differs from the sign bit, counted from the least significant bit, or -1 for
	/// 0 and -1 (HLSL firstbithigh on an int, GLSL findMSB).
	/// </summary>
	FirstBitHighSigned,
	/// <summary>
	/// The position of the highest set bit counted from the most significant bit, or -1 when no bit is set (DXBC
	/// firstbit_hi, DXIL FirstbitHi). The compilers turn it into the HLSL result with a fix-up that follows it.
	/// </summary>
	FirstBitHighFromMsb,
	/// <summary>
	/// The position of the highest bit that differs from the sign bit, counted from the most significant bit, or -1 for
	/// 0 and -1 (DXBC firstbit_shi, DXIL FirstbitSHi).
	/// </summary>
	FirstBitHighSignedFromMsb,
	HalfToFloat,
	FloatToHalf,

	ResourceDimensionInfo,
	SampleCountInfo,
	/// <summary>
	/// The position of a sample relative to the pixel center (DXBC samplepos): sources are the multisampled texture, or a
	/// null operand for the render target, and the sample index.
	/// </summary>
	SamplePosition,
	/// <summary>
	/// A pixel shader input evaluated at the centroid (DXBC eval_centroid).
	/// </summary>
	EvaluateAttributeCentroid,
	/// <summary>
	/// A pixel shader input evaluated at a sample (DXBC eval_sample_index): sources are the input and the sample index.
	/// </summary>
	EvaluateAttributeAtSample,
	/// <summary>
	/// A pixel shader input evaluated at an offset on the 16 by 16 grid of the pixel (DXBC eval_snapped): sources are the
	/// input and the integer offset.
	/// </summary>
	EvaluateAttributeSnapped,

	DerivativeRenderTargetX,
	DerivativeRenderTargetY,
	DerivativeRenderTargetXCoarse,
	DerivativeRenderTargetYCoarse,
	DerivativeRenderTargetXFine,
	DerivativeRenderTargetYFine,

	Equal,
	NotEqual,
	GreaterThan,
	GreaterThanOrEqual,
	LessThan,
	LessThanOrEqual,

	IfTrue,
	IfFalse,
	Else,
	EndIf,
	Return,
	Loop,
	ForLoop,
	EndLoop,
	Break,
	Continue,
	Switch,
	Case,
	Default,
	EndSwitch,

	Discard,
	Sample,
	SampleLODBias,
	SampleComparison,
	SampleComparisonLODZero,
	SampleLOD,
	SampleDerivative,
	/// <summary>
	/// Four-texel gather (DXBC gather4): address, resource, sampler.
	/// </summary>
	Gather,
	/// <summary>
	/// Four-texel comparison gather (DXBC gather4_c): address, resource, sampler, reference.
	/// </summary>
	GatherComparison,
	/// <summary>
	/// Level-of-detail query (DXBC lod): address, resource, sampler.
	/// </summary>
	LevelOfDetail,
	LoadResource,
	LoadResourceMultisampled,
	LoadResourceStructured,
	/// <summary>
	/// Raw buffer load (DXBC ld_raw): byte address, resource.
	/// </summary>
	LoadResourceRaw,
	/// <summary>
	/// Typed unordered access view load (DXBC ld_uav_typed): address, view.
	/// </summary>
	LoadUavTyped,
	/// <summary>
	/// Typed unordered access view store (DXBC store_uav_typed): view, address, value.
	/// </summary>
	StoreUavTyped,
	/// <summary>
	/// Raw buffer or raw thread group memory store (DXBC store_raw): buffer (its mask holds the written dwords), byte address, value.
	/// </summary>
	StoreRaw,
	/// <summary>
	/// Structured buffer or structured thread group memory store (DXBC store_structured): buffer (its mask holds the
	/// written dwords), element index, byte offset, value.
	/// </summary>
	StoreStructured,
	/// <summary>
	/// Atomic read-modify-write (DXBC atomic_* and imm_atomic_*): buffer, address, value, [new value,] operation
	/// (<see cref="UsilAtomicOperation"/>). The destination, when there is one, receives the original value.
	/// </summary>
	AtomicOperation,
	/// <summary>
	/// Increments the hidden counter of a structured view (DXBC imm_atomic_alloc): buffer. The destination receives the old count.
	/// </summary>
	IncrementCounter,
	/// <summary>
	/// Decrements the hidden counter of a structured view (DXBC imm_atomic_consume): buffer. The destination receives the new count.
	/// </summary>
	DecrementCounter,
	/// <summary>
	/// Declares the element an append group fills (the imm_atomic_alloc of an append buffer): buffer.
	/// </summary>
	AppendElement,
	/// <summary>
	/// Appends the element its group filled: buffer.
	/// </summary>
	AppendStructured,
	/// <summary>
	/// Takes an element from a consume buffer into its group's local (the imm_atomic_consume of a consume buffer): buffer.
	/// </summary>
	ConsumeStructured,
	/// <summary>
	/// A memory barrier (DXBC sync): the sync flags as an immediate.
	/// </summary>
	Barrier,
	/// <summary>
	/// The element count of a buffer (DXBC bufinfo): resource.
	/// </summary>
	BufferInfo,

	GetDimensions,

	MultiplyMatrixByVector,

	/// <summary>
	/// Emits the current outputs as a vertex of a geometry shader stream (DXBC emit and emit_stream); the optional source is the stream index.
	/// </summary>
	EmitVertex,
	/// <summary>
	/// Ends the current strip of a geometry shader stream (DXBC cut and cut_stream); the optional source is the stream index.
	/// </summary>
	CutPrimitive,
	/// <summary>
	/// Emits a vertex and then ends the strip (DXBC emit_then_cut and emit_then_cut_stream); the optional source is the stream index.
	/// </summary>
	EmitVertexThenCut,

	UnityObjectToClipPos,
	UnityObjectToWorldNormal,
	WorldSpaceViewDir,

	/// <summary>
	/// A call of the HLSL function in <see cref="UsilInstruction.Intrinsic"/>: sources as its arguments, the destination
	/// receives its result.
	/// </summary>
	Intrinsic,
	/// <summary>
	/// An atomic operation on an unordered access view, the Interlocked function in <see cref="UsilInstruction.Intrinsic"/>:
	/// view, address (coordinates, element index and byte offset, or byte address), then the values; the destination, if
	/// any, receives the original value.
	/// </summary>
	UavAtomic,

	Comment,
}
