using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds types for numbers. Machine code only says how wide they are.
/// </summary>
internal static class NumberTypes
{
	/// <summary>
	/// The type of a number about which nothing else is known, or null if there is none.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="width">The number of bits. A single one is a <see cref="bool"/>.</param>
	/// <param name="isFloat">Whether it is a floating-point number.</param>
	public static ManagedType? Get(ManagedModel model, int width, bool isFloat)
	{
		CorLibTypeFactory types = model.Context.CorLibTypeFactory;
		CorLibTypeSignature? type = (isFloat, width) switch
		{
			(true, 32) => types.Single,
			(true, 64) => types.Double,
			(false, 1) => types.Boolean,
			(false, 8) => types.Byte,
			(false, 16) => types.UInt16,
			(false, 32) => types.Int32,
			(false, 64) => types.Int64,
			_ => null,
		};
		return type is null ? null : model.GetManagedType(type);
	}

	/// <summary>
	/// Whether an operation yields a floating-point number.
	/// </summary>
	public static bool IsFloat(TermKind kind)
	{
		return kind is (>= TermKind.FloatAdd and <= TermKind.FloatFunction) or TermKind.ConvertFloat or TermKind.ConvertSignedToFloat;
	}

	/// <summary>
	/// Whether a value is a floating-point number, as far as it tells.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="findType">Finds the type of a value that no operation yields, or null.</param>
	public static bool IsFloat(Term value, Func<Term, ManagedType?> findType)
	{
		return IsFloat(value.Kind) || (FindUnsigned(value) is { } number ? IsFloat(number, findType) : findType(value) is { Kind: ManagedTypeKind.Float });
	}

	/// <summary>
	/// The value of which another one is the opposite or the absolute value if both are floating-point numbers. The machine code changes
	/// a single bit for that, so it looks like an operation on integers. Null if a value is made in another way.
	/// </summary>
	public static Term? FindUnsigned(Term value)
	{
		return value is { Kind: TermKind.Xor, Width: 32 or 64, Arguments: [Term number] } && value.Value == TermFactory.SignBit(value.Width) ? number : FloatFacts.FindAbsolute(value);
	}

	/// <summary>
	/// The type of a value between two others. Both have the same type, but a constant does not know its own.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="choice">The <see cref="TermKind.IfThenElse"/>.</param>
	/// <returns>Null if neither of the two tells.</returns>
	public static ManagedType? FindChoice(ManagedModel model, Term choice)
	{
		ManagedType? whenTrue = Find(choice.Arguments[1]);
		ManagedType? whenFalse = Find(choice.Arguments[2]);
		ManagedType? type = whenTrue ?? whenFalse;
		return type is not null && type.Width == choice.Width && (whenTrue is null || whenFalse is null || whenTrue == whenFalse) ? type : null;

		ManagedType? Find(Term value)
		{
			return value.IsConstant ? null
				: IsFloat(value.Kind) || (FindUnsigned(value) is { } number && IsFloat(number, t => StaticTypes.Find(model, t))) ? Get(model, value.Width, true)
				: value.Kind is TermKind.IfThenElse ? FindChoice(model, value)
				: StaticTypes.Find(model, value);
		}
	}
}
