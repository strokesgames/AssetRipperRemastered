using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Moves values between locations, which have the width of their type, and the IL stack, which has no numbers below 32 bits.
/// </summary>
internal static class IlConversions
{
	/// <summary>
	/// What a value of a type is on the stack.
	/// </summary>
	public static IlStackKind GetStackKind(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Integer when type.Width <= 32 => IlStackKind.Int32,
			ManagedTypeKind.Integer => IsNativeInteger(type) ? IlStackKind.NativeInt : IlStackKind.Int64,
			ManagedTypeKind.Pointer => IlStackKind.NativeInt,
			ManagedTypeKind.Float => type.Width == 32 ? IlStackKind.Float32 : IlStackKind.Float64,
			ManagedTypeKind.Reference => IlStackKind.Reference,
			ManagedTypeKind.ByReference => IlStackKind.ByReference,
			ManagedTypeKind.Struct => IlStackKind.Struct,
			ManagedTypeKind.GenericParameter => throw new StubException(StubReason.GenericCode),
			_ => throw IlEvaluationException.Invalid($"a value of type {type}"),
		};
	}

	/// <summary>
	/// Loads a value onto the stack: a narrow number is widened with the sign of its type.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="term">The value, with the width of the type.</param>
	/// <param name="type">The type of the location.</param>
	public static IlValue FromLocation(TermFactory terms, Term term, ManagedType type)
	{
		IlStackKind kind = GetStackKind(type);
		if (term.Width != type.Width)
		{
			throw new ArgumentException($"{term} does not have the width of {type}.", nameof(term));
		}
		if (kind is not IlStackKind.Int32)
		{
			return new IlValue(term, kind, kind is IlStackKind.Reference or IlStackKind.ByReference or IlStackKind.Struct ? type : null);
		}
		Term widened = type.IsSigned ? terms.SignExtend(term, 32) : terms.ZeroExtend(term, 32);
		return new IlValue(widened, kind, type.IsBoolean ? type : null);
	}

	/// <summary>
	/// The value that a location of a type gets from the stack: a number is cut to the width of the type.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="value">The value on the stack.</param>
	/// <param name="type">The type of the location, which may be a local, a field, a parameter or a return value.</param>
	/// <exception cref="IlEvaluationException">A value of that type cannot be stored there.</exception>
	public static Term ToLocation(ManagedModel model, TermFactory terms, IlValue value, ManagedType type)
	{
		if (!Fits(model, value, type))
		{
			throw IlEvaluationException.Invalid($"{Describe(value)} is used as {type}");
		}
		return value.Kind is IlStackKind.Int32 ? terms.Truncate(value.Term, type.Width) : value.Term;
	}

	/// <summary>
	/// Whether a location of a type can hold a value, by the rules of the IL verifier.
	/// </summary>
	private static bool Fits(ManagedModel model, IlValue value, ManagedType type)
	{
		if (type.Kind is ManagedTypeKind.Void || GetStackKind(type) != value.Kind)
		{
			return false;
		}
		return value.Kind switch
		{
			// Any other number would be a bool that is neither true nor false. C# has no way to write that.
			IlStackKind.Int32 => !type.IsBoolean || value.IsBoolean,
			IlStackKind.Reference => FitsReference(model, value, type),
			IlStackKind.ByReference => IsSamePointer(value.Type, type),
			IlStackKind.Struct => value.Type == type,
			_ => true,
		};
	}

	/// <summary>
	/// Whether a location can hold a reference. A value of a generic parameter only fits where the same parameter is declared, and a boxed
	/// one everywhere else.
	/// </summary>
	private static bool FitsReference(ManagedModel model, IlValue value, ManagedType type)
	{
		if (value.Type is null)
		{
			return type.Parameter is null || GenericConstraints.GetRestriction(model, type.Parameter) is ParameterRestriction.Reference;
		}
		return value.Type.Parameter is null || value.IsBoxed != (value.Type == type)
			? model.IsAssignable(value.Type, type)
			: false;
	}

	/// <summary>
	/// Whether two managed pointers point to the same type. The verifier does not care about signs, so neither do compilers.
	/// </summary>
	private static bool IsSamePointer(ManagedType? a, ManagedType b)
	{
		return a == b || (a?.ElementType is { Kind: ManagedTypeKind.Integer, IsBoolean: false } from
			&& b.ElementType is { Kind: ManagedTypeKind.Integer, IsBoolean: false } to
			&& from.Width == to.Width && GetStackKind(from) == GetStackKind(to));
	}

	private static bool IsNativeInteger(ManagedType type)
	{
		return !type.IsEnum && type.Definition?.Name?.Value is "IntPtr" or "UIntPtr";
	}

	private static string Describe(IlValue value)
	{
		return value.Type is null ? $"a value of kind {value.Kind}" : value.Type.ToString();
	}
}
