using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Frozen;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A function of the C library that computes a floating-point number from one or two others.
/// </summary>
/// <param name="Function">What it computes.</param>
/// <param name="Width">The number of bits of its operands and its result, 32 or 64.</param>
internal readonly record struct NativeNumberFunction(NumberFunction Function, int Width)
{
	/// <summary>
	/// The functions by their names, which end with <c>f</c> for 32 bits.
	/// </summary>
	private static readonly FrozenDictionary<string, NumberFunction> Names = new Dictionary<string, NumberFunction>(StringComparer.Ordinal)
	{
		["fabs"] = NumberFunction.Absolute,
		["sqrt"] = NumberFunction.SquareRoot,
		["floor"] = NumberFunction.Floor,
		["ceil"] = NumberFunction.Ceiling,
		["fmod"] = NumberFunction.Remainder,
		["sin"] = NumberFunction.Sine,
		["cos"] = NumberFunction.Cosine,
		["tan"] = NumberFunction.Tangent,
		["asin"] = NumberFunction.ArcSine,
		["acos"] = NumberFunction.ArcCosine,
		["atan"] = NumberFunction.ArcTangent,
		["atan2"] = NumberFunction.ArcTangentOfPoint,
		["sinh"] = NumberFunction.HyperbolicSine,
		["cosh"] = NumberFunction.HyperbolicCosine,
		["tanh"] = NumberFunction.HyperbolicTangent,
		["exp"] = NumberFunction.Exponential,
		["log"] = NumberFunction.Logarithm,
		["log10"] = NumberFunction.Logarithm10,
		["pow"] = NumberFunction.Power,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	/// <summary>
	/// The number of operands.
	/// </summary>
	public int OperandCount => FloatRules.GetOperandCount(Function);

	/// <summary>
	/// The function with a name, or null if it is none of these.
	/// </summary>
	public static NativeNumberFunction? Find(string name)
	{
		if (Names.TryGetValue(name, out NumberFunction function))
		{
			return new NativeNumberFunction(function, 64);
		}
		return name.EndsWith('f') && Names.TryGetValue(name[..^1], out function) ? new NativeNumberFunction(function, 32) : null;
	}
}
