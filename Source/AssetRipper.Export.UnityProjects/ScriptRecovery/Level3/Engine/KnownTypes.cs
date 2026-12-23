using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Finds the managed type of a value at one point of a method, including what the casts before that point say.
/// </summary>
/// <remarks>
/// A cast gives back the same object, so its term stays the same and <see cref="StaticTypes"/> alone would still see the type from
/// before the cast.
/// </remarks>
internal sealed class KnownTypes
{
	private readonly ManagedModel model;
	private readonly EffectRecorder recorder;

	/// <param name="model">The types of the game.</param>
	/// <param name="recorder">What the method has done so far.</param>
	public KnownTypes(ManagedModel model, EffectRecorder recorder)
	{
		this.model = model;
		this.recorder = recorder;
	}

	/// <summary>
	/// The type of a value, or null if it is a number, null or not known.
	/// </summary>
	public ManagedType? Find(Term term)
	{
		ManagedType? type = StaticTypes.Find(model, term);
		if (term.IsReference && type is null or { Kind: ManagedTypeKind.Reference })
		{
			foreach (Term refuted in recorder.RefutedConditions.OrderBy(t => t.Id))
			{
				if (ConditionFacts.FindCast(refuted, term) is { Kind: ManagedTypeKind.Reference } cast && (type is null || !model.IsAssignable(type, cast)))
				{
					type = cast;
				}
			}
		}
		return type;
	}

	/// <summary>
	/// The type of the value in a box, or null if the method has not checked it.
	/// </summary>
	public ManagedType? FindBoxed(Term reference)
	{
		return recorder.RefutedConditions.OrderBy(t => t.Id).Select(t => ConditionFacts.FindUnboxing(t, reference)).FirstOrDefault(t => t is not null);
	}
}
