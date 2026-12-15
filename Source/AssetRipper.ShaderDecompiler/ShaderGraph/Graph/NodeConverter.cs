using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Turns <see cref="VectorExpression"/>s into Shader Graph nodes.
/// </summary>
/// <remarks>
/// <para>
/// Common Shader Graph shapes are recognized first: <c>uv * tiling + offset</c> becomes Tiling And Offset (with Split Texture
/// Transform for a texture's <c>_ST</c>), <c>a + t * (b - a)</c> becomes Lerp, <c>1 - x</c> One Minus and <c>a - b</c>
/// Subtract. Everything else maps one operation to one node. Inputs become Property, UV, Position, Normal Vector, Tangent
/// Vector, Vertex Color, Time and Camera nodes, each created once.
/// </para>
/// <para>
/// <see cref="CanConvert"/> tells whether a whole expression has nodes; when it does not, the caller emits it as Custom
/// Function code instead, which <see cref="ConvertInput"/> feeds with the same input nodes.
/// </para>
/// </remarks>
internal sealed class NodeConverter
{
	private readonly GraphDocument document;
	private readonly Vectorizer vectorizer;
	private readonly Dictionary<string, GraphProperty> properties;
	private readonly Dictionary<GraphProperty, GraphNode> propertyNodes = [];
	private readonly Dictionary<string, GraphNode> inputNodes = new(StringComparer.Ordinal);
	private readonly Dictionary<VectorExpression, GraphValue> converted = [];
	private readonly Dictionary<VectorExpression, bool> convertible = [];

	/// <summary>
	/// Creates a converter that adds nodes to <paramref name="document"/>.
	/// </summary>
	public NodeConverter(GraphDocument document, Vectorizer vectorizer)
	{
		this.document = document;
		this.vectorizer = vectorizer;
		properties = document.Properties.ToDictionary(p => p.ReferenceName, StringComparer.Ordinal);
	}

	/// <summary>
	/// Notes about approximations made while converting, for the report.
	/// </summary>
	public List<string> Notes { get; } = [];

	/// <summary>
	/// The property with reference name <paramref name="name"/>, or null.
	/// </summary>
	public GraphProperty? FindProperty(string name) => properties.GetValueOrDefault(name);

	/// <summary>
	/// Whether every part of <paramref name="expression"/> has a node.
	/// </summary>
	public bool CanConvert(VectorExpression expression)
	{
		if (convertible.TryGetValue(expression, out bool known))
		{
			return known;
		}
		bool result = expression.Kind switch
		{
			VectorKind.Constant => true,
			VectorKind.Source => CanConvertSource(expression),
			VectorKind.Sample => CanConvertSample(expression),
			VectorKind.Operation => CanConvertOperation(expression),
			_ => expression.Children.All(CanConvert),
		};
		convertible[expression] = result;
		return result;
	}

	private bool CanConvertSource(VectorExpression expression)
	{
		SgSource source = expression.Source;
		return source.Kind switch
		{
			SgSourceKind.Property => properties.TryGetValue(source.Name, out GraphProperty? property) && !property.IsTexture,
			SgSourceKind.Semantic => source.Name is not (SgSource.TangentSign or SgSource.PixelPosition),
			SgSourceKind.Global => expression.Components.All(c => GetTimeOutput(source.Name, c) is not null || (source.Name == "_WorldSpaceCameraPos" && c < 3))
				|| (source.Name.EndsWith("_ST", StringComparison.Ordinal) && TextureOfTransform(source.Name) is not null),
			_ => false,
		};
	}

	private bool CanConvertSample(VectorExpression expression)
	{
		SgTexture texture = expression.Texture!;
		if (!properties.TryGetValue(texture.Name, out GraphProperty? property) || property.Type != GraphPropertyType.Texture2D || texture.Dimension != 2)
		{
			return false;
		}
		bool kindOk = texture.Kind switch
		{
			SgSampleKind.Sample or SgSampleKind.Level => true,
			SgSampleKind.Bias => IsGlobalMipBias(expression.Children[1]),
			_ => false,
		};
		// The global mip bias is the node's own option, not an input.
		IEnumerable<VectorExpression> inputs = texture.Kind == SgSampleKind.Bias ? expression.Children.Take(1) : expression.Children;
		return kindOk && inputs.All(CanConvert);
	}

