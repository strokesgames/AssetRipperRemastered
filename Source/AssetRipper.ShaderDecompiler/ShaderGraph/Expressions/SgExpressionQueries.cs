namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// Structural queries over <see cref="SgExpression"/> graphs: leaves, terms, factors and the transform shapes Unity's
/// generated code produces.
/// </summary>
internal static class SgExpressionQueries
{
	/// <summary>
	/// The constant buffer members that hold time values Shader Graph exposes through its Time node.
	/// </summary>
	private static readonly HashSet<string> TimeGlobals = new(StringComparer.Ordinal)
	{
		"_Time", "_TimeParameters", "_SinTime", "_CosTime", "unity_DeltaTime",
	};

	/// <summary>
	/// The constant buffer members a surface may read through Shader Graph nodes without depending on lights.
	/// </summary>
	private static readonly HashSet<string> SurfaceGlobals = new(StringComparer.Ordinal)
	{
		"_WorldSpaceCameraPos", "_GlobalMipBias",
	};

	/// <summary>
	/// The terms of a sum; a value that is not a sum is its own only term.
	/// </summary>
	public static IReadOnlyList<SgExpression> Terms(SgExpression expression)
	{
		return expression.Op == SgOp.Add ? expression.Children : [expression];
	}

	/// <summary>
	/// The factors of a product, with a negation turned into a factor of -1.
	/// </summary>
	public static List<SgExpression> Factors(SgExpression expression, SgExpressionFactory factory)
	{
		if (expression.Op == SgOp.Negate)
		{
			List<SgExpression> inner = Factors(expression.Children[0], factory);
			inner.Add(factory.Constant(-1));
			return inner;
		}
		return expression.Op == SgOp.Multiply ? [.. expression.Children] : [expression];
	}

	/// <summary>
	/// All leaves read by <paramref name="expression"/>.
	/// </summary>
	public static HashSet<SgSource> Sources(SgExpression expression)
	{
		HashSet<SgSource> sources = [];
		HashSet<SgExpression> visited = [];
		Stack<SgExpression> pending = new();
		pending.Push(expression);
		while (pending.Count > 0)
		{
			SgExpression current = pending.Pop();
			if (!visited.Add(current))
			{
				continue;
			}
			if (current.Op == SgOp.Source)
			{
				sources.Add(current.Source);
			}
			foreach (SgExpression child in current.Children)
			{
				pending.Push(child);
			}
		}
		return sources;
	}

	/// <summary>
	/// Every node of <paramref name="roots"/>, each once.
	/// </summary>
	public static List<SgExpression> Nodes(IEnumerable<SgExpression> roots)
	{
		List<SgExpression> nodes = [];
		HashSet<SgExpression> visited = [];
		Stack<SgExpression> pending = new(roots);
		while (pending.Count > 0)
		{
			SgExpression current = pending.Pop();
			if (!visited.Add(current))
			{
				continue;
			}
			nodes.Add(current);
			foreach (SgExpression child in current.Children)
			{
				pending.Push(child);
			}
		}
		return nodes;
	}

	/// <summary>
	/// Whether <paramref name="expression"/> contains an <see cref="SgOp.Unknown"/> node.
	/// </summary>
	public static bool HasUnknown(SgExpression expression)
	{
		return Nodes([expression]).Any(n => n.Op == SgOp.Unknown);
	}

