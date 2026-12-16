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
		SurfaceBlockKind.BaseColor, SurfaceBlockKind.NormalTS, SurfaceBlockKind.BentNormal, SurfaceBlockKind.Metallic, SurfaceBlockKind.Smoothness,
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
		CustomFunctionBuilder vertexFunction = new(converter, document, "RecoveredVertex", true);
		CustomFunctionBuilder surfaceFunction = new(converter, document, "RecoveredSurface", false);
		List<string> vertexOrigins = [];
		List<string> surfaceOrigins = [];

		foreach (SurfaceBlockKind kind in Order)
		{
			if (!blocks.TryGetValue(kind, out SurfaceBlock? block))
			{
				continue;
			}
			if (kind == SurfaceBlockKind.BaseColor)
			{
				// The vertex stage is done: its Custom Function outputs must not feed fragment blocks.
				converter.ForgetHoles();
			}
			GraphNode node = GraphNodes.Block(kind, document.Target.NormalDropOffSpace);
			(block.IsVertex ? document.VertexBlocks : document.FragmentBlocks).Add(node);
			CustomFunctionBuilder function = block.IsVertex ? vertexFunction : surfaceFunction;

			ShaderGraphBlockReport report = block.Status switch
			{
				SurfaceBlockStatus.Default => new ShaderGraphBlockReport(kind, BlockReconstruction.Default, block.Origin),
				SurfaceBlockStatus.NotRecovered => new ShaderGraphBlockReport(kind, BlockReconstruction.NotRecovered, block.Origin),
				_ => Connect(block, node, function, vectorizer, converter, block.IsVertex ? vertexOrigins : surfaceOrigins),
			};
			report.Notes.AddRange(block.Notes);
			reports.Add(report);
		}

		VertexCode = Finish(vertexFunction, vertexOrigins);
		SurfaceCode = Finish(surfaceFunction, surfaceOrigins);
		notes.AddRange(converter.Notes.Distinct(StringComparer.Ordinal));
		GraphLayout.Arrange(document);
		return reports;
	}

	private ShaderGraphBlockReport Connect(SurfaceBlock block, GraphNode node, CustomFunctionBuilder function, Vectorizer vectorizer, NodeConverter converter, List<string> origins)
	{
		SurfaceBlockKind kind = block.Kind;
		SgExpression[] lanes = block.Lanes!;
		if (lanes.All(l => l.Op == SgOp.Constant))
		{
			node.Slots[0].Value = [.. lanes.Select(l => l.Value).Concat([0f, 0f, 0f]).Take(4)];
			return new ShaderGraphBlockReport(kind, BlockReconstruction.Constant, block.Origin);
		}
		if (kind == SurfaceBlockKind.NormalTS && TryMatchUnpackNormal(lanes, vectorizer, converter) is { } normalSample)
		{
			converter.Connect(converter.ConvertNormalSample(normalSample), node, 0);
			ShaderGraphBlockReport normal = new(kind, BlockReconstruction.Nodes, block.Origin);
			normal.Notes.Add("The unpacked normal map sample became a Sample Texture 2D node in Normal mode.");
			return normal;
		}
		VectorExpression value = vectorizer.Vectorize(lanes);
		if (converter.CanConvert(value))
		{
			converter.Connect(converter.Convert(value), node, 0);
			return new ShaderGraphBlockReport(kind, BlockReconstruction.Nodes, block.Origin);
		}

		// The parts without nodes become outputs of the stage's Custom Function; boolean values cannot be outputs.
		bool CanBeCode(VectorExpression part)
		{
			return function.CanWrite(part) && !IsBoolean(part);
		}
		if (!converter.CanConvertWithHoles(value, CanBeCode))
		{
			ShaderGraphBlockReport missing = new(kind, BlockReconstruction.NotRecovered, block.Origin);
			string inputs = UnreadableInputs.Describe(lanes, function.CanProvide);
			missing.Notes.Add(inputs.Length > 0
				? $"The value reads inputs that a graph cannot provide (lighting, unrecognized interpolators or untracked code): {inputs}."
				: "The value has conditions that neither nodes nor Custom Function outputs can express.");
			return missing;
		}
		int parts = 0;
		bool whole = false;
		converter.Hole = part =>
		{
			parts++;
			whole |= ReferenceEquals(part, value);
			return function.AddOutput(part, ReferenceEquals(part, value) ? $"Out_{kind}" : $"{kind}_{parts.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
		};
		converter.Connect(converter.Convert(value), node, 0);
		converter.Hole = null;
		origins.Add($"{kind}: from {block.Origin}");
		ShaderGraphBlockReport report = new(kind, whole ? BlockReconstruction.CustomFunction : BlockReconstruction.NodesAndCustomFunction, block.Origin);
		if (!whole)
		{
			report.Notes.Add(parts == 0
				? "Every part has a node; the parts were already computed by the Custom Function for another block."
				: $"{parts.ToString(System.Globalization.CultureInfo.InvariantCulture)} part(s) without a node come from the Custom Function; the rest are nodes.");
		}
		string[] pipeline = [.. lanes.SelectMany(SgExpressionQueries.Sources)
			.Where(s => s.Kind == SgSourceKind.Global && PipelineGlobals.IsKnown(s.Name))
			.Select(s => s.Name)
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)];
		if (pipeline.Length > 0)
		{
			report.Notes.Add($"The Custom Function reads pipeline values by name ({string.Join(", ", pipeline)}); Shader Graph's previews use stand-ins for the ones they do not declare.");
		}
		return report;
	}

	private static bool IsBoolean(VectorExpression value)
	{
		return value.Kind == VectorKind.Operation && value.Op is SgOp.Compare or SgOp.And or SgOp.Or or SgOp.Not;
	}

	private static string Finish(CustomFunctionBuilder function, List<string> origins)
	{
		if (function.IsEmpty)
		{
			return string.Empty;
		}
		function.Finish(
		[
			"Reconstructed from compiled shader code; this is not the original graph.",
			"The compiler inlined the original nodes; the parts that have no Shader Graph node are written here, for:",
			.. origins.Select(o => $"  {o}"),
		]);
		return function.Body;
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