	private bool CanConvertOperation(VectorExpression expression)
	{
		bool supported = expression.Op switch
		{
			SgOp.Add or SgOp.Multiply or SgOp.Negate or SgOp.Divide or SgOp.Minimum or SgOp.Maximum or SgOp.Select => true,
			SgOp.Compare or SgOp.And or SgOp.Or or SgOp.Not => expression.Width == 1,
			_ => GraphNodes.GetUnary(expression.Op) is not null,
		};
		return supported && expression.Children.All(CanConvert);
	}

	/// <summary>
	/// Converts <paramref name="expression"/>, which must satisfy <see cref="CanConvert"/>.
	/// </summary>
	public GraphValue Convert(VectorExpression expression)
	{
		if (converted.TryGetValue(expression, out GraphValue done))
		{
			return done;
		}
		GraphValue value = expression.Kind switch
		{
			VectorKind.Constant => GraphValue.Constant(expression.Values),
			VectorKind.Source => ConvertSource(expression),
			VectorKind.Sample => ConvertSample(expression, false),
			VectorKind.Operation => ConvertOperation(expression),
			VectorKind.Dot => Binary(GraphNodes.Dot(), Exact(Convert(expression.Children[0]), expression.Children[0].Width), Exact(Convert(expression.Children[1]), expression.Children[1].Width), 1),
			VectorKind.Normalize => UnaryNode("NormalizeNode", "Normalize", Exact(Convert(expression.Children[0]), expression.Width), expression.Width),
			_ => Combine([.. expression.Children.Select(Convert)]),
		};
		converted[expression] = value;
		return value;
	}

	/// <summary>
	/// The node output that provides an input leaf to a Custom Function: a property, a texture or a mesh value.
	/// </summary>
	public GraphValue? ConvertInput(SgSource source)
	{
		switch (source.Kind)
		{
			case SgSourceKind.Property when properties.TryGetValue(source.Name, out GraphProperty? property):
				return GraphValue.Output(GetPropertyNode(property), 0, property.IsTexture ? 1 : property.Width);
			case SgSourceKind.Semantic when source.Name is not (SgSource.TangentSign or SgSource.PixelPosition):
				return GetSemantic(source.Name);
			default:
				return null;
		}
	}

	/// <summary>
	/// A sample of a normal map unpacked by the Sample Texture 2D node in Normal mode.
	/// </summary>
	public GraphValue ConvertNormalSample(VectorExpression sample)
	{
		GraphValue value = ConvertSample(sample, true);
		return value with { Width = 3 };
	}

	/// <summary>
	/// Connects <paramref name="value"/> to input slot <paramref name="slot"/> of <paramref name="node"/>: an edge for a node
	/// output, the slot value for a literal.
	/// </summary>
	public void Connect(GraphValue value, GraphNode node, int slot)
	{
		if (value.Literal is { } literal)
		{
			GraphSlot target = node.Slot(slot);
			float[] values = new float[4];
			for (int i = 0; i < 4; i++)
			{
				values[i] = literal.Length == 1 ? literal[0] : i < literal.Length ? literal[i] : 0;
			}
			target.Value = values;
			return;
		}
		document.Edges.Add(new GraphEdge(value.Node!, value.Slot, node, slot));
	}

