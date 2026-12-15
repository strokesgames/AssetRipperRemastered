namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Places the nodes of a graph in columns by their distance from the blocks, so the graph opens readable.
/// </summary>
internal static class GraphLayout
{
	private const float ColumnWidth = 320;
	private const float RowHeight = 140;

	/// <summary>
	/// Sets <see cref="GraphNode.X"/> and <see cref="GraphNode.Y"/> of every node that is not a block.
	/// </summary>
	public static void Arrange(GraphDocument document)
	{
		Dictionary<GraphNode, List<GraphNode>> consumers = [];
		foreach (GraphEdge edge in document.Edges)
		{
			if (!consumers.TryGetValue(edge.From, out List<GraphNode>? list))
			{
				list = [];
				consumers.Add(edge.From, list);
			}
			list.Add(edge.To);
		}

		Dictionary<GraphNode, int> depth = [];
		HashSet<GraphNode> blocks = [.. document.VertexBlocks, .. document.FragmentBlocks];
		foreach (GraphNode block in blocks)
		{
			depth[block] = 0;
		}
		// Longest path to a block; the graph is acyclic, so repeated relaxation terminates.
		bool changed = true;
		for (int round = 0; changed && round < document.Nodes.Count + 2; round++)
		{
			changed = false;
			foreach (GraphNode node in document.Nodes)
			{
				if (!consumers.TryGetValue(node, out List<GraphNode>? targets))
				{
					continue;
				}
				int best = targets.Where(depth.ContainsKey).Select(t => depth[t] + 1).DefaultIfEmpty(0).Max();
				if (best > 0 && (!depth.TryGetValue(node, out int current) || current < best))
				{
					depth[node] = best;
					changed = true;
				}
			}
		}

		Dictionary<int, int> rows = [];
		foreach (GraphNode node in document.Nodes)
		{
			int column = depth.GetValueOrDefault(node, 1);
			int row = rows.GetValueOrDefault(column);
			rows[column] = row + 1;
			node.X = -ColumnWidth * column - 80;
			node.Y = RowHeight * row - 200;
		}
	}
}
