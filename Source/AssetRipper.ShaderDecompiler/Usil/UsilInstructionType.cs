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

	Comment,
}
