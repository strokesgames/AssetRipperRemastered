namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The functions of the C library that take and return floating-point numbers and that C# has as methods of its own.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP writes a call of such a function wherever the source calls the method of <c>System.Math</c>, <c>System.MathF</c> or
/// <c>UnityEngine.Mathf</c> with the same meaning, and never anywhere else. They have no effects and always give the same result for
/// the same number, so a compiler may move, join or drop the calls.
/// </para>
/// <para>
/// The first ones are exact and have terms of their own. The last bits of the others depend on the library, so a
/// <see cref="TermKind.FloatFunction"/> only says which function of which width was used: <c>(float)sin(x)</c> is not <c>sinf(x)</c>.
/// </para>
/// </remarks>
internal enum NumberFunction
{
	/// <summary>The number without its sign.</summary>
	Absolute,
	SquareRoot,
	/// <inheritdoc cref="FloatRounding.Floor"/>
	Floor,
	/// <inheritdoc cref="FloatRounding.Ceiling"/>
	Ceiling,
	/// <inheritdoc cref="FloatRounding.ToEven"/>
	RoundToEven,
	/// <summary>The remainder of the first number divided by the second. C# has an operator for it.</summary>
	Remainder,

	Sine,
	Cosine,
	Tangent,
	ArcSine,
	ArcCosine,
	ArcTangent,
	/// <summary>The angle of a point, given as y and x.</summary>
	ArcTangentOfPoint,
	HyperbolicSine,
	HyperbolicCosine,
	HyperbolicTangent,
	Exponential,
	Logarithm,
	Logarithm10,
	/// <summary>The first number to the power of the second.</summary>
	Power,
}
