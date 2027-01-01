using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Finds the places where an exception goes on that a handler has caught, in the code of older versions of IL2CPP.
/// </summary>
/// <remarks>
/// <para>
/// Unity 2020 and older write a <c>finally</c> block once for all ways through it. The handler only puts the exception into a variable that
/// is null on the ordinary way, and behind the block it is thrown if there is one. That is the function for <c>throw</c>, but without a
/// method that throws, see <see cref="BlockExit.HasNoSource"/>.
/// </para>
/// <para>
/// This is only a plan. The proof shows that the exception is the one that was caught.
/// </para>
/// </remarks>
internal static class PassedExceptions
{
	/// <summary>
	/// Whether a method has such a place.
	/// </summary>
	public static bool HasAny(LiftedMethod method)
	{
		return method.Blocks.Any(b => IsPassedOn(method, b));
	}

	/// <summary>
	/// The method with an exception that goes on in all these places.
	/// </summary>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		return HasAny(method)
			? new LiftedMethod(method.Method, method.Terms, method.Variables, [.. method.Blocks.Select(b => IsPassedOn(method, b) ? b.Change(BlockExit.Rethrow(b.Exit.Value)) : b)], method.Types)
			: method;
	}

	private static bool IsPassedOn(LiftedMethod method, LiftedBlock block)
	{
		return block.Exit is { Kind: BlockExitKind.Throw, HasNoSource: true, Value: { } value } && IsCaught(method, block, value);
	}

	/// <summary>
	/// Whether a value is the exception of a handler on every way to a block on which it is not null.
	/// </summary>
	private static bool IsCaught(LiftedMethod method, LiftedBlock block, Term value)
	{
		bool isFound = false;
		HashSet<(int, Term)> visited = [(block.Index, value)];
		Stack<(LiftedBlock Block, Term Value)> pending = new([(block, value)]);
		while (pending.TryPop(out (LiftedBlock Block, Term Value) current))
		{
			if (current.Value == current.Block.Exception)
			{
				isFound = true;
				continue;
			}
			int position = current.Block.Parameters.IndexOf(current.Value);
			if (position < 0)
			{
				return false;
			}
			foreach (LiftedBlock source in method.Blocks)
			{
				IEnumerable<BlockEdge> edges = source is { Handler: { } handler, CanThrow: true } ? source.Exit.Edges.Append(handler) : source.Exit.Edges;
				foreach (Term argument in edges.Where(e => e.Target == current.Block.Index).Select(e => e.Arguments[position]))
				{
					if (!argument.IsZero && visited.Add((source.Index, argument)))
					{
						pending.Push((source, argument));
					}
				}
			}
		}
		return isFound;
	}
}