	private GraphValue ConvertSource(VectorExpression expression)
	{
		SgSource source = expression.Source;
		switch (source.Kind)
		{
			case SgSourceKind.Property:
				{
					GraphProperty property = properties[source.Name];
					return Swizzle(GraphValue.Output(GetPropertyNode(property), 0, property.Width), expression.Components);
				}
			case SgSourceKind.Semantic:
				return Swizzle(GetSemantic(source.Name), expression.Components);
			default:
				if (source.Name.EndsWith("_ST", StringComparison.Ordinal) && TextureOfTransform(source.Name) is { } texture)
				{
					GraphNode split = GetSplitTextureTransform(texture);
					if (expression.Components.SequenceEqual([0, 1]))
					{
						return GraphValue.Output(split, 1, 2);
					}
					if (expression.Components.SequenceEqual([2, 3]))
					{
						return GraphValue.Output(split, 2, 2);
					}
					GraphValue[] lanes = [.. expression.Components.Select(c => Swizzle(GraphValue.Output(split, c < 2 ? 1 : 2, 2), [c % 2]))];
					return lanes.Length == 1 ? lanes[0] : Combine(lanes);
				}
				if (string.Equals(source.Name, "_WorldSpaceCameraPos", StringComparison.Ordinal))
				{
					return Swizzle(GraphValue.Output(GetInputNode("Camera", GraphNodes.Camera), 0, 3), expression.Components);
				}
				GraphValue[] scalars = [.. expression.Components.Select(c => GetGlobalOutput(source.Name, c)!.Value)];
				return scalars.Length == 1 ? scalars[0] : Combine(scalars);
		}
	}

	private GraphValue ConvertSample(VectorExpression expression, bool normal)
	{
		SgTexture texture = expression.Texture!;
		GraphProperty property = properties[texture.Name];
		bool lod = texture.Kind == SgSampleKind.Level;
		GraphNode node = lod ? GraphNodes.SampleTexture2DLod(normal) : GraphNodes.SampleTexture2D(normal, texture.Kind == SgSampleKind.Bias);
		AddNode(node);
		Connect(GraphValue.Output(GetPropertyNode(property), 0, 1), node, 1);
		VectorExpression uv = expression.Children[0];
		if (!IsDefaultUv(uv))
		{
			Connect(Convert(uv), node, 2);
		}
		if (lod)
		{
			Connect(Convert(expression.Children[1]), node, 4);
		}
		if (!string.Equals(texture.Sampler, $"sampler{texture.Name}", StringComparison.Ordinal))
		{
			Notes.Add($"{texture.Name} was sampled with {texture.Sampler}; the Sample Texture node uses the texture's own sampler.");
		}
		int firstChannel = lod ? 5 : 4;
		int[] channels = expression.Components;
		if (channels.Length == 1 && !normal)
		{
			return GraphValue.Output(node, firstChannel + channels[0], 1);
		}
		return Swizzle(GraphValue.Output(node, 0, 4), channels);
	}

	private static bool IsDefaultUv(VectorExpression uv)
	{
		return uv.Kind == VectorKind.Source && uv.Source.Kind == SgSourceKind.Semantic && uv.Source.Name == SgSource.Uv0 && uv.Components.SequenceEqual([0, 1]);
	}

	private static bool IsGlobalMipBias(VectorExpression bias)
	{
		return bias.Kind == VectorKind.Source && bias.Source.Kind == SgSourceKind.Global && bias.Source.Name == "_GlobalMipBias" && bias.Components.SequenceEqual([0]);
	}

