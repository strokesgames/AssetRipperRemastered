using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Decides whether a value may leave the machine code: as something stored, passed, returned or compared.
/// </summary>
internal static class ValueRules
{
	private const int BooleanWidth = 8;

	/// <summary>
	/// Refuses a value that IL cannot express, with the reason that describes it best.
	/// </summary>
	/// <exception cref="StubException">The value depends on something undefined, on the stack or on the runtime.</exception>
	public static void CheckExpressible(Term value)
	{
		if (!value.Contains(TermContents.Inexpressible))
		{
			return;
		}
		if (value.Contains(TermContents.RuntimeValue))
		{
			throw FindRuntimeValue(value).ToException();
		}
		if (value.Contains(TermContents.StackAddress))
		{
			throw new StubException(StubReason.StackAddressEscapes);
		}
		throw new StubException(value.Contains(TermContents.Undefined) ? StubReason.UndefinedValue : StubReason.ReferenceUsedAsInteger);
	}

	/// <summary>
	/// Refuses a value that is not one of a type, or whose type is not supported.
	/// </summary>
	/// <remarks>
	/// Which class a reference belongs to is not checked here. The machine code does not say it, and the checker compares the types of
	/// the generated IL.
	/// </remarks>
	public static void Check(Term value, ManagedType type)
	{
		if (IsMetadataHandle(value, type))
		{
			return;
		}
		CheckSupported(type);
		CheckExpressible(value);
		if (type.Kind is ManagedTypeKind.ByReference)
		{
			if (!IsLocation(value))
			{
				throw new StubException(StubReason.ByReference, "number as an address");
			}
		}
		else if (type.Kind is ManagedTypeKind.Reference)
		{
			if (value.Kind is TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle)
			{
				throw new StubException(StubReason.NotExpressible, $"{value.Kind} as an object");
			}
			if (!value.IsReference && !value.IsZero)
			{
				throw new StubException(StubReason.UntypedMemory, "number as an object");
			}
		}
		else if (value.IsReference && value.Kind is not TermKind.MethodHandle)
		{
			// The address of a method is the only handle that IL itself puts into a native integer.
			throw new StubException(StubReason.ReferenceUsedAsInteger);
		}
	}

	/// <summary>
	/// Whether a value is the handle of a type or field. It is a structure, but IL puts it on the stack with a single instruction.
	/// </summary>
	public static bool IsMetadataHandle(Term value, ManagedType type)
	{
		return value is { Kind: TermKind.Aggregate, Arguments: [{ Kind: TermKind.TypeToken or TermKind.FieldHandle }] } && value.Type == type;
	}

	/// <summary>
	/// Whether a value is the address of a location with a type.
	/// </summary>
	private static bool IsLocation(Term value)
	{
		return value.Kind is TermKind.FieldAddress or TermKind.ElementAddress or TermKind.VariableAddress
			|| value.Type is { Kind: ManagedTypeKind.ByReference }
			|| (value.Kind is TermKind.IfThenElse && IsLocation(value.Arguments[1]) && IsLocation(value.Arguments[2]));
	}

	/// <summary>
	/// Refuses the types whose values are not enabled yet.
	/// </summary>
	public static void CheckSupported(ManagedType type)
	{
		StubReason? reason = type.Kind switch
		{
			ManagedTypeKind.Pointer => StubReason.UnsafeCode,
			ManagedTypeKind.GenericParameter => StubReason.GenericCode,
			_ => null,
		};
		if (reason is not null)
		{
			throw new StubException(reason.Value);
		}
	}

	/// <summary>
	/// The first runtime value in a term that contains one.
	/// </summary>
	public static RuntimeValue FindRuntimeValue(Term term)
	{
		while (term.Kind is not TermKind.Runtime)
		{
			term = term.Arguments.First(a => a.Contains(TermContents.RuntimeValue));
		}
		return (RuntimeValue)term.Tag!;
	}

	/// <summary>
	/// Recognizes the test whether a value is zero.
	/// </summary>
	/// <param name="condition">The condition.</param>
	/// <param name="value">The value that is tested.</param>
	/// <param name="isZeroIfTrue">Whether the value is zero if the condition holds, or if it does not.</param>
	public static bool TryGetZeroTest(Term condition, [NotNullWhen(true)] out Term? value, out bool isZeroIfTrue)
	{
		isZeroIfTrue = true;
		if (condition.Kind is TermKind.Not)
		{
			isZeroIfTrue = false;
			condition = condition.Arguments[0];
		}
		if (condition.Kind is TermKind.Equal && condition.Arguments[1].IsZero)
		{
			value = condition.Arguments[0];
			return true;
		}
		value = null;
		return false;
	}

	/// <summary>
	/// Recognizes a comparison of a variable of the runtime with zero, or a test of its lowest bit, which is the only one that a
	/// boolean uses.
	/// </summary>
	/// <param name="condition">The condition.</param>
	/// <param name="value">The value that is tested.</param>
	/// <param name="isZeroIfTrue">Whether the value is zero if the condition holds.</param>
	public static bool TryGetFlagTest(Term condition, [NotNullWhen(true)] out Term? value, out bool isZeroIfTrue)
	{
		if (TryGetZeroTest(condition, out value, out isZeroIfTrue))
		{
			return true;
		}
		isZeroIfTrue = condition.Kind is TermKind.Not;
		Term bit = isZeroIfTrue ? condition.Arguments[0] : condition;
		value = bit is { Kind: TermKind.Extract, Width: 1, Arguments: [{ Kind: TermKind.Runtime, Width: BooleanWidth } flag] } && bit.Value == UInt128.Zero ? flag : null;
		return value is not null;
	}
}
