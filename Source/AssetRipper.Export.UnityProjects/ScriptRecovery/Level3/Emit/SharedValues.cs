using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Which values of a block are used where, and which are computed once and used several times.
/// </summary>
internal sealed class SharedValues
{
	private readonly Dictionary<Term, int> uses = [];
	private readonly Dictionary<Term, List<int>> roots = [];
	private readonly List<Term> leaves = [];

	/// <summary>
	/// All loads, results and array lengths that the block uses, each once and the inner ones first.
	/// </summary>
	public IReadOnlyList<Term> Leaves => leaves;

	/// <summary>
	/// Looks through everything that a block computes.
	/// </summary>
	public SharedValues(LiftedBlock block)
	{
		HashSet<Term> visited = [];
		for (int root = 0; root <= block.Effects.Length; root++)
		{
			HashSet<Term> visitedInRoot = [];
			List<Term> found = [];
			foreach (Term value in GetValues(block, root))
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
	/// The values that the statement for an effect computes, or those of the exit behind the last effect.
	/// </summary>
	/// <remarks>
	/// The object of a null check is not among them, because the check happens together with another use of the object.
	/// </remarks>
	public static IEnumerable<Term> GetValues(LiftedBlock block, int root)
	{
		if (root == block.Effects.Length)
		{
			return block.Exit.Value is { } value ? [value] : [];
		}
		Effect effect = block.Effects[root];
		return effect.Kind is EffectKind.NullCheck ? [] : effect.Arguments;
	}

	/// <summary>
	/// The numbers of the effects that use a load or a result, in order. The end of the block counts as an effect.
	/// </summary>
	public IReadOnlyList<int> GetUsers(Term leaf)
	{
		return roots.TryGetValue(leaf, out List<int>? users) ? users : [];
	}

	/// <summary>
	/// The type of a local for a value that is the result of an operation and used more than once, or null if it needs none.
	/// </summary>
	public ManagedType? GetSharedType(ManagedModel model, Term term)
	{
		bool isInteger = term.Kind is (>= TermKind.Linear and <= TermKind.ShiftRightSigned) or TermKind.ConvertFloatToSigned;
		bool isFloat = term.Kind is (>= TermKind.FloatAdd and <= TermKind.FloatFunction) or TermKind.ConvertFloat or TermKind.ConvertSignedToFloat;
		if (uses.GetValueOrDefault(term) < 2 || (!isInteger && !isFloat))
		{
			return null;
		}
		CorLibTypeFactory types = model.Context.CorLibTypeFactory;
		CorLibTypeSignature? type = (isFloat, term.Width) switch
		{
			(true, 32) => types.Single,
			(true, 64) => types.Double,
			(false, 8) => types.Byte,
			(false, 16) => types.UInt16,
			(false, 32) => types.Int32,
			(false, 64) => types.Int64,
			_ => null,
		};
		return type is null ? null : model.GetManagedType(type);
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