	/// <summary>
	/// Whether <paramref name="expression"/> only reads what a Shader Graph surface can read: material properties, textures,
	/// mesh inputs, time and the camera, never lights, shadows, fog or the ambient probe.
	/// </summary>
	/// <param name="expression">The expression.</param>
	/// <param name="textureNames">The texture properties of the shader; samples of other textures are not surface values.</param>
	public static bool IsSurfaceOnly(SgExpression expression, IReadOnlySet<string> textureNames)
	{
		foreach (SgExpression node in Nodes([expression]))
		{
			switch (node.Op)
			{
				case SgOp.Unknown:
					return false;
				case SgOp.Sample when !textureNames.Contains(node.Texture!.Name):
					return false;
				case SgOp.Source:
					switch (node.Source.Kind)
					{
						case SgSourceKind.Interpolator:
						case SgSourceKind.Attribute:
							return false;
						case SgSourceKind.Global when !IsSurfaceGlobal(node.Source.Name):
							return false;
					}
					break;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether a constant buffer member is one a surface may read: time, the camera position, or a value derived from a texture property.
	/// </summary>
	public static bool IsSurfaceGlobal(string name)
	{
		return TimeGlobals.Contains(name) || SurfaceGlobals.Contains(name) || ProgramInterpreter.IsTextureDerivedName(name);
	}

	/// <summary>
	/// Whether <paramref name="expression"/> reads a source of kind <paramref name="kind"/> named <paramref name="name"/>.
	/// </summary>
	public static bool Reads(SgExpression expression, SgSourceKind kind, string name)
	{
		return Sources(expression).Any(s => s.Kind == kind && string.Equals(s.Name, name, StringComparison.Ordinal));
	}

	/// <summary>
	/// Removes the normalization <c>x * rsqrt(...)</c> from one lane of a normalized vector.
	/// </summary>
	/// <returns>The lane before normalization, or the lane itself when it is not normalized.</returns>
	public static SgExpression StripNormalization(SgExpression lane, SgExpressionFactory factory)
	{
		if (lane.Op != SgOp.Multiply)
		{
			return lane;
		}
		List<SgExpression> factors = [.. lane.Children];
		int index = factors.FindIndex(f => f.Op == SgOp.ReciprocalSquareRoot);
		if (index < 0)
		{
			return lane;
		}
		factors.RemoveAt(index);
		return factory.Multiply(factors);
	}

	/// <summary>
	/// Whether <paramref name="lanes"/> are <c>v * rsqrt(dot(v, v))</c> for one vector <c>v</c>, which is returned.
	/// </summary>
	public static bool TryMatchNormalize(IReadOnlyList<SgExpression> lanes, SgExpressionFactory factory, [NotNullWhen(true)] out SgExpression[]? vector)
	{
		vector = null;
		if (lanes.Count < 2 || lanes.Any(l => l.Op != SgOp.Multiply))
		{
			return false;
		}
		SgExpression? scale = null;
		SgExpression[] inner = new SgExpression[lanes.Count];
		for (int i = 0; i < lanes.Count; i++)
		{
			SgExpression? rsqrt = lanes[i].Children.FirstOrDefault(c => c.Op == SgOp.ReciprocalSquareRoot);
			if (rsqrt is null || (scale is not null && !ReferenceEquals(scale, rsqrt)))
			{
				return false;
			}
			scale = rsqrt;
			inner[i] = factory.Multiply(lanes[i].Children.Where(c => !ReferenceEquals(c, rsqrt)));
		}
		SgExpression argument = scale!.Children[0];
		if (argument.Op == SgOp.Maximum)
		{
			// URP guards the length with max(dot(v, v), FLT_MIN).
			argument = argument.Children.FirstOrDefault(c => c.Op != SgOp.Constant) ?? argument;
		}
		SgExpression squares = factory.Add(inner.Select(v => factory.Multiply(v, v)));
		if (!ReferenceEquals(squares, argument) && !SgNumericEvaluator.AreEquivalent(squares, argument))
		{
			return false;
		}
		vector = inner;
		return true;
	}

	/// <summary>
	/// Splits one lane of a matrix-vector product into the vector it transforms.
	/// </summary>
	/// <param name="lane">The lane, a sum of three products with matrix elements and optionally the translation element.</param>
	/// <param name="matrix">The matrix member name, such as <c>unity_ObjectToWorld</c>.</param>
	/// <param name="index">The row (for <c>mul(M, v)</c>) or column (for <c>mul(v, M)</c>) the lane belongs to.</param>
	/// <param name="vectorOnLeft">True for <c>mul(v, M)</c>, where the lane is a column of the matrix.</param>
	/// <param name="factory">The factory.</param>
	/// <param name="vector">The three components of the transformed vector.</param>
	/// <param name="hasTranslation">Whether the lane adds the translation element, as a position transform does.</param>
	/// <param name="allowMissing">Whether a component without a product is 0, as when the compiler folded a constant 0 away;
	/// otherwise every component must have one.</param>
	public static bool TryDecomposeTransform(SgExpression lane, string matrix, int index, bool vectorOnLeft, SgExpressionFactory factory,
		[NotNullWhen(true)] out SgExpression[]? vector, out bool hasTranslation, bool allowMissing = false)
	{
		vector = null;
		hasTranslation = false;
		SgExpression?[] found = new SgExpression?[3];
		foreach (SgExpression term in Terms(lane))
		{
			List<SgExpression> factors = Factors(term, factory);
			int matrixFactor = -1;
			int element = -1;
			for (int f = 0; f < factors.Count; f++)
			{
				if (factors[f].Op == SgOp.Source && factors[f].Source.Kind == SgSourceKind.Global
					&& string.Equals(factors[f].Source.Name, matrix, StringComparison.Ordinal))
				{
					if (matrixFactor >= 0)
					{
						return false;
					}
					matrixFactor = f;
					element = factors[f].Source.Component;
				}
			}
			if (matrixFactor < 0)
			{
				return false;
			}
			int row = element / 4;
			int column = element % 4;
			int other = vectorOnLeft ? row : column;
			int own = vectorOnLeft ? column : row;
			if (own != index)
			{
				return false;
			}
			factors.RemoveAt(matrixFactor);
			if (other == 3)
			{
				if (hasTranslation || factors.Count > 0)
				{
					return false;
				}
				hasTranslation = true;
				continue;
			}
			if (found[other] is not null)
			{
				return false;
			}
			found[other] = factory.Multiply(factors);
		}
		if (allowMissing ? found.All(f => f is null) : found.Any(f => f is null))
		{
			return false;
		}
		vector = [.. found.Select(f => f ?? factory.Constant(0))];
		return true;
	}

	/// <summary>
	/// Reads the vector that lanes <paramref name="start"/> to <paramref name="start"/> + 2 transform, when the three lanes are
	/// the normalized product of <paramref name="matrix"/> without translation and one vector, as a vertex program writes a
	/// world space direction. Components the compiler folded to 0 are allowed.
	/// </summary>
	/// <param name="lanes">The lanes of an output.</param>
	/// <param name="start">The lane of the x component.</param>
	/// <param name="matrix">The matrix member name.</param>
	/// <param name="vectorOnLeft">True for <c>mul(v, M)</c>.</param>
	/// <param name="factory">The factory.</param>
	/// <param name="vector">The transformed vector, the same for all three lanes.</param>
	public static bool TryDecomposeDirection(IReadOnlyList<SgExpression?> lanes, int start, string matrix, bool vectorOnLeft, SgExpressionFactory factory,
		[NotNullWhen(true)] out SgExpression[]? vector)
	{
		vector = null;
		if (start < 0 || start + 2 >= lanes.Count)
		{
			return false;
		}
		for (int component = 0; component < 3; component++)
		{
			if (lanes[start + component] is not { } lane
				|| !TryDecomposeTransform(StripNormalization(lane, factory), matrix, component, vectorOnLeft, factory, out SgExpression[]? local, out bool translated, true)
				|| translated)
			{
				return false;
			}
			if (vector is null)
			{
				vector = local;
			}
			else if (!vector.SequenceEqual(local))
			{
				vector = null;
				return false;
			}
		}
		return vector is not null;
	}

	/// <summary>
	/// Whether <paramref name="lane"/> is one component of a direction transformed by <paramref name="matrix"/>: a normalized
	/// product with the matrix, without translation.
	/// </summary>
	public static bool IsTransformedDirection(SgExpression lane, string matrix, bool vectorOnLeft, SgExpressionFactory factory)
	{
		SgExpression direction = StripNormalization(lane, factory);
		for (int component = 0; component < 3; component++)
		{
			if (TryDecomposeTransform(direction, matrix, component, vectorOnLeft, factory, out _, out bool translated, true) && !translated)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether <paramref name="expression"/> is a time value and, if so, which Time node output it is.
	/// </summary>
	public static bool IsTimeGlobal(string name)
	{
		return TimeGlobals.Contains(name);
	}
}
