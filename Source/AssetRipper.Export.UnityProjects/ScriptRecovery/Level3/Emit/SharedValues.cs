using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Which values of a block are used where, and which are computed once and used several times.
/// </summary>
internal sealed class SharedValues
{
	private readonly Dictionary<Term, int> uses = [];
	private readonly Dictionary<Term, List<int>> roots = [];
	private readonly List<Term> leaves = [];
	private readonly LiftedBlock block;
	private readonly ImmutableArray<Term> passed;
	private readonly bool isReadOnce;

	/// <summary>
	/// All loads, results and array lengths that the block uses, each once and the inner ones first.
	/// </summary>
	public IReadOnlyList<Term> Leaves => leaves;

	/// <summary>
	/// The number that stands for the end of the block, where the value of the exit is used.
	/// </summary>
	public int Exit => block.Effects.Length;

	/// <summary>
	/// The number that stands for the ways out of the block, where values for the next blocks are used.
	/// </summary>
	public int Edges => block.Effects.Length + 1;

	/// <summary>
	/// Looks through everything that a block computes.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="passed">The values that go into the locals of later blocks.</param>
	/// <param name="isReadOnce">Whether a value that is read from memory must not be read again, see <see cref="ThreadedCode"/>.</param>
	public SharedValues(LiftedBlock block, ImmutableArray<Term> passed, bool isReadOnce = false)
	{
		this.block = block;
		this.passed = passed;
		this.isReadOnce = isReadOnce;
		HashSet<Term> visited = [];
		for (int root = 0; root <= Edges; root++)
		{
			HashSet<Term> visitedInRoot = [];
			List<Term> found = [];
			foreach (Term value in GetValues(root))
			{
				CountUses(value, visited);
				TermLeaves.Collect(value, null, visitedInRoot, found);
			}
			foreach (Term leaf in found)
			{
				if (!roots.TryGetValue(leaf, out List<int>? users))
				{
					users = [];
					roots.Add(leaf, users);
					leaves.Add(leaf);
				}
				users.Add(root);
			}
		}
	}

	/// <summary>
	/// The values that the statement for an effect computes, that of the exit behind the last effect, or those that are passed on.
	/// </summary>
	/// <remarks>
	/// The object of a null check is not among them, because the check happens together with another use of the object.
	/// </remarks>
	public IReadOnlyList<Term> GetValues(int root)
	{
		if (root == Edges)
		{
			return passed;
		}
		if (root == Exit)
		{
			return block.Exit.Value is { } value ? [value] : [];
		}
		Effect effect = block.Effects[root];
		return effect.Kind is EffectKind.NullCheck ? [] : effect.Arguments;
	}

	/// <summary>
	/// The numbers of the effects that use a load or a result, in order. <see cref="Exit"/> and <see cref="Edges"/> count as effects.
	/// </summary>
	public IReadOnlyList<int> GetUsers(Term leaf)
	{
		return roots.TryGetValue(leaf, out List<int>? users) ? users : [];
	}

	/// <summary>
	/// The type of a local for a value that is the result of an operation and used more than once, or null if it needs none.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="term">The value.</param>
	/// <param name="findType">Finds the type of a value that no operation yields, or null.</param>
	public ManagedType? GetSharedType(ManagedModel model, Term term, Func<Term, ManagedType?> findType)
	{
		if (IsReadOnce(term))
		{
			return (ManagedType)term.Tag!;
		}
		if (uses.GetValueOrDefault(term) < 2)
		{
			return null;
		}
		return term.Kind switch
		{
			TermKind.Xor or TermKind.ZeroExtend when NumberTypes.FindUnsigned(term) is { } number && NumberTypes.IsFloat(number, findType) => NumberTypes.Get(model, term.Width, true),
			(>= TermKind.Linear and <= TermKind.ShiftRightSigned) or TermKind.ConvertFloatToSigned when term.Width > 1 => NumberTypes.Get(model, term.Width, false),
			TermKind.IfThenElse when term.Width > 1 => NumberTypes.FindChoice(model, term),
			_ => NumberTypes.IsFloat(term.Kind) ? NumberTypes.Get(model, term.Width, true) : null,
		};
	}

	/// <summary>
	/// Whether a value is used more than once and still must be read a single time.
	/// </summary>
	public bool IsReadOnce(Term term)
	{
		return isReadOnce && term.Kind is TermKind.Load && uses.GetValueOrDefault(term) > 1;
	}

	private void CountUses(Term term, HashSet<Term> visited)
	{
		uses[term] = uses.GetValueOrDefault(term) + 1;
		if (visited.Add(term))
		{
			foreach (Term operand in TermLeaves.GetOperands(term))
			{
				CountUses(operand, visited);
			}
		}
	}
}
