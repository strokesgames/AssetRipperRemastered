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
	/// Which sources are 64-bit values: each is two uint components, the low and the high word, read as
	/// <c>asdouble(low, high)</c> for a double and combined into a <c>uint64_t</c> or <c>int64_t</c> for an integer. Null
	/// when there are none.
	/// </summary>
	public IReadOnlyList<UsilWideKind>? WideArguments { get; set; }

	/// <summary>
	/// Whether the result is a 64-bit value, stored as its low and high word in the two destination components.
	/// </summary>
	public UsilWideKind WideResult { get; set; }

	/// <summary>
	/// The form of source <paramref name="index"/>, see <see cref="WideArguments"/>.
	/// </summary>
	public UsilWideKind GetWideArgument(int index)
	{
		return WideArguments is { } wides && index < wides.Count ? wides[index] : UsilWideKind.None;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name;
	}
}

/// <summary>
/// The 64-bit forms of an <see cref="UsilIntrinsic"/> argument or result, which take two uint components.
/// </summary>
internal enum UsilWideKind
{
	/// <summary>
	/// A 32-bit value in one component.
	/// </summary>
	None,
	/// <summary>
	/// A double.
	/// </summary>
	Double,
	/// <summary>
	/// An unsigned 64-bit integer.
	/// </summary>
	UInt64,
	/// <summary>
	/// A signed 64-bit integer.
	/// </summary>
	Int64,
}
