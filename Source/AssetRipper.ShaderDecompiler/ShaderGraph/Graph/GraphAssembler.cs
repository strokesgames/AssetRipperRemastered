using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Builds the graph from the recovered blocks: each block becomes nodes when every part of its value has a node, a constant in
/// the block slot when it is constant, or an output of a Custom Function node otherwise.
/// </summary>
/// <param name="document">The graph, with properties and target already set.</param>
/// <param name="factory">The expression factory of the recovered values.</param>
internal sealed class GraphAssembler(GraphDocument document, SgExpressionFactory factory)
{
	/// <summary>
	/// The order Shader Graph lists the blocks in.
	/// </summary>
	private static readonly SurfaceBlockKind[] Order =
	[
		SurfaceBlockKind.VertexPosition, SurfaceBlockKind.VertexNormal, SurfaceBlockKind.VertexTangent,
		SurfaceBlockKind.BaseColor, SurfaceBlockKind.NormalTS, SurfaceBlockKind.Metallic, SurfaceBlockKind.Smoothness,
		SurfaceBlockKind.Emission, SurfaceBlockKind.Occlusion, SurfaceBlockKind.Alpha, SurfaceBlockKind.AlphaClipThreshold,
	];

	/// <summary>
	/// The body of the vertex Custom Function, if one was needed.
	/// </summary>
	public string VertexCode { get; private set; } = string.Empty;

	/// <summary>
	/// The body of the fragment Custom Function, if one was needed.
	/// </summary>
	public string SurfaceCode { get; private set; } = string.Empty;

	/// <summary>
	/// Adds the blocks and the nodes that compute them, and returns one report per block.
	/// </summary>
	public List<ShaderGraphBlockReport> Assemble(Dictionary<SurfaceBlockKind, SurfaceBlock> blocks, List<string> notes)
	{
		Vectorizer vectorizer = new(factory);
		NodeConverter converter = new(document, vectorizer);
		List<ShaderGraphBlockReport> reports = [];
		Dictionary<SurfaceBlockKind, GraphNode> blockNodes = [];
		List<(SurfaceBlock Block, VectorExpression Value, ShaderGraphBlockReport Report)> vertexCode = [];
		List<(SurfaceBlock Block, VectorExpression Value, ShaderGraphBlockReport Report)> surfaceCode = [];
		CustomFunctionBuilder probe = new(converter, document);

		foreach (SurfaceBlockKind kind in Order)
		{
			if (!blocks.TryGetValue(kind, out SurfaceBlock? block))
			{
				continue;
			}
			GraphNode node = GraphNodes.Block(kind, document.Target.NormalDropOffSpace);
			(block.IsVertex ? document.VertexBlocks : document.FragmentBlocks).Add(node);
			blockNodes[kind] = node;

			ShaderGraphBlockReport report;
			switch (block.Status)
			{
				case SurfaceBlockStatus.Default:
					report = new ShaderGraphBlockReport(kind, BlockReconstruction.Default, block.Origin);
					break;
				case SurfaceBlockStatus.NotRecovered:
					report = new ShaderGraphBlockReport(kind, BlockReconstruction.NotRecovered, block.Origin);
					break;
				default:
					{
						SgExpression[] lanes = block.Lanes!;
						if (lanes.All(l => l.Op == SgOp.Constant))
						{
							node.Slots[0].Value = [.. lanes.Select(l => l.Value).Concat([0f, 0f, 0f]).Take(4)];
							report = new ShaderGraphBlockReport(kind, BlockReconstruction.Constant, block.Origin);
							break;
						}
						if (kind == SurfaceBlockKind.NormalTS && TryMatchUnpackNormal(lanes, vectorizer, converter) is { } normalSample)
						{
							converter.Connect(converter.ConvertNormalSample(normalSample), node, 0);
							report = new ShaderGraphBlockReport(kind, BlockReconstruction.Nodes, block.Origin);
							report.Notes.Add("The unpacked normal map sample became a Sample Texture 2D node in Normal mode.");
							break;
						}
						VectorExpression value = vectorizer.Vectorize(lanes);
						if (converter.CanConvert(value))
						{
							converter.Connect(converter.Convert(value), node, 0);
							report = new ShaderGraphBlockReport(kind, BlockReconstruction.Nodes, block.Origin);
						}
						else if (probe.CanWrite(value))
						{
							report = new ShaderGraphBlockReport(kind, BlockReconstruction.CustomFunction, block.Origin);
							(block.IsVertex ? vertexCode : surfaceCode).Add((block, value, report));
						}
						else
						{
							report = new ShaderGraphBlockReport(kind, BlockReconstruction.NotRecovered, block.Origin);
							report.Notes.Add("The value reads inputs that a graph cannot provide (lighting, unrecognized interpolators or untracked code).");
						}
					}
					break;
			}
			report.Notes.AddRange(block.Notes);
			reports.Add(report);
		}

		VertexCode = BuildCustomFunction("RecoveredVertex", vertexCode, blockNodes, converter, true);
		SurfaceCode = BuildCustomFunction("RecoveredSurface", surfaceCode, blockNodes, converter, false);
		notes.AddRange(converter.Notes.Distinct(StringComparer.Ordinal));
		GraphLayout.Arrange(document);
		return reports;
	}

