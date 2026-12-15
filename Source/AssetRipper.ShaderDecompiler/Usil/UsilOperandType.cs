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
}
