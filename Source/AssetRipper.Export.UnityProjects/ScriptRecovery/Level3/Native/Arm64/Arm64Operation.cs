namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// What an ARM64 instruction does, without regard to its operands. The names of the manual for the encodings are in the comments, never
/// those of an alias: <c>mov</c> is an <c>orr</c>, <c>cmp</c> a <c>subs</c> and <c>cset</c> a <c>csinc</c>.
/// </summary>
internal enum Arm64Operation : byte
{
	/// <summary>Not one of the instructions that are known here.</summary>
	Unknown,

	// Numbers and addresses that are a part of the instruction
	/// <summary><c>adr</c></summary>
	Address,
	/// <summary><c>adrp</c></summary>
	PageAddress,
	/// <summary><c>add</c>, <c>adds</c>, <c>sub</c> and <c>subs</c> with an immediate</summary>
	AddImmediate,
	/// <summary><c>and</c> with an immediate</summary>
	AndImmediate,
	/// <summary><c>orr</c> with an immediate</summary>
	OrImmediate,
	/// <summary><c>eor</c> with an immediate</summary>
	XorImmediate,
	/// <summary><c>ands</c> with an immediate</summary>
	AndFlagsImmediate,
	/// <summary><c>movn</c></summary>
	MoveInverted,
	/// <summary><c>movz</c></summary>
	MoveZero,
	/// <summary><c>movk</c></summary>
	MoveKeep,
	/// <summary><c>sbfm</c></summary>
	SignedBitfield,
	/// <summary><c>bfm</c></summary>
	InsertBitfield,
	/// <summary><c>ubfm</c></summary>
	UnsignedBitfield,
	/// <summary><c>extr</c></summary>
	Extract,

	// Jumps and calls
	/// <summary><c>b</c></summary>
	Jump,
	/// <summary><c>bl</c></summary>
	Call,
	/// <summary><c>b.cond</c></summary>
	JumpIf,
	/// <summary><c>cbz</c> and <c>cbnz</c></summary>
	JumpIfZero,
	/// <summary><c>tbz</c> and <c>tbnz</c></summary>
	JumpIfBit,
	/// <summary><c>br</c></summary>
	JumpToRegister,
	/// <summary><c>blr</c></summary>
	CallRegister,
	/// <summary><c>ret</c></summary>
	Return,
	/// <summary><c>brk</c> and <c>udf</c></summary>
	Trap,
	/// <summary><c>svc</c></summary>
	SystemCall,

	// Without an effect on registers
	/// <summary><c>nop</c>, <c>bti</c>, <c>yield</c> and the marks of pointer authentication that older processors ignore</summary>
	Hint,
	/// <summary><c>prfm</c></summary>
	Prefetch,
	/// <summary><c>dmb</c> and <c>dsb</c></summary>
	Barrier,
	/// <summary><c>mrs</c></summary>
	ReadSystemRegister,

	// Memory
	/// <summary><c>ldr</c>, <c>ldur</c>, <c>ldrb</c> and so on, which clear the rest of the register</summary>
	Load,
	/// <summary><c>ldrsw</c>, <c>ldrsh</c>, <c>ldrsb</c></summary>
	LoadSigned,
	/// <summary><c>ldr</c> with an address that is a part of the instruction</summary>
	LoadLiteral,
	/// <summary><c>ldrsw</c> with an address that is a part of the instruction</summary>
	LoadSignedLiteral,
	/// <summary><c>str</c>, <c>stur</c>, <c>strb</c>, <c>strh</c></summary>
	Store,
	/// <summary><c>ldp</c></summary>
	LoadPair,
	/// <summary><c>ldpsw</c></summary>
	LoadSignedPair,
	/// <summary><c>stp</c></summary>
	StorePair,
	/// <summary><c>ldar</c> and <c>ldapr</c></summary>
	LoadAcquire,
	/// <summary><c>stlr</c></summary>
	StoreRelease,
	/// <summary><c>ldxr</c> and <c>ldaxr</c></summary>
	LoadExclusive,
	/// <summary><c>stxr</c> and <c>stlxr</c></summary>
	StoreExclusive,
	/// <summary>Every instruction that reads and writes memory at once</summary>
	Atomic,

	// Integers in registers
	/// <summary><c>and</c>, <c>bic</c>, <c>ands</c> and <c>bics</c> with a shifted register</summary>
	And,
	/// <summary><c>orr</c> and <c>orn</c> with a shifted register</summary>
	Or,
	/// <summary><c>eor</c> and <c>eon</c> with a shifted register</summary>
	Xor,
	/// <summary><c>add</c>, <c>adds</c>, <c>sub</c> and <c>subs</c> with a shifted register</summary>
	AddShifted,
	/// <summary>The same with an extended register</summary>
	AddExtended,
	/// <summary><c>adc</c>, <c>adcs</c>, <c>sbc</c> and <c>sbcs</c></summary>
	AddWithCarry,
	/// <summary><c>ccmp</c> and <c>ccmn</c></summary>
	CompareIf,
	/// <summary><c>csel</c></summary>
	Select,
	/// <summary><c>csinc</c></summary>
	SelectIncrement,
	/// <summary><c>csinv</c></summary>
	SelectInvert,
	/// <summary><c>csneg</c></summary>
	SelectNegate,
	/// <summary><c>madd</c></summary>
	MultiplyAdd,
	/// <summary><c>msub</c></summary>
	MultiplySubtract,
	/// <summary><c>smaddl</c></summary>
	MultiplyAddLongSigned,
	/// <summary><c>smsubl</c></summary>
	MultiplySubtractLongSigned,
	/// <summary><c>umaddl</c></summary>
	MultiplyAddLongUnsigned,
	/// <summary><c>umsubl</c></summary>
	MultiplySubtractLongUnsigned,
	/// <summary><c>smulh</c></summary>
	MultiplyHighSigned,
	/// <summary><c>umulh</c></summary>
	MultiplyHighUnsigned,
	/// <summary><c>udiv</c></summary>
	DivideUnsigned,
	/// <summary><c>sdiv</c></summary>
	DivideSigned,
	/// <summary><c>lslv</c></summary>
	ShiftLeft,
	/// <summary><c>lsrv</c></summary>
	ShiftRight,
	/// <summary><c>asrv</c></summary>
	ShiftRightSigned,
	/// <summary><c>rorv</c></summary>
	RotateRight,
	/// <summary><c>rbit</c></summary>
	ReverseBits,
	/// <summary><c>rev16</c>, which reverses the bytes in every 16 bits</summary>
	ReverseBytes16,
	/// <summary><c>rev32</c>, or <c>rev</c> for 32 bits</summary>
	ReverseBytes32,
	/// <summary><c>rev</c> for 64 bits</summary>
	ReverseBytes64,
	/// <summary><c>clz</c></summary>
	CountLeadingZeros,
	/// <summary><c>cls</c></summary>
	CountLeadingSigns,