	private string BuildCustomFunction(string name, List<(SurfaceBlock Block, VectorExpression Value, ShaderGraphBlockReport Report)> outputs,
		Dictionary<SurfaceBlockKind, GraphNode> blockNodes, NodeConverter converter, bool vertex)
	{
		if (outputs.Count == 0)
		{
			return string.Empty;
		}
		CustomFunctionBuilder builder = new(converter, document);
		List<string> header =
		[
			"Reconstructed from compiled shader code; this is not the original graph.",
			"The compiler inlined the original nodes, so these values are written as code:",
			.. outputs.Select(o => $"  {o.Block.Kind}: from {o.Block.Origin}"),
		];
		List<CustomFunctionBuilder.Output> functionOutputs = [.. outputs.Select(o => new CustomFunctionBuilder.Output($"Out_{o.Block.Kind}", o.Value, o.Block.Width))];
		GraphNode node = builder.Build(name, header, functionOutputs, vertex);
		for (int i = 0; i < outputs.Count; i++)
		{
			document.Edges.Add(new GraphEdge(node, builder.OutputSlot(i), blockNodes[outputs[i].Block.Kind], 0));
		}
		return builder.Body;
	}

	/// <summary>
	/// Recognizes a tangent space normal unpacked from a normal map (<c>UnpackNormal</c>: x from alpha times red, y from green,
	/// z rebuilt with a square root, or plain RGB on platforms without DXT5nm) and returns the four-channel sample.
	/// </summary>
	private VectorExpression? TryMatchUnpackNormal(SgExpression[] lanes, Vectorizer vectorizer, NodeConverter converter)
	{
		if (lanes.Length != 3 || !TryMatchUnitRange(lanes[1], out SgExpression[]? green) || green.Length != 1 || green[0].Op != SgOp.Sample || green[0].Channel != 1)
		{
			return null;
		}
		SgExpression sample = green[0];
		if (!TryMatchUnitRange(lanes[0], out SgExpression[]? red) || !red.All(r => SameSample(r, sample)))
		{
			return null;
		}
		int[] redChannels = [.. red.Select(r => r.Channel).Order()];
		bool agPacked = redChannels.SequenceEqual([0, 3]);
		bool rgbPacked = redChannels.SequenceEqual([0]);
		if (!agPacked && !rgbPacked)
		{
			return null;
		}
		HashSet<SgExpression> zNodes = [.. SgExpressionQueries.Nodes([lanes[2]])];
		bool zFromXy = zNodes.Any(n => n.Op == SgOp.SquareRoot) && zNodes.Where(n => n.Op == SgOp.Sample).All(n => SameSample(n, sample));
		bool zFromBlue = TryMatchUnitRange(lanes[2], out SgExpression[]? blue) && blue.Length == 1 && SameSample(blue[0], sample) && blue[0].Channel == 2;
		if (!(agPacked ? zFromXy : zFromXy || zFromBlue))
		{
			return null;
		}
		SgExpression[] channels = [.. Enumerable.Range(0, 4).Select(c => factory.Sample(sample.Texture!, c, sample.Children))];
		VectorExpression vector = vectorizer.Vectorize(channels);
		return converter.CanConvert(vector) ? vector : null;
	}

	/// <summary>
	/// Matches <c>product * 2 - 1</c> and returns the factors of the product.
	/// </summary>
	private static bool TryMatchUnitRange(SgExpression lane, [NotNullWhen(true)] out SgExpression[]? factors)
	{
		factors = null;
		if (lane.Op != SgOp.Add || lane.Children.Length != 2)
		{
			return false;
		}
		SgExpression? constant = lane.Children.FirstOrDefault(c => c.IsConstant(-1));
		SgExpression? product = lane.Children.FirstOrDefault(c => c.Op == SgOp.Multiply);
		if (constant is null || product is null || product.Children.Count(c => c.IsConstant(2)) != 1)
		{
			return false;
		}
		factors = [.. product.Children.Where(c => !c.IsConstant(2))];
		return factors.All(f => f.Op == SgOp.Sample);
	}

	private static bool SameSample(SgExpression a, SgExpression b)
	{
		return a.Op == SgOp.Sample && b.Op == SgOp.Sample && a.Texture == b.Texture && a.Children.SequenceEqual(b.Children);
	}
}
