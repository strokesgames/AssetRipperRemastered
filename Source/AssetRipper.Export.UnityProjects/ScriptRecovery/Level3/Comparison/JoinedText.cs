using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// A text that is put together from other texts and values.
/// </summary>
/// <remarks>
/// A compiler can write <c>$"{a}: {b}"</c> with <see cref="string.Format(string, object, object)"/> or with one of the overloads of
/// <see cref="string.Concat(string, string)"/>, with an array or without, and with the texts of the numbers or with boxes. All of them give
/// the same parts here. Two objects of this class are equal if all their parts are.
/// </remarks>
internal sealed class JoinedText : IEquatable<JoinedText>
{
	private readonly ImmutableArray<TextPart> parts;

	private JoinedText(ImmutableArray<TextPart> parts)
	{
		this.parts = parts;
	}

	/// <summary>
	/// The value of a text with some parts.
	/// </summary>
	public static Term Create(TermFactory terms, IEnumerable<TextPart> parts)
	{
		List<TextPart> result = [];
		foreach (TextPart part in parts.SelectMany(Split))
		{
			if (part.Literal is not null && result is [.., { Literal: { } previous }])
			{
				result[^1] = new TextPart(previous + part.Literal, null, null, "");
			}
			else if (part.Literal is not { Length: 0 })
			{
				result.Add(part);
			}
		}
		return result switch
		{
			[] => terms.StringLiteral(""),
			[{ Literal: { } only }] => terms.StringLiteral(only),
			_ => terms.Runtime(new JoinedText([.. result]), 64),
		};
	}

	/// <summary>
	/// Whether a value certainly is a text or null.
	/// </summary>
	public static bool IsText(ManagedModel model, Term term)
	{
		return term.Kind is TermKind.StringLiteral || term.IsZero || term.Type == model.StringType || term is { Kind: TermKind.Runtime, Tag: JoinedText };
	}

	/// <summary>
	/// A text for the values in one particular state.
	/// </summary>
	/// <param name="describe">Gives the text of a value, whose type is null if it is a text itself.</param>
	public string Describe(Func<Term, ManagedType?, string> describe)
	{
		return string.Join(" + ", parts.Select(p => p.Literal is not null ? $"\"{p.Literal}\"" : $"{p.Type}{p.Format} {describe.Invoke(p.Value!, p.Type)}"));
	}

	/// <summary>
	/// Uses what is known on a path for the values in all texts.
	/// </summary>
	public static (IReadOnlyList<Effect> Effects, Term? Result) Apply(TermFactory terms, PathConditions conditions, IReadOnlyList<Effect> effects, Term? result)
	{
		Dictionary<Term, Term> changed = [];
		HashSet<Term> visited = [];
		foreach (Term term in effects.SelectMany(e => e.Arguments).Concat(result is null ? [] : [result]))
		{
			Visit(term);
		}
		return changed.Count == 0
			? (effects, result)
			: ([.. effects.Select(e => e.Change([.. e.Arguments.Select(a => terms.Substitute(a, changed))]))], result is null ? null : terms.Substitute(result, changed));

		void Visit(Term term)
		{
			if (!visited.Add(term))
			{
				return;
			}
			if (term is { Kind: TermKind.Runtime, Tag: JoinedText text })
			{
				Term now = Create(terms, text.parts.Select(p => p is { Value: { } value, Type: { } type } ? TextPart.Create(conditions.Apply(value), type, p.Format)
					: p.Value is null ? p
					: p with { Value = conditions.Apply(p.Value) }));
				if (now != term)
				{
					changed.Add(term, now);
				}
				return;
			}
			foreach (Term argument in term.Arguments)
			{
				Visit(argument);
			}
		}
	}

	public bool Equals(JoinedText? other)
	{
		return other is not null && parts.SequenceEqual(other.parts);
	}

	public override bool Equals(object? obj)
	{
		return Equals(obj as JoinedText);
	}

	public override int GetHashCode()
	{
		HashCode hash = new();
		foreach (TextPart part in parts)
		{
			hash.Add(part);
		}
		return hash.ToHashCode();
	}

	public override string ToString()
	{
		return string.Join(" + ", parts.Select(p => p.Literal is not null ? $"\"{p.Literal}\"" : $"{p.Type}{p.Format}({p.Value})"));
	}

	private static IEnumerable<TextPart> Split(TextPart part)
	{
		if (part is not { Value: { } value, Type: null })
		{
			return [part];
		}
		return value switch
		{
			{ IsZero: true } => [],
			{ Kind: TermKind.StringLiteral, Tag: string text } => [new TextPart(text, null, null, "")],
			{ Kind: TermKind.Runtime, Tag: JoinedText inner } => inner.parts,
			_ => [part],
		};
	}
}
