using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Writes the recovered values that have no node equivalent as the body of one Custom Function node per stage.
/// </summary>
/// <remarks>
/// The function's inputs are the leaves the values read: properties and textures (as ports fed by Property nodes) and mesh
/// values (fed by UV, Position, Normal Vector and similar nodes). Time, the camera position and the values Unity derives from
/// texture properties (<c>_ST</c>, <c>_TexelSize</c>, <c>_GlobalMipBias</c>) are read by name, because the generated shader
/// declares them globally, and so are the pipeline values of <see cref="PipelineGlobals"/>, with stand-ins for Shader Graph's
/// previews. Subexpressions used more than once become local variables. Port names drop the leading underscore
/// of property names, so they never collide with the properties themselves.
/// </remarks>
/// <param name="converter">The converter that provides the input nodes.</param>
/// <param name="document">The graph the node is added to.</param>
/// <param name="name">The function name; Shader Graph appends the precision suffix.</param>
/// <param name="vertex">Whether the function runs in the vertex stage, where texture samples need an explicit level.</param>
internal sealed partial class CustomFunctionBuilder(NodeConverter converter, GraphDocument document, string name, bool vertex)
{
	/// <summary>
	/// The slot id of the first output; inputs are numbered from 0.
	/// </summary>
	private const int FirstOutputSlot = 1000;

	/// <summary>
	/// One value the function computes.
	/// </summary>
	/// <param name="Name">The output port name.</param>
	/// <param name="Value">The value.</param>
	/// <param name="Width">The number of components of the output.</param>
	private sealed record class Output(string Name, VectorExpression Value, int Width);

	private readonly GraphNode node = GraphNodes.CustomFunction(name, string.Empty);
	private readonly List<Output> outputs = [];
	private readonly Dictionary<SgSource, string> inputPorts = [];
	private readonly List<(string Name, GraphSlotType Type, GraphValue Source)> inputs = [];
	private readonly HashSet<string> usedNames = new(StringComparer.Ordinal);
	private readonly Dictionary<VectorExpression, int> uses = [];
	private readonly Dictionary<VectorExpression, string> locals = [];
	private readonly Dictionary<VectorExpression, bool> writable = [];
	private readonly StringBuilder body = new();
	private readonly HashSet<string> pipelineGlobals = new(StringComparer.Ordinal);
	private readonly HashSet<string> keywords = new(StringComparer.Ordinal);
	private int nextLocal;

	/// <summary>
	/// The local that holds whether <paramref name="keyword"/> is on, set by the preprocessor at the start of the body.
	/// </summary>
	private static string KeywordLocal(string keyword)
	{
		return $"keyword{keyword}";
	}

	/// <summary>
	/// The pipeline values (see <see cref="PipelineGlobals"/>) the body reads by name, once <see cref="Finish"/> has run.
	/// </summary>
	public IReadOnlyCollection<string> PipelineGlobalsRead => pipelineGlobals;

	/// <summary>
	/// Whether every leaf of <paramref name="value"/> can be provided to a Custom Function.
	/// </summary>
	/// <remarks>
	/// Memoized per node: values share subexpressions, and walking them as a tree takes time exponential in the sharing.
	/// </remarks>
	public bool CanWrite(VectorExpression value)
	{
		if (writable.TryGetValue(value, out bool known))
		{
			return known;
		}
		// Deep expressions throw a catchable exception here instead of overflowing the stack, which would end the export.
		RuntimeHelpers.EnsureSufficientExecutionStack();
		bool result = value.Kind switch
		{
			VectorKind.Source => CanProvide(value.Source),
			VectorKind.Sample => converter.FindProperty(value.Texture!.Name) is { IsTexture: true } && value.Children.All(CanWrite),
			VectorKind.Operation => value.Op != SgOp.Unknown && value.Children.All(CanWrite),
			_ => value.Children.All(CanWrite),
		};
		writable[value] = result;
		return result;
	}

