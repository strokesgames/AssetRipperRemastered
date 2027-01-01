using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Lets the evaluator look into called methods.
/// </summary>
/// <remarks>
/// A native compiler can put the code of a small method into its callers. The comparison with original IL has to find such calls, and the
/// checker knows from the <see cref="Engine.Witness"/> which ones they are.
/// </remarks>
internal interface IIlExpansion
{
	/// <summary>
	/// Evaluates a method in place of its call.
	/// </summary>
	/// <param name="caller">The state of the method that contains the call.</param>
	/// <param name="index">The index of the call.</param>
	/// <param name="method">The method that is called directly.</param>
	/// <param name="arguments">The IL arguments.</param>
	/// <param name="evaluate">Evaluates IL from a state until it returns or throws.</param>
	/// <returns>How the method ends, or null if the call stays a call.</returns>
	IlExit? Evaluate(IlState caller, int index, ManagedMethod method, ImmutableArray<Term> arguments, Func<IlState, IlExit> evaluate);

	/// <summary>
	/// Makes a structure with a constructor whose code is known.
	/// </summary>
	/// <param name="index">The index of the instruction.</param>
	/// <param name="constructor">The constructor.</param>
	/// <param name="arguments">The IL arguments without the object.</param>
	/// <returns>The structure, or null if the constructor has to fill a variable.</returns>
	Term? Construct(int index, ManagedMethod constructor, ImmutableArray<Term> arguments);

	/// <summary>
	/// Creates a variable for the structure that a constructor fills.
	/// </summary>
	/// <returns>The address of the variable, or null if the constructor has to fill one of the machine code.</returns>
	Term? CreateVariable(ManagedType type);

	/// <summary>
	/// The method that a virtual call reaches because the object was just created, or null if the call goes through the table.
	/// </summary>
	ManagedMethod? FindTarget(ManagedMethod method, Term receiver)
	{
		return null;
	}

	/// <summary>
	/// Prepares a local or argument in memory that gets another value as a whole. A compiler can use one variable for two of the source.
	/// </summary>
	void Overwrite(IlState state, IlSlot slot)
	{
	}

	/// <summary>
	/// Does the same for the variables that a method gets for its <c>out</c> parameters.
	/// </summary>
	/// <returns>The arguments with the addresses that count.</returns>
	ImmutableArray<Term> Overwrite(IlState state, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		return arguments;
	}
}