	// Floating-point numbers
	/// <summary><c>fmov</c> between floating-point registers</summary>
	FloatMove,
	/// <summary><c>fmov</c> with an immediate</summary>
	FloatMoveImmediate,
	/// <summary><c>fmov</c> from a general register</summary>
	FloatFromBits,
	/// <summary><c>fmov</c> to a general register</summary>
	FloatToBits,
	/// <summary><c>fmov</c> from a general register to the upper half of a vector register</summary>
	FloatFromBitsHigh,
	/// <summary><c>fmov</c> from the upper half of a vector register to a general register</summary>
	FloatToBitsHigh,
	/// <summary><c>fabs</c></summary>
	FloatAbsolute,
	/// <summary><c>fneg</c></summary>
	FloatNegate,
	/// <summary><c>fsqrt</c></summary>
	FloatSquareRoot,
	/// <summary><c>fcvt</c></summary>
	FloatConvert,
	/// <summary><c>frintn</c>, <c>frintp</c>, <c>frintm</c>, <c>frintz</c>, <c>frinta</c>, <c>frintx</c>, <c>frinti</c></summary>
	FloatRound,
	/// <summary><c>fcmp</c> and <c>fcmpe</c></summary>
	FloatCompare,
	/// <summary><c>fccmp</c> and <c>fccmpe</c></summary>
	FloatCompareIf,
	/// <summary><c>fcsel</c></summary>
	FloatSelect,
	/// <summary><c>fadd</c></summary>
	FloatAdd,
	/// <summary><c>fsub</c></summary>
	FloatSubtract,
	/// <summary><c>fmul</c></summary>
	FloatMultiply,
	/// <summary><c>fnmul</c></summary>
	FloatMultiplyNegate,
	/// <summary><c>fdiv</c></summary>
	FloatDivide,
	/// <summary><c>fmax</c></summary>
	FloatMaximum,
	/// <summary><c>fmin</c></summary>
	FloatMinimum,
	/// <summary><c>fmaxnm</c></summary>
	FloatMaximumNumber,
	/// <summary><c>fminnm</c></summary>
	FloatMinimumNumber,
	/// <summary><c>fmadd</c>, <c>fmsub</c>, <c>fnmadd</c>, <c>fnmsub</c>, which round only once</summary>
	FloatMultiplyAdd,
	/// <summary><c>fcvtns</c>, <c>fcvtzs</c> and so on: to an integer in a general register, limited to its range</summary>
	FloatToInteger,
	/// <summary><c>scvtf</c> and <c>ucvtf</c> from a general register</summary>
	FloatFromInteger,
	/// <summary><c>fcvtzs</c> and <c>fcvtzu</c> to a fixed-point number</summary>
	FloatToFixed,
	/// <summary><c>scvtf</c> and <c>ucvtf</c> from a fixed-point number</summary>
	FloatFromFixed,

	// Vectors. The letters of the manual are in the classes, because the same names exist several times.
	/// <summary><c>movi</c>, <c>mvni</c>, <c>orr</c>, <c>bic</c> and <c>fmov</c> with an immediate for every lane</summary>
	VectorImmediate,
	/// <summary><c>dup</c>, <c>ins</c>, <c>smov</c>, <c>umov</c></summary>
	VectorCopy,
	/// <summary><c>dup</c> of a lane to a scalar</summary>
	ScalarCopy,
	/// <summary><c>ext</c></summary>
	VectorExtract,
	/// <summary><c>zip1</c>, <c>zip2</c>, <c>uzp1</c>, <c>uzp2</c>, <c>trn1</c>, <c>trn2</c></summary>
	VectorPermute,
	/// <summary>An operation on lanes of the same size in two registers</summary>
	VectorThreeSame,
	/// <summary>The same for the lowest lane</summary>
	ScalarThreeSame,
	/// <summary>An operation on the lanes of one register</summary>
	VectorTwoMisc,
	/// <summary>The same for the lowest lane</summary>
	ScalarTwoMisc,
	/// <summary>An operation whose result has lanes of twice the size</summary>
	VectorThreeDifferent,
	/// <summary>An operation that combines all lanes of a register</summary>
	VectorAcrossLanes,
	/// <summary>An operation that combines the two lowest lanes of a register</summary>
	ScalarPairwise,
	/// <summary>A shift by a number that is a part of the instruction</summary>
	VectorShift,
	/// <summary>The same for the lowest lane</summary>
	ScalarShift,
	/// <summary>An operation of every lane with a single lane of another register</summary>
	VectorByElement,
	/// <summary>The same for the lowest lane</summary>
	ScalarByElement,
}