	private GraphValue ConvertOperation(VectorExpression expression)
	{
		VectorExpression[] children = expression.Children;
		int width = expression.Width;
		switch (expression.Op)
		{
			case SgOp.Add:
				return ConvertSum(expression);
			case SgOp.Multiply:
				{
					// Literals go into the second slot of the last node; node operands chain from the first.
					List<GraphValue> values = [.. children.Select(Convert)];
					List<GraphValue> nodes = [.. values.Where(v => v.Literal is null)];
					List<GraphValue> literals = [.. values.Where(v => v.Literal is not null)];
					GraphValue result = nodes.Count > 0 ? nodes[0] : literals[0];
					IEnumerable<GraphValue> rest = nodes.Count > 0 ? nodes.Skip(1).Concat(literals) : literals.Skip(1);
					foreach (GraphValue value in rest)
					{
						result = Binary(GraphNodes.Multiply(), result, value, width);
					}
					return result;
				}
			case SgOp.Divide:
				return Binary(GraphNodes.Binary("DivideNode", "Divide"), Convert(children[0]), Convert(children[1]), width);
			case SgOp.Minimum:
				return Binary(GraphNodes.Binary("MinimumNode", "Minimum"), Convert(children[0]), Convert(children[1]), width);
			case SgOp.Maximum:
				return Binary(GraphNodes.Binary("MaximumNode", "Maximum"), Convert(children[0]), Convert(children[1]), width);
			case SgOp.Compare:
				{
					GraphNode node = GraphNodes.Comparison(expression.Relation);
					AddNode(node);
					Connect(Convert(children[0]), node, 0);
					Connect(Convert(children[1]), node, 1);
					return GraphValue.Output(node, 2, 1);
				}
			case SgOp.And:
			case SgOp.Or:
				{
					GraphNode node = GraphNodes.Logic(expression.Op);
					AddNode(node);
					Connect(Convert(children[0]), node, 0);
					Connect(Convert(children[1]), node, 1);
					return GraphValue.Output(node, 2, 1);
				}
			case SgOp.Not:
				{
					GraphNode node = GraphNodes.Logic(SgOp.Not);
					AddNode(node);
					Connect(Convert(children[0]), node, 0);
					return GraphValue.Output(node, 1, 1);
				}
			case SgOp.Select:
				{
					GraphNode node = GraphNodes.Branch();
					AddNode(node);
					Connect(Convert(children[0]), node, 0);
					Connect(Convert(children[1]), node, 1);
					Connect(Convert(children[2]), node, 2);
					return GraphValue.Output(node, 3, width);
				}
			case SgOp.Exponent2 when TryMatchPower(expression, out VectorExpression? baseValue, out VectorExpression? exponent):
				return Binary(GraphNodes.Binary("PowerNode", "Power"), Convert(baseValue), Convert(exponent), width);
			default:
				{
					(string type, string name) = GraphNodes.GetUnary(expression.Op)!.Value;
					GraphValue result = UnaryNode(type, name, Convert(children[0]), width);
					if (expression.Op == SgOp.Exponent2)
					{
						result.Node!.Fields.Add(new("m_ExponentialBase", 1));
					}
					else if (expression.Op == SgOp.Logarithm2)
					{
						result.Node!.Fields.Add(new("m_LogBase", 1));
					}
					return result;
				}
		}
	}

	/// <summary>
	/// <c>exp2(log2(x) * y)</c> is how the compiler writes <c>pow(x, y)</c>.
	/// </summary>
	private bool TryMatchPower(VectorExpression expression, [NotNullWhen(true)] out VectorExpression? baseValue, [NotNullWhen(true)] out VectorExpression? exponent)
	{
		baseValue = null;
		exponent = null;
		VectorExpression inner = expression.Children[0];
		if (inner.Kind != VectorKind.Operation || inner.Op != SgOp.Multiply)
		{
			return false;
		}
		VectorExpression? log = inner.Children.FirstOrDefault(c => c.Kind == VectorKind.Operation && c.Op == SgOp.Logarithm2);
		if (log is null)
		{
			return false;
		}
		baseValue = log.Children[0];
		VectorExpression[] rest = [.. inner.Children.Where(c => !ReferenceEquals(c, log))];
		exponent = rest.Length == 1 ? rest[0] : vectorizer.Operation(SgOp.Multiply, SgCompare.Equal, inner.Width, rest);
		return true;
	}