	/// <summary>
	/// The part of <see cref="CanWrite"/> that looks at one leaf or sample alone, without its operands, for the report of a value
	/// that cannot be written.
	/// </summary>
	public bool CanProvide(SgExpression leaf)
	{
		return leaf.Op switch
		{
			SgOp.Unknown => false,
			SgOp.Source => CanProvide(leaf.Source),
			SgOp.Sample => converter.FindProperty(leaf.Texture!.Name) is { IsTexture: true },
			_ => true,
		};
	}

	private bool CanProvide(SgSource source)
	{
		return source.Kind switch
		{
			SgSourceKind.Property => converter.FindProperty(source.Name) is { IsTexture: false },
			SgSourceKind.Semantic => source.Name is not (SgSource.TangentSign or SgSource.PixelPosition),
			SgSourceKind.Global => SgExpressionQueries.IsSurfaceGlobal(source.Name) || ReadsPipelineGlobal(source.Name),
			SgSourceKind.Keyword => converter.FindKeyword(source.Name) is not null,
			_ => false,
		};
	}

	/// <summary>
	/// Whether the function has outputs.
	/// </summary>
	public bool IsEmpty => outputs.Count == 0;

	/// <summary>
	/// The body, once <see cref="Finish"/> has run.
	/// </summary>
	public string Body => body.ToString();

	/// <summary>
	/// Adds an output that computes <paramref name="value"/>, which must satisfy <see cref="CanWrite"/>.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="outputName">The port name; made unique when taken.</param>
	/// <returns>The output, to connect to the nodes that use it.</returns>
	public GraphValue AddOutput(VectorExpression value, string outputName)
	{
		string unique = outputName;
		for (int i = 2; !usedNames.Add(unique); i++)
		{
			unique = $"{outputName}{i.ToString(CultureInfo.InvariantCulture)}";
		}
		int width = Math.Clamp(value.Width, 1, 4);
		GraphSlot slot = new(FirstOutputSlot + outputs.Count, unique, unique, true, VectorSlot(width));
		slot.Stage = vertex ? 1 : 2;
		node.Slots.Add(slot);
		outputs.Add(new Output(unique, value, width));
		return GraphValue.Output(node, slot.Id, width);
	}

	/// <summary>
	/// Writes the body, adds the input ports, and adds the node to the graph when it has outputs.
	/// </summary>
	/// <param name="header">Comment lines that start the body.</param>
	public void Finish(IReadOnlyList<string> header)
	{
		if (outputs.Count == 0)
		{
			return;
		}
		foreach (Output output in outputs)
		{
			CountUses(output.Value);
		}
		foreach (string line in header)
		{
			body.Append("// ").Append(line).Append('\n');
		}
		int afterHeader = body.Length;
		List<string> assignments = [];
		foreach (Output output in outputs)
		{
			string expression = EmitFloat(output.Value, vertex);
			assignments.Add($"{output.Name} = {Widen(expression, output.Value.Width, output.Width)};");
		}
		foreach (string assignment in assignments)
		{
			body.Append(assignment).Append('\n');
		}
		// The stand-ins and the keyword states go before the locals, which may read them.
		List<string> standIns = PipelineGlobals.GetPreviewStandIns(pipelineGlobals);
		standIns.AddRange(GetHighDefinitionMatrixDeclarations());
		foreach (string keyword in keywords.Order(StringComparer.Ordinal))
		{
			standIns.AddRange([$"#if defined({keyword})", $"bool {KeywordLocal(keyword)} = true;", "#else", $"bool {KeywordLocal(keyword)} = false;", "#endif"]);
		}
		if (standIns.Count > 0)
		{
			body.Insert(afterHeader, string.Concat(standIns.Select(line => line + "\n")));
		}

		int index = node.Fields.FindIndex(f => f.Key == "m_FunctionBody");
		node.Fields[index] = new("m_FunctionBody", body.ToString().TrimEnd('\n'));
		for (int i = 0; i < inputs.Count; i++)
		{
			node.Slots.Insert(i, new GraphSlot(i, inputs[i].Name, inputs[i].Name, false, inputs[i].Type));
		}
		document.Nodes.Add(node);
		for (int i = 0; i < inputs.Count; i++)
		{
			converter.Connect(inputs[i].Source, node, i);
		}
	}

