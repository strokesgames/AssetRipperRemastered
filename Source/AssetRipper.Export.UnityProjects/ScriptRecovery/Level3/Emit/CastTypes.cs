using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds better types for the parameters of blocks that get the result of a cast.
/// </summary>
/// <remarks>
/// <para>
/// In <c>int[] ids = value != null ? (int[])value.Clone() : new int[0];</c> the machine code checks the type on one way only, and where the
/// ways meet it has an <see cref="object"/>. The variable of the source has the type of the cast, if everything else that it gets fits.
/// </para>
/// <para>
/// Nothing here has to be trusted. A wrong type gives a cast that the machine code does not have.
/// </para>
/// </remarks>
internal static class CastTypes
{
	/// <summary>
	/// Finds the types.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <returns>The parameters whose own types say less, with the types of the casts.</returns>
	public static Dictionary<Term, ManagedType> Find(ManagedModel model, LiftedMethod method)
	{
		Dictionary<(int Block, Term Reference), ManagedType> casts = FindCasts(method);
		Dictionary<Term, ManagedType> types = [];
		if (casts.Count == 0)
		{
			return types;
		}
		(int Block, Term Argument, Term Parameter)[] moves = [.. method.Blocks.SelectMany(b => b.Exit.Edges.SelectMany(e => e.Arguments.Select((a, i) => (b.Index, a, method.Blocks[e.Target].Parameters[i]))))];
		bool isChanged = true;
		while (isChanged)
		{
			isChanged = false;
			foreach ((int block, Term argument, Term parameter) in moves)
			{
				if (parameter.Type is { Kind: ManagedTypeKind.Reference } own && !types.ContainsKey(parameter)
					&& (casts.GetValueOrDefault((block, argument)) ?? types.GetValueOrDefault(argument)) is { } type
					&& type != own && model.IsAssignable(type, own))
				{
					types.Add(parameter, type);
					isChanged = true;
				}
			}
		}
		// Every other value has to fit, too, and one that does not can take a type from the next parameter.
		isChanged = types.Count > 0;
		while (isChanged)
		{
			isChanged = false;
			foreach ((int block, Term argument, Term parameter) in moves)
			{
				isChanged |= types.TryGetValue(parameter, out ManagedType? type) && !Fits(block, argument, type) && types.Remove(parameter);
			}
		}
		return types;

		bool Fits(int block, Term argument, ManagedType type)
		{
			return argument.IsZero
				|| ((casts.GetValueOrDefault((block, argument)) ?? types.GetValueOrDefault(argument) ?? StaticTypes.Find(model, argument)) is { } actual && model.IsAssignable(actual, type));
		}
	}

	/// <summary>
	/// The types that the blocks give to objects, by the block and the object.
	/// </summary>
	private static Dictionary<(int Block, Term Reference), ManagedType> FindCasts(LiftedMethod method)
	{
		Dictionary<(int Block, Term Reference), ManagedType> casts = [];
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Effect effect in block.Effects)
			{
				if (effect is { Kind: EffectKind.ThrowIf, Exception: RuntimeException.InvalidCast }
					&& ConditionFacts.FindCastReference(effect.Arguments[0]) is { } reference
					&& ConditionFacts.FindCast(effect.Arguments[0], reference) is { Kind: ManagedTypeKind.Reference } type)
				{
					casts.TryAdd((block.Index, reference), type);
				}
			}
		}
		return casts;
	}
}
