using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates MSL texture methods (<c>sample</c>, <c>sample_compare</c>, <c>read</c>, <c>write</c>, <c>gather</c> and the size
/// queries) to HLSL texture object methods.
/// </summary>
/// <remarks>
/// <para>
/// MSL passes the array slice as a separate argument and the level of detail as a tagged option (<c>bias(b)</c>,
/// <c>level(l)</c>, <c>gradient2d(dx, dy)</c>); HLSL appends the slice to the coordinate and has one method per option.
/// A texel offset is the argument after the options in both.
/// </para>
/// <para>
/// Vertex functions and kernels have no derivatives, so an MSL sample without a level reads level 0 there; HLSL requires
/// SampleLevel in vertex and compute shaders, so it is written explicitly.
/// </para>
/// </remarks>
internal sealed class MslTextureMethods(MslStageContext context, MslExpressionTranslator translator)
{
	private static readonly HashSet<string> SampleOptions = new(StringComparer.Ordinal)
	{
		"bias", "level", "gradient2d", "gradient3d", "gradientcube", "min_lod_clamp",
	};

	/// <summary>
	/// The HLSL object type of an MSL texture type, such as <c>Texture2DArray&lt;half4&gt;</c>.
	/// </summary>
	public static string GetHlslType(MslType texture)
	{
		string name = texture.Name;
		string shape = name.Contains("cube", StringComparison.Ordinal) ? "Cube"
			: name.Contains("3d", StringComparison.Ordinal) ? "3D"
			: name.Contains("1d", StringComparison.Ordinal) ? "1D"
			: "2D";
		string kind = name == "texture_buffer" ? "Buffer" : "Texture" + shape;
		if (name.Contains("_ms", StringComparison.Ordinal))
		{
			kind += "MS";
		}
		if (name.Contains("_array", StringComparison.Ordinal))
		{
			kind += "Array";
		}
		if (texture.IsWritableTexture)
		{
			kind = "RW" + kind;
		}
		string element = texture.IsDepthTexture
			? MslType.GetHlslScalarName(texture.Scalar)
			: MslType.CreateVector(texture.Scalar, 4).GetHlslName();
		// Multisampled and read-write textures need their element type written out.
		bool needsElement = texture.IsWritableTexture || kind.Contains("MS", StringComparison.Ordinal);
		return element == "float4" && !needsElement ? kind : $"{kind}<{element}>";
	}

	/// <summary>
	/// Translates a call of the texture method <paramref name="method"/>.
	/// </summary>
	public MslEmitted Translate(MslEmitted method, IReadOnlyList<MslExpression> arguments)
	{
		MslType texture = method.Type;
		string name = method.Text;
		switch (method.Method)
		{
			case "sample":
				return Sample(texture, name, arguments);
			case "sample_compare":
				return SampleCompare(texture, name, arguments);
			case "read":
				return Read(texture, name, arguments);
			case "write":
				return Write(texture, name, arguments);
			case "gather":
			case "gather_compare":
				return Gather(texture, name, arguments, method.Method == "gather_compare");
			case "calculate_clamped_lod":
			case "calculate_unclamped_lod":
				return LevelOfDetail(texture, name, arguments, method.Method == "calculate_clamped_lod");
			case "get_width":
			case "get_height":
			case "get_depth":
			case "get_num_mip_levels":
			case "get_array_size":
			case "get_num_samples":
				return Size(texture, name, method.Method, arguments);
			default:
				return Unsupported($"texture method {method.Method}");
		}
	}

	private MslEmitted Unsupported(string construct)
	{
		context.ReportUnsupported(construct);
		return MslEmitted.Value($"0 /* unsupported: {construct} */", MslType.Unknown, MslPrecedence.Primary);
	}

	private static bool IsArray(MslType texture)
	{
		return texture.Name.Contains("_array", StringComparison.Ordinal);
	}

	private static bool IsMultisampled(MslType texture)
	{
		return texture.Name.Contains("_ms", StringComparison.Ordinal);
	}

	private static int CoordinateSize(MslType texture)
	{
		string name = texture.Name;
		return name.Contains("cube", StringComparison.Ordinal) || name.Contains("3d", StringComparison.Ordinal) ? 3
			: name.Contains("1d", StringComparison.Ordinal) || name == "texture_buffer" ? 1
			: 2;
	}

	private MslType SampleResult(MslType texture)
	{
		return texture.IsDepthTexture ? MslType.CreateScalar(texture.Scalar) : MslType.CreateVector(texture.Scalar, 4);
	}

	/// <summary>
	/// Splits the arguments after the coordinate into the array slice, the options and the remaining arguments.
	/// </summary>
	private (string? Slice, List<MslCallExpression> Options, List<MslExpression> Remaining) SplitArguments(MslType texture, IReadOnlyList<MslExpression> arguments, int first)
	{
		string? slice = null;
		int position = first;
		if (IsArray(texture) && position < arguments.Count)
		{
			slice = translator.Translate(arguments[position]).Wrap(MslPrecedence.Assignment);
			position++;
		}
		List<MslCallExpression> options = [];
		List<MslExpression> rest = [];
		for (; position < arguments.Count; position++)
		{
			if (arguments[position] is MslCallExpression { FunctionName: { } option } call && SampleOptions.Contains(option))
			{
				options.Add(call);
			}
			else
			{
				rest.Add(arguments[position]);
			}
		}
		return (slice, options, rest);
	}

	private string Coordinate(MslType texture, MslExpression coordinate, string? slice)
	{
		string text = translator.Translate(coordinate).Wrap(MslPrecedence.Assignment);
		if (slice is null)
		{
			return text;
		}
		int size = CoordinateSize(texture) + 1;
		return $"float{size}({text}, {slice})";
	}

	private string MarkSampler(MslExpression sampler, bool comparison)
	{
		if (sampler is MslIdentifierExpression identifier && context.Samplers.TryGetValue(identifier.Name, out MslSamplerBinding? binding))
		{
			if (comparison)
			{
				binding.IsComparison = true;
			}
			else
			{
				binding.IsSampling = true;
			}
			return binding.Name;
		}
		return translator.Translate(sampler).Text;
	}

	private MslEmitted Sample(MslType texture, string name, IReadOnlyList<MslExpression> arguments)
	{
		if (arguments.Count < 2)
		{
			return Unsupported("sample with too few arguments");
		}
		string sampler = MarkSampler(arguments[0], false);
		(string? slice, List<MslCallExpression> options, List<MslExpression> rest) = SplitArguments(texture, arguments, 2);
		string coordinate = Coordinate(texture, arguments[1], slice);
		string offset = rest.Count > 0 ? ", " + translator.Translate(rest[0]).Wrap(MslPrecedence.Assignment) : string.Empty;
		if (rest.Count > 1)
		{
			context.ReportUnsupported("sample argument after the offset");
		}

		string call;
		MslCallExpression? option = options.FirstOrDefault(o => o.FunctionName != "min_lod_clamp");
		if (options.Any(o => o.FunctionName == "min_lod_clamp"))
		{
			context.ReportUnsupported("sample with min_lod_clamp");
		}
		switch (option?.FunctionName)
		{
			case "bias" when option.Arguments.Count == 1:
				string bias = translator.Translate(option.Arguments[0]).Wrap(MslPrecedence.Assignment);
				call = !context.HasDerivatives
					? $"SampleLevel({sampler}, {coordinate}, {bias}{offset})"
					: $"SampleBias({sampler}, {coordinate}, {bias}{offset})";
				break;
			case "level" when option.Arguments.Count == 1:
				call = $"SampleLevel({sampler}, {coordinate}, {translator.Translate(option.Arguments[0]).Wrap(MslPrecedence.Assignment)}{offset})";
				break;
			case "gradient2d" or "gradient3d" or "gradientcube" when option.Arguments.Count == 2:
				call = $"SampleGrad({sampler}, {coordinate}, {translator.Translate(option.Arguments[0]).Wrap(MslPrecedence.Assignment)}, {translator.Translate(option.Arguments[1]).Wrap(MslPrecedence.Assignment)}{offset})";
				break;
			case null:
				call = !context.HasDerivatives
					? $"SampleLevel({sampler}, {coordinate}, 0{offset})"
					: $"Sample({sampler}, {coordinate}{offset})";
				break;
			default:
				return Unsupported($"sample option {option.FunctionName}");
		}
		if (!texture.IsDepthTexture && texture.Scalar is MslScalarType.Float or MslScalarType.Half && context.NormalMapTextures.Contains(name))
		{
			// Mobile programs read normal maps as Unity stores them on mobile platforms, not as Direct3D stores them.
			return MslEmitted.Value($"{context.Helpers.RequestNormalMap()}({name}.{call})", SampleResult(texture), MslPrecedence.Postfix);
		}
		return MslEmitted.Value($"{name}.{call}", SampleResult(texture), MslPrecedence.Postfix);
	}

	private MslEmitted SampleCompare(MslType texture, string name, IReadOnlyList<MslExpression> arguments)
	{
		if (arguments.Count < 3)
		{
			return Unsupported("sample_compare with too few arguments");
		}
		string sampler = MarkSampler(arguments[0], true);
		(string? slice, List<MslCallExpression> options, List<MslExpression> rest) = SplitArguments(texture, arguments, 2);
		if (rest.Count == 0)
		{
			return Unsupported("sample_compare without a reference value");
		}
		string coordinate = Coordinate(texture, arguments[1], slice);
		string reference = translator.Translate(rest[0]).Wrap(MslPrecedence.Assignment);
		string offset = rest.Count > 1 ? ", " + translator.Translate(rest[1]).Wrap(MslPrecedence.Assignment) : string.Empty;

		bool levelZero = !context.HasDerivatives;
		foreach (MslCallExpression option in options)
		{
			if (option.FunctionName == "level" && option.Arguments.Count == 1 && context.Constants.TryEvaluate(option.Arguments[0]) is { } level && !level.IsTrue)
			{
				levelZero = true;
			}
			else
			{
				// Shader Model 5 has no comparison sample at another level, bias or gradient.
				context.ReportUnsupported($"sample_compare with {option.FunctionName}");
				levelZero = true;
			}
		}
		string method = levelZero ? "SampleCmpLevelZero" : "SampleCmp";
		return MslEmitted.Value($"{name}.{method}({sampler}, {coordinate}, {reference}{offset})", MslType.CreateScalar(texture.Scalar), MslPrecedence.Postfix);
	}

	private MslEmitted Read(MslType texture, string name, IReadOnlyList<MslExpression> arguments)
	{
		if (arguments.Count < 1)
		{
			return Unsupported("read without a coordinate");
		}
		MslType result = SampleResult(texture);
		string coordinate = translator.Translate(arguments[0]).Wrap(MslPrecedence.Assignment);
		List<string> rest = arguments.Skip(1).Select(a => translator.Translate(a).Wrap(MslPrecedence.Assignment)).ToList();
		int size = CoordinateSize(texture);
		if (texture.Name.Contains("cube", StringComparison.Ordinal))
		{
			return ReadCube(texture, name, coordinate, rest);
		}
		if (texture.IsWritableTexture)
		{
			context.RequiresShaderModel5 = true;
			string index = rest.Count > 0 && IsArray(texture) ? $"uint{size + 1}({coordinate}, {rest[0]})" : coordinate;
			return MslEmitted.Value($"{name}[{index}]", result, MslPrecedence.Postfix);
		}
		if (texture.Name == "texture_buffer")
		{
			return MslEmitted.Value($"{name}.Load({coordinate})", result, MslPrecedence.Postfix);
		}
		if (IsMultisampled(texture))
		{
			// read(coordinate, [slice,] sample)
			string sample = rest.Count > (IsArray(texture) ? 1 : 0) ? rest[^1] : "0";
			string location = IsArray(texture) && rest.Count > 0 ? $"int{size + 1}({coordinate}, {rest[0]})" : $"int{size}({coordinate})";
			return MslEmitted.Value($"{name}.Load({location}, {sample})", result, MslPrecedence.Postfix);
		}
		// read(coordinate, [slice,] [level])
		List<string> parts = [coordinate];
		int expected = IsArray(texture) ? 2 : 1;
		parts.AddRange(rest.Take(expected));
		if (rest.Count < expected)
		{
			parts.Add("0");
		}
		int components = size + parts.Count - 1;
		return MslEmitted.Value($"{name}.Load(int{components}({string.Join(", ", parts)}))", result, MslPrecedence.Postfix);
	}

	/// <summary>
	/// <c>read(texel, face, [slice,] [level])</c> of a cube texture, which HLSL cannot load: the texel is sampled at its center
	/// with a point sampler, which reads exactly that texel.
	/// </summary>
	private MslEmitted ReadCube(MslType texture, string name, string coordinate, List<string> rest)
	{
		if (texture.IsWritableTexture || texture.Scalar is not (MslScalarType.Float or MslScalarType.Half) || rest.Count == 0)
		{
			return Unsupported("read from a cube texture");
		}
		string face = rest[0];
		int levelIndex = IsArray(texture) ? 2 : 1;
		string slice = IsArray(texture) && rest.Count > 1 ? rest[1] : string.Empty;
		string level = rest.Count > levelIndex ? rest[levelIndex] : "0";
		string size = $"{context.Helpers.RequestTextureSize(texture)}({name}, {level}).xy";
		string direction = $"{context.Helpers.RequestCubeTexelDirection()}({coordinate}, {face}, {size})";
		string location = slice.Length > 0 ? $"float4({direction}, {slice})" : direction;
		string sampler = context.RequestPointSampler();
		return MslEmitted.Value($"{name}.SampleLevel({sampler}, {location}, {level})", SampleResult(texture), MslPrecedence.Postfix);
	}

	private MslEmitted Write(MslType texture, string name, IReadOnlyList<MslExpression> arguments)
	{
		if (arguments.Count < 2)
		{
			return Unsupported("write with too few arguments");
		}
		context.RequiresShaderModel5 = true;
		string value = translator.Translate(arguments[0]).Wrap(MslPrecedence.Assignment);
		string coordinate = translator.Translate(arguments[1]).Wrap(MslPrecedence.Assignment);
		if (IsArray(texture) && arguments.Count > 2)
		{
			coordinate = $"uint{CoordinateSize(texture) + 1}({coordinate}, {translator.Translate(arguments[2]).Wrap(MslPrecedence.Assignment)})";
		}
		return MslEmitted.Value($"{name}[{coordinate}] = {value}", MslType.Void, MslPrecedence.Assignment);
	}

	private MslEmitted Gather(MslType texture, string name, IReadOnlyList<MslExpression> arguments, bool compare)
	{
		if (arguments.Count < 2)
		{
			return Unsupported("gather with too few arguments");
		}
		context.RequiresShaderModel5 = true;
		string sampler = MarkSampler(arguments[0], compare);
		(string? slice, List<MslCallExpression> _, List<MslExpression> rest) = SplitArguments(texture, arguments, 2);
		string coordinate = Coordinate(texture, arguments[1], slice);
		string channel = "Red";
		List<string> extra = [];
		if (compare && rest.Count > 0)
		{
			extra.Add(translator.Translate(rest[0]).Wrap(MslPrecedence.Assignment));
			rest.RemoveAt(0);
		}
		foreach (MslExpression argument in rest)
		{
			if (argument is MslIdentifierExpression { Name: { } component } && component.StartsWith("component::", StringComparison.Ordinal))
			{
				channel = component["component::".Length..] switch
				{
					"y" => "Green",
					"z" => "Blue",
					"w" => "Alpha",
					_ => "Red",
				};
			}
			else
			{
				extra.Add(translator.Translate(argument).Wrap(MslPrecedence.Assignment));
			}
		}
		string method = compare ? "GatherCmp" + channel : "Gather" + channel;
		string tail = extra.Count > 0 ? ", " + string.Join(", ", extra) : string.Empty;
		return MslEmitted.Value($"{name}.{method}({sampler}, {coordinate}{tail})", MslType.CreateVector(texture.Scalar, 4), MslPrecedence.Postfix);
	}

	/// <summary>
	/// <c>calculate_clamped_lod(sampler, coordinate)</c> and <c>calculate_unclamped_lod</c>: the level of detail a sample would use.
	/// </summary>
	private MslEmitted LevelOfDetail(MslType texture, string name, IReadOnlyList<MslExpression> arguments, bool clamped)
	{
		if (arguments.Count < 2)
		{
			return Unsupported("level of detail query with too few arguments");
		}
		if (!context.HasDerivatives)
		{
			return Unsupported($"level of detail query in a {(context.IsKernel ? "kernel" : "vertex function")}");
		}
		// CalculateLevelOfDetail needs Shader Model 4.1.
		context.RequiresShaderModel5 = true;
		string sampler = MarkSampler(arguments[0], false);
		string coordinate = translator.Translate(arguments[1]).Wrap(MslPrecedence.Assignment);
		string method = clamped ? "CalculateLevelOfDetail" : "CalculateLevelOfDetailUnclamped";
		return MslEmitted.Value($"{name}.{method}({sampler}, {coordinate})", MslType.Float, MslPrecedence.Postfix);
	}

	private MslEmitted Size(MslType texture, string name, string method, IReadOnlyList<MslExpression> arguments)
	{
		string lod = arguments.Count > 0 ? translator.Translate(arguments[0]).Wrap(MslPrecedence.Assignment) : "0";
		string helper = context.Helpers.RequestTextureSize(texture);
		string component = method switch
		{
			"get_width" => "x",
			"get_height" => "y",
			"get_depth" or "get_array_size" => "z",
			_ => "w",
		};
		string call = IsMultisampled(texture) ? $"{helper}({name})" : $"{helper}({name}, {lod})";
		return MslEmitted.Value($"{call}.{component}", MslType.UInt, MslPrecedence.Postfix);
	}
}
