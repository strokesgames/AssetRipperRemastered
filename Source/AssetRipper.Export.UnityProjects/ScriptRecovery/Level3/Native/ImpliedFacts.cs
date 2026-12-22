using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What follows from the way that a branch takes.
/// </summary>
internal static class ImpliedFacts
{
	/// <summary>
	/// Adds the references that are not null if a condition holds, or if it does not.
	/// </summary>
	public static void AddNonNull(HashSet<Term> nonNull, Term condition, bool isTrue)
	{
		switch (condition.Kind)
		{
			case TermKind.Not:
				AddNonNull(nonNull, condition.Arguments[0], !isTrue);
				break;
			case TermKind.And when isTrue:
			case TermKind.Or when !isTrue:
				foreach (Term part in condition.Arguments)
				{
					AddNonNull(nonNull, part, isTrue);
				}
				break;
			case TermKind.Equal when !isTrue && condition.Arguments[1].IsZero && condition.Arguments[0].IsReference:
				nonNull.Add(condition.Arguments[0]);
				break;
		}
	}
}
