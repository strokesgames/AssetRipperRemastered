using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Finds the places where the copies of a <c>finally</c> block start or end in the middle of a block.
/// </summary>
internal static class HandlerCuts
{
	/// <summary>
	/// The addresses of the instructions behind which a block should start.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="found">The number of handlers that are such a block without any change.</param>
	public static HashSet<ulong> Find(LiftedMethod method, out int found)
	{
		HashSet<ulong> result = [];
		found = 0;
		List<LiftedBlock> blocks = [.. method.Blocks];
		HandlerUnion.Apply(blocks, method.Terms);
		HandlerGraph graph = new(blocks);
		int[] handlers = HandlerMembers.FindHandlers(blocks, graph);
		Dictionary<int, int> outer = HandlerMembers.FindOuter(blocks, graph, handlers);
		foreach (int handler in handlers)
		{
			try
			{
				HashSet<int> members = HandlerMembers.Find(blocks, graph, handler, outer, out int entry);
				if (FinallyCopies.Find(blocks, method.Terms, handler, members, graph, ref entry, out IReadOnlySet<ulong> cuts) is not null)
				{
					found++;
				}
				result.UnionWith(cuts);
			}
			catch (StubException)
			{
				// Whoever writes the handler finds the same problem.
			}
		}
		return result;
	}
}
