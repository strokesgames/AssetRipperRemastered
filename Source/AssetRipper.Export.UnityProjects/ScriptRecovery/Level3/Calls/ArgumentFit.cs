using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Whether a caller can mean a method by what it passes.
/// </summary>
/// <remarks>
/// The answer is "no" only if the method is impossible, because the last method that is left counts as proven. A number says almost
/// nothing about its type, so mostly references decide.
/// </remarks>
internal static class ArgumentFit
{
	/// <summary>
	/// Whether the arguments could be those of a method.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="arguments">What the caller passes, read as the method would.</param>
	public static bool IsPossible(ManagedModel model, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (method.HasThis && arguments[0].IsZero)
		{
			return false;
		}
		for (int i = 0; i < arguments.Length; i++)
		{
			if (!IsPossible(model, method.ArgumentTypes[i], arguments[i]))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsPossible(ManagedModel model, ManagedType type, Term argument)
	{
		if (argument.Contains(TermContents.Undefined | TermContents.RuntimeValue | TermContents.ReferenceArithmetic))
		{
			// A part of a reference is what a method for a smaller number would read.
			return false;
		}
		if (argument.Contains(TermContents.StackAddress))
		{
			return type.Kind is ManagedTypeKind.ByReference or ManagedTypeKind.Pointer or ManagedTypeKind.Struct;
		}
		return type.Kind switch
		{
			ManagedTypeKind.Reference => IsPossibleReference(model, type, argument),
			ManagedTypeKind.ByReference => IsPossibleAddress(model, type, argument),
			ManagedTypeKind.Integer => !argument.IsReference || (argument.Kind is TermKind.MethodHandle && type.Width == 64),
			ManagedTypeKind.Float => !argument.IsReference && !IsHalfOfDouble(argument),
			_ => true,
		};
	}

	private static bool IsPossibleReference(ManagedModel model, ManagedType type, Term argument)
	{
		if (argument.IsZero)
		{
			return true;
		}
		if (!argument.IsReference || argument.Kind is TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle)
		{
			return false;
		}
		return StaticTypes.Find(model, argument) is not { } actual || model.IsAssignable(actual, type);
	}

	private static bool IsPossibleAddress(ManagedModel model, ManagedType type, Term argument)
	{
		return argument.IsReference && (StaticTypes.Find(model, argument) is not { } actual || actual == type);
	}

	/// <summary>
	/// Whether a 32-bit number is the lower half of a 64-bit one, which no conversion leaves in a register.
	/// </summary>
	private static bool IsHalfOfDouble(Term argument)
	{
		return argument.Kind is TermKind.Extract && argument.Arguments[0].Type is { Kind: ManagedTypeKind.Float };
	}
}