	private GraphValue ConvertSum(VectorExpression expression)
	{
		VectorExpression[] terms = expression.Children;
		int width = expression.Width;

		// uv * tiling + offset
		if (terms.Length == 2 && width == 2)
		{
			for (int i = 0; i < 2; i++)
			{
				VectorExpression product = terms[i];
				VectorExpression offset = terms[1 - i];
				if (product.Kind == VectorKind.Operation && product.Op == SgOp.Multiply && product.Children.Length == 2)
				{
					int uvIndex = Array.FindIndex(product.Children, c => c.Kind == VectorKind.Source && c.Source.Kind == SgSourceKind.Semantic && c.Source.Name.StartsWith("UV", StringComparison.Ordinal) && c.Width == 2);
					if (uvIndex >= 0)
					{
						return TilingAndOffset(product.Children[uvIndex], product.Children[1 - uvIndex], offset);
					}
				}
			}
		}

		// a + t * (b - a)
		for (int i = 0; i < terms.Length; i++)
		{
			if (TryMatchLerp(terms, i, width, out VectorExpression? a, out VectorExpression? b, out VectorExpression? t))
			{
				GraphNode lerp = GraphNodes.Lerp();
				AddNode(lerp);
				Connect(Convert(a), lerp, 0);
				Connect(Convert(b), lerp, 1);
				Connect(Convert(t), lerp, 2);
				return GraphValue.Output(lerp, 3, width);
			}
		}

		List<VectorExpression> positive = [.. terms.Where(t => !IsNegation(t))];
		List<VectorExpression> negative = [.. terms.Where(IsNegation).Select(Negated)];

		// 1 - x
		if (positive.Count == 1 && negative.Count == 1 && positive[0].IsConstant(1))
		{
			return UnaryNode("OneMinusNode", "One Minus", Convert(negative[0]), width);
		}

		GraphValue? result = null;
		foreach (VectorExpression term in positive)
		{
			GraphValue value = Convert(term);
			result = result is null ? value : Binary(GraphNodes.Binary("AddNode", "Add"), result.Value, value, width);
		}
		foreach (VectorExpression term in negative)
		{
			GraphValue value = Convert(term);
			result = result is null
				? UnaryNode("NegateNode", "Negate", value, width)
				: Binary(GraphNodes.Binary("SubtractNode", "Subtract"), result.Value, value, width);
		}
		return result!.Value;
	}

	private bool TryMatchLerp(VectorExpression[] terms, int productIndex, int width, [NotNullWhen(true)] out VectorExpression? a, [NotNullWhen(true)] out VectorExpression? b, [NotNullWhen(true)] out VectorExpression? t)
	{
		a = null;
		b = null;
		t = null;
		VectorExpression product = terms[productIndex];
		if (product.Kind != VectorKind.Operation || product.Op != SgOp.Multiply)
		{
			return false;
		}
		VectorExpression[] others = [.. terms.Where((_, i) => i != productIndex)];
		if (others.Length == 0)
		{
			return false;
		}
		VectorExpression start = others.Length == 1 ? others[0] : vectorizer.Operation(SgOp.Add, SgCompare.Equal, width, others);
		foreach (VectorExpression difference in product.Children)
		{
			if (difference.Kind != VectorKind.Operation || difference.Op != SgOp.Add)
			{
				continue;
			}
			int negated = Array.FindIndex(difference.Children, c => IsNegation(c) && ReferenceEquals(Negated(c), start));
			if (negated < 0)
			{
				continue;
			}
			VectorExpression[] end = [.. difference.Children.Where((_, i) => i != negated)];
			VectorExpression[] factors = [.. product.Children.Where(c => !ReferenceEquals(c, difference))];
			if (end.Length == 0 || factors.Length == 0)
			{
				continue;
			}
			a = start;
			b = end.Length == 1 ? end[0] : vectorizer.Operation(SgOp.Add, SgCompare.Equal, difference.Width, end);
			t = factors.Length == 1 ? factors[0] : vectorizer.Operation(SgOp.Multiply, SgCompare.Equal, product.Width, factors);
			return true;
		}
		return false;
	}

	private static bool IsNegation(VectorExpression expression)
	{
		return (expression.Kind == VectorKind.Operation && expression.Op == SgOp.Negate)
			|| (expression.Kind == VectorKind.Operation && expression.Op == SgOp.Multiply && expression.Children.Any(c => c.Kind == VectorKind.Constant && c.Values.All(v => v < 0)));
	}

	private VectorExpression Negated(VectorExpression expression)
	{
		if (expression.Op == SgOp.Negate)
		{
			return expression.Children[0];
		}
		VectorExpression[] factors = [.. expression.Children.Select(c => c.Kind == VectorKind.Constant && c.Values.All(v => v < 0) ? vectorizer.Constant([.. c.Values.Select(v => -v)]) : c)];
		factors = [.. factors.Where(f => !f.IsConstant(1))];
		return factors.Length == 1 ? factors[0] : vectorizer.Operation(SgOp.Multiply, SgCompare.Equal, expression.Width, factors);
	}

