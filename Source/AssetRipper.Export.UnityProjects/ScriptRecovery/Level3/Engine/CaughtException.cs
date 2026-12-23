using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The object that a handler gets.
/// </summary>
internal static class CaughtException
{
	/// <summary>
	/// The number of the object among the symbols of its block, which is out of reach of the parameters.
	/// </summary>
	private const int Number = 0x7FFFFFFF;

	/// <summary>
	/// The object in the block where a handler starts.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="model">The types of the game.</param>
	/// <param name="block">The number of the block.</param>
	public static Term Create(TermFactory terms, ManagedModel model, int block)
	{
		return terms.Symbol(block, Number, 64, model.ExceptionType);
	}

	/// <summary>
	/// Whether a term is the object of some handler.
	/// </summary>
	public static bool IsCaught(Term term)
	{
		return term.Kind is TermKind.Symbol && (int)(term.Value & uint.MaxValue) == Number;
	}

	/// <summary>
	/// Whether every object that a handler can get is an instance of a type. IL2CPP throws nothing but objects of
	/// <see cref="Exception"/> and of classes that are derived from it.
	/// </summary>
	public static bool IsAlwaysInstance(ManagedModel model, ManagedType type)
	{
		return type == model.ExceptionType || type == model.ObjectType;
	}

	/// <summary>
	/// The condition that an object is an instance of a type, which is known for the object of a handler and some types.
	/// </summary>
	public static Term IsInstance(TermFactory terms, ManagedModel model, Term reference, ManagedType type)
	{
		return IsCaught(reference) && IsAlwaysInstance(model, type) ? terms.True : terms.IsInstance(reference, type);
	}

	/// <summary>
	/// Whether a condition asks for a type that every exception has, about a value that is an exception for certain.
	/// </summary>
	public static bool IsCertain(ManagedModel model, Term condition, Func<Term, bool> isNotNull)
	{
		return condition is { Kind: TermKind.IsInstance, Tag: ManagedType type, Arguments: [Term reference] } && IsAlwaysInstance(model, type)
			&& reference.Type == model.ExceptionType && isNotNull(reference);
	}
}