	private void CountUses(VectorExpression value)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		uses[value] = uses.GetValueOrDefault(value) + 1;
		if (uses[value] == 1)
		{
			foreach (VectorExpression child in value.Children)
			{
				CountUses(child);
			}
		}
	}

	private string Emit(VectorExpression value, bool vertex)
	{
		if (locals.TryGetValue(value, out string? local))
		{
			return local;
		}
		RuntimeHelpers.EnsureSufficientExecutionStack();
		string text = value.Kind switch
		{
			VectorKind.Constant => Literal(value.Values),
			VectorKind.Source => EmitSource(value),
			VectorKind.Sample => EmitSample(value, vertex),
			VectorKind.Dot => $"dot({EmitFloat(value.Children[0], vertex)}, {EmitFloat(value.Children[1], vertex)})",
			VectorKind.Normalize => $"normalize({EmitFloat(value.Children[0], vertex)})",
			VectorKind.Combine => EmitCombine(value, vertex),
			VectorKind.Operation when SgIntegerOps.IsBitOperation(value.Op) => EmitInteger(value, vertex),
			_ => EmitOperation(value, vertex),
		};
		bool worthALocal = value.Kind is not (VectorKind.Constant or VectorKind.Source) && value.Op != SgOp.IntegerConstant && uses.GetValueOrDefault(value) > 1;
		if (!worthALocal)
		{
			return text;
		}
		string name = $"v{(nextLocal++).ToString(CultureInfo.InvariantCulture)}";
		string type = KindOf(value) switch
		{
			HlslKind.Bool => value.Width == 1 ? "bool" : $"bool{value.Width.ToString(CultureInfo.InvariantCulture)}",
			HlslKind.UInt => UIntType(value.Width),
			_ => Type(value.Width),
		};
		body.Append($"{type} {name} = {text};\n");
		locals[value] = name;
		return name;
	}

	private string EmitOperation(VectorExpression value, bool vertex)
	{
		VectorExpression[] children = value.Children;
		string Child(int i)
		{
			return EmitFloat(children[i], vertex);
		}

		switch (value.Op)
		{
			case SgOp.Add:
				{
					StringBuilder sum = new();
					foreach (VectorExpression child in children)
					{
						if (child.Kind == VectorKind.Operation && child.Op == SgOp.Negate)
						{
							sum.Append(sum.Length == 0 ? "-" : " - ").Append(EmitFloat(child.Children[0], vertex));
						}
						else
						{
							if (sum.Length > 0)
							{
								sum.Append(" + ");
							}
							sum.Append(EmitFloat(child, vertex));
						}
					}
					return $"({sum})";
				}
			case SgOp.Multiply:
				return $"({string.Join(" * ", children.Select(c => EmitFloat(c, vertex)))})";
			case SgOp.Negate:
				return $"(-{Child(0)})";
			case SgOp.Divide:
				return $"({Child(0)} / {Child(1)})";
			case SgOp.Minimum:
				return $"min({Child(0)}, {Child(1)})";
			case SgOp.Maximum:
				return $"max({Child(0)}, {Child(1)})";
			case SgOp.Compare when value.IsIntegerComparison:
				return EmitIntegerComparison(value, vertex);
			case SgOp.Compare:
				{
					string relation = value.Relation switch
					{
						SgCompare.Equal => "==",
						SgCompare.NotEqual => "!=",
						SgCompare.Less => "<",
						SgCompare.LessEqual => "<=",
						SgCompare.Greater => ">",
						_ => ">=",
					};
					return $"({Child(0)} {relation} {Child(1)})";
				}
			case SgOp.And:
				return $"({Emit(children[0], vertex)} && {Emit(children[1], vertex)})";
			case SgOp.Or:
				return $"({Emit(children[0], vertex)} || {Emit(children[1], vertex)})";
			case SgOp.Not:
				return $"(!{Emit(children[0], vertex)})";
			case SgOp.Select when KindOf(value) == HlslKind.UInt:
				return $"({Emit(children[0], vertex)} ? {EmitUInt(children[1], vertex)} : {EmitUInt(children[2], vertex)})";
			case SgOp.Select:
				return $"({Emit(children[0], vertex)} ? {Child(1)} : {Child(2)})";
			default:
				{
					string function = value.Op switch
					{
						SgOp.Reciprocal => "rcp",
						SgOp.SquareRoot => "sqrt",
						SgOp.ReciprocalSquareRoot => "rsqrt",
						SgOp.Saturate => "saturate",
						SgOp.Absolute => "abs",
						SgOp.Exponent2 => "exp2",
						SgOp.Logarithm2 => "log2",
						SgOp.Sine => "sin",
						SgOp.Cosine => "cos",
						SgOp.Fraction => "frac",
						SgOp.Floor => "floor",
						SgOp.Ceiling => "ceil",
						SgOp.Round => "round",
						SgOp.Truncate => "trunc",
						SgOp.DdX => "ddx",
						SgOp.DdY => "ddy",
						_ => throw new InvalidOperationException($"{value.Op} has no HLSL form."),
					};
					return $"{function}({Child(0)})";
				}
		}
	}

	private string EmitSource(VectorExpression value)
	{
		SgSource source = value.Source;
		if (source.Kind == SgSourceKind.Keyword)
		{
			keywords.Add(source.Name);
			return KeywordLocal(source.Name);
		}
		if (source.Kind == SgSourceKind.Global && ReadsPipelineGlobal(source.Name))
		{
			return EmitPipelineGlobal(source.Name, value.Components);
		}
		if (source.Kind == SgSourceKind.Global)
		{
			return $"{source.Name}.{VectorExpression.Swizzle(value.Components)}";
		}
		string port = GetPort(source);
		if (source.Kind == SgSourceKind.Semantic && source.Name == SgSource.FrontFace)
		{
			return port;
		}
		int width = source.Kind == SgSourceKind.Property ? converter.FindProperty(source.Name)!.Width : SemanticWidth(source.Name);
		return width == 1 ? port : $"{port}.{VectorExpression.Swizzle(value.Components)}";
	}

	private string EmitSample(VectorExpression value, bool vertex)
	{
		SgTexture texture = value.Texture!;
		string port = GetPort(new SgSource(SgSourceKind.Property, texture.Name, 0));
		string coordinates = EmitFloat(value.Children[0], vertex);
		int extra = value.SampleExtraStart;
		string Extra(int i)
		{
			return EmitFloat(value.Children[extra + i], vertex);
		}

		string resource = $"{port}.tex, {port}.samplerstate";
		string call;
		if (texture.Dimension == 5)
		{
			string uv = extra == 2 ? coordinates : $"({coordinates}).xy";
			string index = extra == 2 ? EmitFloat(value.Children[1], vertex) : $"({coordinates}).z";
			call = (texture.Kind, vertex) switch
			{
				(SgSampleKind.Level, _) => $"SAMPLE_TEXTURE2D_ARRAY_LOD({resource}, {uv}, {index}, {Extra(0)})",
				(_, true) => $"SAMPLE_TEXTURE2D_ARRAY_LOD({resource}, {uv}, {index}, 0)",
				(SgSampleKind.Bias, _) => $"SAMPLE_TEXTURE2D_ARRAY_BIAS({resource}, {uv}, {index}, {Extra(0)})",
				_ => $"SAMPLE_TEXTURE2D_ARRAY({resource}, {uv}, {index})",
			};
		}
		else
		{
			string prefix = texture.Dimension switch
			{
				4 => "SAMPLE_TEXTURECUBE",
				3 => "SAMPLE_TEXTURE3D",
				_ => "SAMPLE_TEXTURE2D",
			};
			call = (texture.Kind, vertex) switch
			{
				(SgSampleKind.Level, _) => $"{prefix}_LOD({resource}, {coordinates}, {Extra(0)})",
				(_, true) => $"{prefix}_LOD({resource}, {coordinates}, 0)",
				(SgSampleKind.Bias, _) when texture.Dimension != 3 => $"{prefix}_BIAS({resource}, {coordinates}, {Extra(0)})",
				(SgSampleKind.Gradient, _) when texture.Dimension == 2 => $"{prefix}_GRAD({resource}, {coordinates}, {Extra(0)}, {Extra(1)})",
				_ => $"{prefix}({resource}, {coordinates})",
			};
		}
		return $"{call}.{VectorExpression.Swizzle(value.Components)}";
	}

	private string GetPort(SgSource source)
	{
		SgSource key = source with { Component = 0 };
		if (inputPorts.TryGetValue(key, out string? port))
		{
			return port;
		}
		GraphValue node = converter.ConvertInput(key) ?? throw new InvalidOperationException($"{source.Name} cannot be a Custom Function input.");
		port = key.Kind == SgSourceKind.Property ? GraphNames.PortName(key.Name) : key.Name;
		string unique = port;
		for (int i = 2; !usedNames.Add(unique); i++)
		{
			unique = $"{port}{i.ToString(CultureInfo.InvariantCulture)}";
		}
		GraphSlotType type;
		if (key.Kind == SgSourceKind.Property)
		{
			GraphProperty property = converter.FindProperty(key.Name)!;
			type = property.Type switch
			{
				GraphPropertyType.Texture2D => GraphSlotType.Texture2DInput,
				GraphPropertyType.Texture2DArray => GraphSlotType.Texture2DArrayInput,
				GraphPropertyType.Texture3D => GraphSlotType.Texture3DInput,
				GraphPropertyType.Cubemap => GraphSlotType.CubemapInput,
				GraphPropertyType.Boolean => GraphSlotType.Boolean,
				_ => VectorSlot(property.Width),
			};
		}
		else
		{
			type = key.Name == SgSource.FrontFace ? GraphSlotType.Boolean : VectorSlot(SemanticWidth(key.Name));
		}
		inputs.Add((unique, type, node));
		inputPorts.Add(key, unique);
		return unique;
	}

	private static GraphSlotType VectorSlot(int width)
	{
		return width switch
		{
			1 => GraphSlotType.Vector1,
			2 => GraphSlotType.Vector2,
			3 => GraphSlotType.Vector3,
			_ => GraphSlotType.Vector4,
		};
	}

	private static int SemanticWidth(string name)
	{
		return name switch
		{
			SgSource.VertexColor or SgSource.ScreenPosition or SgSource.ScreenPositionRaw or SgSource.ScreenPixel => 4,
			SgSource.FrontFace or SgSource.SceneDepth => 1,
			_ => name.StartsWith("UV", StringComparison.Ordinal) ? 4 : 3,
		};
	}

	private static bool IsBoolean(VectorExpression value)
	{
		return value.Kind == VectorKind.Operation && value.Op is SgOp.Compare or SgOp.And or SgOp.Or or SgOp.Not;
	}

	private static string Type(int width)
	{
		return width == 1 ? "float" : $"float{width.ToString(CultureInfo.InvariantCulture)}";
	}

	private static string Widen(string expression, int width, int target)
	{
		if (width == target)
		{
			return expression;
		}
		if (width == 1)
		{
			return target == 1 ? expression : $"({expression}).{new string('x', target)}";
		}
		return width > target ? $"({expression}).{"xyzw"[..target]}" : $"{Type(target)}({expression}, {string.Join(", ", Enumerable.Repeat("0", target - width))})";
	}

	/// <summary>
	/// An HLSL literal of <paramref name="values"/>.
	/// </summary>
	public static string Literal(float[] values)
	{
		string[] parts = [.. values.Select(FormatFloat)];
		return parts.Length == 1 ? parts[0] : $"float{parts.Length.ToString(CultureInfo.InvariantCulture)}({string.Join(", ", parts)})";
	}

	private static string FormatFloat(float value)
	{
		string text = value.ToString("R", CultureInfo.InvariantCulture);
		return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? text : $"{text}.0";
	}
}
