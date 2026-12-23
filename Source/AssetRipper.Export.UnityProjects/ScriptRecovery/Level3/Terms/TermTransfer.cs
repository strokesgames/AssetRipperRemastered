using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Builds terms again in another place, with the values that their leaves have there.
/// </summary>
/// <remarks>
/// <para>
/// The other place can be another method with a factory of its own. The original terms are only read, so any number of threads can use
/// the same ones.
/// </para>
/// <para>
/// An argument, a result, a parameter of a block or the memory means something else in each place. Such a leaf needs a value, or it is
/// an error to ask for it.
/// </para>
/// </remarks>
internal sealed class TermTransfer
{
	private readonly TermFactory target;
	private readonly Dictionary<Term, Term> values = [];

	/// <param name="target">The factory of the other place.</param>
	public TermTransfer(TermFactory target)
	{
		this.target = target;
	}

	/// <summary>
	/// Gives a term its value in the other place. Every term that contains it and was not asked for before gets the value too.
	/// </summary>
	/// <param name="original">The term. For a <see cref="bool"/> it can be the bit or the bit inside its extension.</param>
	/// <param name="value">The value, with the same width.</param>
	public void Set(Term original, Term value)
	{
		if (original.Kind is TermKind.ZeroExtend && original.Arguments[0] is { Width: 1, Type: not null } bit)
		{
			// Conditions use the bit alone.
			values[bit] = target.Truncate(value, 1);
		}
		else
		{
			values[original] = original.Width == value.Width ? value : target.Truncate(value, original.Width);
		}
	}

	/// <summary>
	/// The value of a term in the other place.
	/// </summary>
	/// <exception cref="StubException">A leaf has no value there.</exception>
	public Term Get(Term original)
	{
		if (values.TryGetValue(original, out Term? value))
		{
			return value;
		}
		if (original.Arguments.IsEmpty)
		{
			bool isLocal = original.Kind is TermKind.Argument or TermKind.Symbol or TermKind.Result or TermKind.Memory or TermKind.VariableAddress
				|| original.Contains(TermContents.Inexpressible);
			if (isLocal)
			{
				throw new StubException(StubReason.UndefinedValue, original.Kind.ToString());
			}
			value = target.Intern(original.Kind, original.Width, original.Value, original.Tag, [], []);
		}
		else
		{
			ImmutableArray<Term> arguments = [.. original.Arguments.Select(Get)];
			// What a value becomes can be a constant, and a compiler computes with constants.
			value = arguments is [Term first, Term second] && FloatFacts.TryCompute(original.Kind, first, second, out UInt128 result)
				? target.Constant(result, original.Width)
				: TermRules.Rebuild(target, original, arguments);
		}
		values.Add(original, value);
		return value;
	}
}