	private GraphValue TilingAndOffset(VectorExpression uv, VectorExpression tiling, VectorExpression offset)
	{
		GraphNode node = GraphNodes.TilingAndOffset();
		AddNode(node);
		if (uv.Source.Name != SgSource.Uv0 || !uv.Components.SequenceEqual([0, 1]))
		{
			Connect(Convert(uv), node, 0);
		}
		Connect(Convert(tiling), node, 1);
		Connect(Convert(offset), node, 2);
		return GraphValue.Output(node, 3, 2);
	}

	private GraphValue Binary(GraphNode node, GraphValue left, GraphValue right, int width)
	{
		AddNode(node);
		Connect(left, node, 0);
		Connect(right, node, 1);
		int slotWidth = Math.Max(left.SlotWidth, right.SlotWidth);
		return new GraphValue(node, GraphNodes.BinaryOutput, width, node.TypeName.EndsWith("DotProductNode", StringComparison.Ordinal) ? 1 : slotWidth, null);
	}

	private GraphValue UnaryNode(string type, string name, GraphValue input, int width)
	{
		GraphNode node = GraphNodes.Unary(type, name);
		if (type == "OneMinusNode")
		{
			node = GraphNodes.OneMinus();
		}
		AddNode(node);
		Connect(input, node, 0);
		return new GraphValue(node, GraphNodes.UnaryOutput, width, input.SlotWidth, null);
	}

	private GraphValue Combine(GraphValue[] scalars)
	{
		GraphNode node = GraphNodes.Combine();
		AddNode(node);
		for (int i = 0; i < scalars.Length && i < 4; i++)
		{
			Connect(scalars[i], node, i);
		}
		return scalars.Length switch
		{
			2 => GraphValue.Output(node, 6, 2),
			3 => GraphValue.Output(node, 5, 3),
			_ => GraphValue.Output(node, 4, 4),
		};
	}

	/// <summary>
	/// Selects <paramref name="components"/> of a value: a prefix is used as is (consumers truncate), one component comes from
	/// a Split node, any other selection from a Split and a Combine.
	/// </summary>
	private GraphValue Swizzle(GraphValue value, int[] components)
	{
		if (value.Literal is { } literal)
		{
			return GraphValue.Constant([.. components.Select(c => c < literal.Length ? literal[c] : literal[0])]);
		}
		bool prefix = true;
		for (int i = 0; i < components.Length; i++)
		{
			prefix &= components[i] == i;
		}
		if (prefix)
		{
			return value with { Width = components.Length };
		}
		if (value.Width == 1)
		{
			return value with { Width = components.Length, SlotWidth = 1 };
		}
		GraphNode split = GetSplit(value);
		GraphValue[] lanes = [.. components.Select(c => GraphValue.Output(split, c + 1, 1))];
		return lanes.Length == 1 ? lanes[0] : Combine(lanes);
	}

	/// <summary>
	/// A value with exactly <paramref name="width"/> components, for nodes whose result depends on the width (Dot, Normalize).
	/// </summary>
	private GraphValue Exact(GraphValue value, int width)
	{
		if (value.Literal is not null || value.SlotWidth <= width)
		{
			return value;
		}
		GraphNode split = GetSplit(value);
		return Combine([.. Enumerable.Range(0, width).Select(c => GraphValue.Output(split, c + 1, 1))]);
	}

	private readonly Dictionary<(GraphNode, int), GraphNode> splits = [];

	private GraphNode GetSplit(GraphValue value)
	{
		if (!splits.TryGetValue((value.Node!, value.Slot), out GraphNode? split))
		{
			split = GraphNodes.Split();
			AddNode(split);
			Connect(value, split, 0);
			splits.Add((value.Node!, value.Slot), split);
		}
		return split;
	}

	private GraphNode GetPropertyNode(GraphProperty property)
	{
		if (!propertyNodes.TryGetValue(property, out GraphNode? node))
		{
			node = GraphNodes.Property(property);
			AddNode(node);
			propertyNodes.Add(property, node);
		}
		return node;
	}

