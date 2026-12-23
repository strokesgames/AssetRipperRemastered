namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The value of a register while code is followed. An undefined one is only a number until somebody reads it.
/// </summary>
/// <remarks>
/// A call leaves most registers undefined, and nearly none of them is ever read. Copies of a value have the same number and get the
/// same term for it, whichever is read first.
/// </remarks>
internal struct RegisterValue
{
	private readonly int number;
	private Term? value;

	/// <summary>
	/// Whether it is an undefined value that nobody has read.
	/// </summary>
	public readonly bool IsUnread => value is null;

	/// <summary>
	/// Whether the value certainly has no undefined part.
	/// </summary>
	public readonly bool IsDefined => value is not null && !value.Contains(TermContents.Undefined);

	/// <summary>
	/// The number of a value without a defined part.
	/// </summary>
	private readonly int Number => value is null ? number : (int)value.Value;

	/// <summary>
	/// Whether the value has no defined part.
	/// </summary>
	public readonly bool IsUndefined => value is null or { Kind: TermKind.Undefined };

	public RegisterValue(Term value)
	{
		this.value = value;
	}

	/// <summary>
	/// Creates a new undefined value.
	/// </summary>
	public RegisterValue(TermFactory terms)
	{
		number = terms.ReserveUndefined();
	}

	/// <summary>
	/// The term for the value.
	/// </summary>
	/// <param name="terms">The factory that all values of the method come from.</param>
	/// <param name="width">The width of the register, which has to be the same every time.</param>
	public Term Get(TermFactory terms, int width)
	{
		return value ??= terms.Undefined(number, width);
	}

	/// <summary>
	/// The value after its term has been replaced. One that nobody has read stays as it is.
	/// </summary>
	public readonly RegisterValue Simplify(Func<Term, Term> simplify)
	{
		return value is null ? this : new RegisterValue(simplify(value));
	}

	/// <summary>
	/// Whether two values are the same undefined one, which nobody has read.
	/// </summary>
	public readonly bool IsSameUnread(RegisterValue other)
	{
		return value is null && other.value is null && number == other.number;
	}

	/// <summary>
	/// Whether both have the same term, or would get it.
	/// </summary>
	public readonly bool IsSameAs(RegisterValue other)
	{
		return (value is not null && value == other.value) || IsSameUndefined(other);
	}

	/// <summary>
	/// Whether both values are the same undefined one, no matter who has read it.
	/// </summary>
	public readonly bool IsSameUndefined(RegisterValue other)
	{
		return IsUndefined && other.IsUndefined && Number == other.Number;
	}
}
