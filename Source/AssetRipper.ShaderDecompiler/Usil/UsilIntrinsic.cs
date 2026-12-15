namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The HLSL function a <see cref="UsilInstructionType.Intrinsic"/> instruction calls, with the types it reads its sources
/// as and returns its result as.
/// </summary>
/// <remarks>
/// <para>
/// Intrinsics cover the operations that are one HLSL function call with no DXBC equivalent in USIL, such as the wave and
/// quad operations of Shader Model 6, attribute evaluation, sample positions and memory barriers. The register storage
/// analysis and the HLSL writer both read the kinds from here, see <see cref="UsilInstructionKinds"/>.
/// </para>
/// <para>
/// A <see cref="UsilValueKind.Bool"/> source is tested against zero, as DXBC conditions are, and a bool result is stored as
/// the all-ones or zero mask that comparisons produce. A result with several components, such as the uint4 of
/// <c>WaveActiveBallot</c>, is selected by the destination mask: component <c>i</c> of the result goes to the destination
/// lane that names component <c>i</c>.
/// </para>
/// </remarks>
internal sealed class UsilIntrinsic
{
	/// <summary>
	/// Creates an intrinsic call.
	/// </summary>
	/// <param name="name">The HLSL function or method name.</param>
	/// <param name="resultKind">The type of the result, or null for a function without one.</param>
	/// <param name="argumentKinds">The type each source operand is read as.</param>
	public UsilIntrinsic(string name, UsilValueKind? resultKind, params UsilValueKind[] argumentKinds)
	{
		Name = name;
		ResultKind = resultKind;
		ArgumentKinds = argumentKinds;
	}

	/// <summary>
	/// The HLSL function or method name, such as WaveActiveSum.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The type of the result, or null for a function without one, such as a barrier.
	/// </summary>
	public UsilValueKind? ResultKind { get; }

	/// <summary>
	/// The type each source operand is read as.
	/// </summary>
	public IReadOnlyList<UsilValueKind> ArgumentKinds { get; }

	/// <summary>
	/// The number of components the function returns.
	/// </summary>
	public int ResultComponents { get; set; } = 1;

	/// <summary>
	/// Whether the function is a method of the resource in the first source operand, such as
	/// <c>Texture2DMS.GetSamplePosition</c>.
	/// </summary>
	public bool IsResourceMethod { get; set; }

	/// <summary>
	/// Whether the first source operand is a pixel shader input that must be passed as the input attribute itself, as the
	/// <c>EvaluateAttribute</c> functions require, instead of its copy in an input register variable.
	/// </summary>
	public bool ReadsInputAttribute { get; set; }

	/// <summary>
	/// The Unity <c>#pragma require</c> feature the function needs, such as WaveBasic, or null when Shader Model 5 has it.
	/// </summary>
	public string? RequiredFeature { get; set; }

	/// <summary>
	/// An expression to write instead of a call of <see cref="Name"/>, with <c>{0}</c>, <c>{1}</c> and so on for the
	/// arguments, such as <c>{0} + {1}</c>; null for a function call.
	/// </summary>
	public string? Template { get; set; }

	/// <summary>
	/// The sources that are double precision values: each is two uint components, the low and the high word, read as
	/// <c>asdouble(low, high)</c>. Null when there are none.
	/// </summary>
	public IReadOnlyList<bool>? DoubleArguments { get; set; }

	/// <summary>
	/// Whether the result is a double precision value, stored as its low and high word in the two destination components
	/// with <c>asuint(value, low, high)</c>.
	/// </summary>
	public bool ResultIsDouble { get; set; }

	/// <summary>
	/// Whether source <paramref name="index"/> is a double precision value, see <see cref="DoubleArguments"/>.
	/// </summary>
	public bool IsDoubleArgument(int index)
	{
		return DoubleArguments is { } doubles && index < doubles.Count && doubles[index];
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name;
	}
}
