namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The kind of value a <see cref="UsilOperand"/> refers to.
/// </summary>
internal enum UsilOperandType
{
	None,
	Null,
	Comment,

	TempRegister,
	IndexableTempRegister,
	InputRegister,
	OutputRegister,
	ResourceRegister,
	SamplerRegister,

	ConstantBuffer,

	Sampler2D,
	Sampler3D,
	SamplerCube,
	Sampler2DArray,
	SamplerCubeArray,

	InputCoverageMask,
	InputThreadGroupID,
	InputThreadID,
	InputThreadIDInGroup,
	InputThreadIDInGroupFlattened,
	InputPrimitiveID,
	InputForkInstanceID,
	InputGSInstanceID,
	InputDomainPoint,
	OutputControlPointID,
	OutputDepth,
	OutputCoverageMask,
	OutputDepthGreaterEqual,
	OutputDepthLessEqual,
	StencilRef,

	ImmediateInt,
	ImmediateFloat,
	ImmediateConstantBuffer,
	Matrix,

	/// <summary>
	/// An unordered access view register (u#).
	/// </summary>
	UavRegister,

	/// <summary>
	/// A vector built from several constant buffer parameters, such as <c>float2(_A.x, _B.y)</c>.
	/// </summary>
	Multiple,

	/// <summary>
	/// A thread group shared memory register (g#), see <see cref="UsilThreadGroupMemory"/>.
	/// </summary>
	ThreadGroupMemory,

	/// <summary>
	/// A register of one input vertex or control point (DXBC <c>v[n][r]</c> in geometry and hull shaders, <c>vicp[n][r]</c>
	/// in hull and domain shaders): <see cref="UsilOperand.RegisterIndex"/> is the register and the array index the vertex.
	/// </summary>
	InputControlPointRegister,

	/// <summary>
	/// A register of one output control point read by a hull shader's patch constant phases (DXBC <c>vocp[n][r]</c>).
	/// </summary>
	OutputControlPointRegister,

	/// <summary>
	/// A patch constant register: the outputs of a hull shader's fork and join phases, and DXBC <c>vpc[r]</c> in join phases
	/// and domain shaders. The array index is the register.
	/// </summary>
	PatchConstantRegister,

	/// <summary>
	/// The instance number of a hull shader join phase (DXBC <c>vJoinInstanceID</c>).
	/// </summary>
	InputJoinInstanceID,
}