	private GraphNode GetSplitTextureTransform(GraphProperty texture)
	{
		return GetInputNode($"SplitTextureTransform:{texture.ReferenceName}", () =>
		{
			GraphNode node = GraphNodes.SplitTextureTransform();
			document.Edges.Add(new GraphEdge(GetPropertyNode(texture), 0, node, 0));
			return node;
		});
	}

	private GraphProperty? TextureOfTransform(string name)
	{
		return properties.TryGetValue(name[..^3], out GraphProperty? texture) && texture.Type == GraphPropertyType.Texture2D && texture.UseTilingAndOffset ? texture : null;
	}

	private GraphValue GetSemantic(string name)
	{
		if (name.StartsWith("UV", StringComparison.Ordinal) && int.TryParse(name.AsSpan(2), out int channel))
		{
			return GraphValue.Output(GetInputNode(name, () => GraphNodes.Uv(channel)), 0, 4);
		}
		return name switch
		{
			SgSource.PositionWorld => GraphValue.Output(GetInputNode(name, () => GraphNodes.Position(2)), 0, 3),
			SgSource.PositionObject => GraphValue.Output(GetInputNode(name, () => GraphNodes.Position(0)), 0, 3),
			SgSource.NormalWorld => GraphValue.Output(GetInputNode(name, () => GraphNodes.Direction(false, 2)), 0, 3),
			SgSource.NormalObject => GraphValue.Output(GetInputNode(name, () => GraphNodes.Direction(false, 0)), 0, 3),
			SgSource.TangentWorld => GraphValue.Output(GetInputNode(name, () => GraphNodes.Direction(true, 2)), 0, 3),
			SgSource.TangentObject => GraphValue.Output(GetInputNode(name, () => GraphNodes.Direction(true, 0)), 0, 3),
			SgSource.VertexColor => GraphValue.Output(GetInputNode(name, GraphNodes.VertexColor), 0, 4),
			SgSource.ViewDirectionWorld => GraphValue.Output(GetInputNode(name, GraphNodes.ViewDirection), 0, 3),
			_ => GraphValue.Output(GetInputNode(name, GraphNodes.IsFrontFace), 0, 1),
		};
	}

	/// <summary>
	/// The Time node output slot and scale for one component of a time global, or null when there is none.
	/// </summary>
	private static (int Slot, float Scale)? GetTimeOutput(string name, int component)
	{
		return (name, component) switch
		{
			("_TimeParameters", 0) => (0, 1),
			("_TimeParameters", 1) => (1, 1),
			("_TimeParameters", 2) => (2, 1),
			("_Time", 0) => (0, 0.05f),
			("_Time", 1) => (0, 1),
			("_Time", 2) => (0, 2),
			("_Time", 3) => (0, 3),
			("_SinTime", 3) => (1, 1),
			("_CosTime", 3) => (2, 1),
			("unity_DeltaTime", 0) => (3, 1),
			("unity_DeltaTime", 2) => (4, 1),
			_ => null,
		};
	}

	/// <summary>
	/// The Time or Camera node output for one component of a global, or null when no node provides it.
	/// </summary>
	private GraphValue? GetGlobalOutput(string name, int component)
	{
		if (GetTimeOutput(name, component) is { } found)
		{
			GraphValue output = GraphValue.Output(GetInputNode("Time", GraphNodes.Time), found.Slot, 1);
			return found.Scale == 1 ? output : Binary(GraphNodes.Multiply(), output, GraphValue.Constant([found.Scale]), 1);
		}
		if (string.Equals(name, "_WorldSpaceCameraPos", StringComparison.Ordinal) && component < 3)
		{
			return Swizzle(GraphValue.Output(GetInputNode("Camera", GraphNodes.Camera), 0, 3), [component]);
		}
		return null;
	}

	private GraphNode GetInputNode(string key, Func<GraphNode> create)
	{
		if (!inputNodes.TryGetValue(key, out GraphNode? node))
		{
			node = create();
			AddNode(node);
			inputNodes.Add(key, node);
		}
		return node;
	}

	private void AddNode(GraphNode node)
	{
		document.Nodes.Add(node);
	}
}
