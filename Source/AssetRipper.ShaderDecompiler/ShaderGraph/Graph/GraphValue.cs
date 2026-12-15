namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// A value in the graph being built: either an output slot of a node or a literal that goes into an input slot.
/// </summary>
/// <param name="Node">The node, or null for a literal.</param>
/// <param name="Slot">The output slot id.</param>
/// <param name="Width">The number of components the value stands for.</param>
/// <param name="SlotWidth">The number of components the slot may actually carry; larger than <paramref name="Width"/> when only a prefix is meant.</param>
/// <param name="Literal">The values of a literal.</param>
internal readonly record struct GraphValue(GraphNode? Node, int Slot, int Width, int SlotWidth, float[]? Literal)
{
	/// <summary>
	/// A node output of <paramref name="width"/> components.
	/// </summary>
	public static GraphValue Output(GraphNode node, int slot, int width)
	{
		return new(node, slot, width, width, null);
	}

	/// <summary>
	/// A literal.
	/// </summary>
	public static GraphValue Constant(float[] values)
	{
		return new(null, 0, values.Length, values.Length, values);
	}
}
