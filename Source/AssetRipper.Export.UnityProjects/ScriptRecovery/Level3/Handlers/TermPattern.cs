using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Compares the values of a handler with those of other code that may be a copy of it.
/// </summary>
/// <remarks>
/// A parameter of the handler stands for any value, but always for the same one.
/// </remarks>
internal sealed class TermPattern
{
	private readonly LiftedBlock handler;
	private readonly Term? exception;
	private readonly Term?[] values;

	/// <summary>
	/// What each parameter stands for, or null as long as nothing has used it.
	/// </summary>
	public IReadOnlyList<Term?> Values => values;

	/// <param name="handler">The block where the handler starts.</param>
	/// <param name="exception">The exception of the other code if that is a handler too, otherwise null.</param>
	public TermPattern(LiftedBlock handler, Term? exception = null)
	{
		this.handler = handler;
		this.exception = exception;
		values = new Term?[handler.Parameters.Length];
	}

	/// <summary>
	/// Whether a value of the handler can be that of the other code. If so, the parameters in it keep their values.
	/// </summary>
	public bool TryMatch(Term own, Term other)
	{
		Term?[] before = [.. values];
		// Terms share their parts, and a pair that was the same once is the same again.
		if (Match(own, other, []))
		{
			return true;
		}
		before.CopyTo(values, 0);
		return false;
	}

	/// <summary>
	/// Whether an effect of the handler can be that of the other code.
	/// </summary>
	public bool TryMatch((Effect Effect, ImmutableArray<Term> Arguments) own, (Effect Effect, ImmutableArray<Term> Arguments) other)
	{
		return own.Effect.Kind == other.Effect.Kind
			&& own.Effect.Type == other.Effect.Type
			&& own.Effect.Method == other.Effect.Method
			&& own.Effect.Exception == other.Effect.Exception
			&& own.Arguments.Length == other.Arguments.Length
			&& own.Arguments.Zip(other.Arguments).All(p => TryMatch(p.First, p.Second));
	}

	/// <summary>
	/// A value of the handler, as far as it is known in the other code.
	/// </summary>
	public Term Bind(TermFactory terms, Term own)
	{
		Dictionary<Term, Term> known = [];
		for (int i = 0; i < values.Length; i++)
		{
			if (values[i] is { } value)
			{
				known.Add(handler.Parameters[i], value);
			}
		}
		return terms.Substitute(own, known);
	}

	private bool Match(Term own, Term other, HashSet<(Term, Term)> matched)
	{
		int parameter = handler.Parameters.IndexOf(own);
		if (parameter >= 0)
		{
			values[parameter] ??= other;
			return values[parameter] == other;
		}
		if (exception is not null && own == handler.Exception)
		{
			return other == exception;
		}
		if (own == other)
		{
			return true;
		}
		if (own.Kind != other.Kind || own.Width != other.Width || own.Value != other.Value || !Equals(own.Tag, other.Tag) || own.Arguments.Length != other.Arguments.Length
			|| !own.Factors.SequenceEqual(other.Factors) || own.Arguments.IsEmpty)
		{
			return false;
		}
		if (matched.Contains((own, other)))
		{
			return true;
		}
		bool result = own.Arguments.Zip(other.Arguments).All(p => Match(p.First, p.Second, matched));
		if (result)
		{
			matched.Add((own, other));
		}
		return result;
	}
}
