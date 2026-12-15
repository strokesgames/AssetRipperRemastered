using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Replaces the code Shader Graph generates for its inputs with the input leaves: the normalized view direction becomes a
/// <see cref="SgSource.ViewDirectionWorld"/> leaf, the per-pixel renormalization of the world normal and tangent is dropped, and
/// the screen position, scene depth and scene color become their input leaves (see <see cref="ScreenInputRecognizer"/>).
/// </summary>
/// <remarks>
/// <para>
/// URP computes the view direction with <c>GetWorldSpaceNormalizeViewDir</c>: <c>normalize(_WorldSpaceCameraPos - positionWS)</c>
/// for perspective cameras and the view matrix's forward row for orthographic ones, selected on <c>unity_OrthoParams.w</c>. The
/// selection reads camera globals no surface input stands for, so without this step a fresnel or rim term would not count as a
/// surface value.
/// </para>
/// <para>
/// Shader Graph's Normal Vector and Tangent Vector nodes are the interpolated vectors times <c>1 / length(v)</c>. The factory
/// flattens that scale into the products that use the components, so it is removed from any product that also has one
/// component of the same vector, which leaves the input leaf the node stands for.
/// </para>
/// </remarks>
internal static class GraphInputRecognizer
{
	/// <summary>
	/// Rewrites <paramref name="evaluation"/>'s outputs and discard conditions.
	/// </summary>
	public static void Apply(ProgramEvaluation evaluation, SgExpressionFactory factory)
	{
		Dictionary<SgExpression, SgExpression> cache = [];
		ScreenInputRecognizer screen = new(factory);
		foreach (SgExpression?[] lanes in evaluation.Outputs.Values)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				if (lanes[i] is { } lane)
				{
					lanes[i] = factory.Rewrite(lane, e => Match(e, factory, screen), cache);
				}
			}
		}
		for (int i = 0; i < evaluation.Discards.Count; i++)
		{
			if (evaluation.Discards[i] is { } condition)
			{
				evaluation.Discards[i] = factory.Rewrite(condition, e => Match(e, factory, screen), cache);
			}
		}
	}

	private static SgExpression? Match(SgExpression expression, SgExpressionFactory factory, ScreenInputRecognizer screen)
	{
		if (screen.Match(expression) is { } screenInput)
		{
			return screenInput;
		}
		if (expression.Op == SgOp.Multiply && TryDropRenormalization(expression, factory, screen) is { } renormalized)
		{
			return renormalized;
		}
		if (expression.Op == SgOp.Select && IsOrthographicTest(expression.Children[0]))
		{
			for (int branch = 1; branch <= 2; branch++)
			{
				SgExpression forward = expression.Children[3 - branch];
				if (forward.Op == SgOp.Source && forward.Source.Kind == SgSourceKind.Global && forward.Source.Name == "unity_MatrixV"
					&& forward.Source.Component / 4 == 2 && forward.Source.Component % 4 < 3)
				{
					int component = forward.Source.Component % 4;
					if (IsNormalizedViewVector(expression.Children[branch], component, factory))
					{
						return ViewDirection(factory, component);
					}
				}
			}
			return null;
		}
		for (int component = 0; component < 3; component++)
		{
			if (IsNormalizedViewVector(expression, component, factory))
			{
				return ViewDirection(factory, component);
			}
		}
		return null;
	}

	/// <summary>
	/// Removes <c>rsqrt(dot(v, v))</c> from a product that has exactly one component of <c>v</c>, for the world normal and tangent.
	/// </summary>
	private static SgExpression? TryDropRenormalization(SgExpression product, SgExpressionFactory factory, ScreenInputRecognizer screen)
	{
		foreach (SgExpression factor in product.Children)
		{
			if (factor.Op != SgOp.ReciprocalSquareRoot || GetNormalizedInput(factor.Children[0], factory) is not { } input)
			{
				continue;
			}
			int components = product.Children.Count(c => c.Op == SgOp.Source && c.Source.Kind == SgSourceKind.Semantic && c.Source.Name == input);
			if (components == 1)
			{
				List<SgExpression> rest = [.. product.Children];
				rest.Remove(factor);
				return factory.Rewrite(factory.Multiply(rest), e => Match(e, factory, screen));
			}
		}
		return null;
	}

	/// <summary>
	/// The input whose squared length <paramref name="sum"/> is, for the world normal and tangent, or null.
	/// </summary>
	private static string? GetNormalizedInput(SgExpression sum, SgExpressionFactory factory)
	{
		foreach (string name in (ReadOnlySpan<string>)[SgSource.NormalWorld, SgSource.TangentWorld])
		{
			SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Semantic, name, c)))];
			if (ReferenceEquals(sum, factory.Add(lanes.Select(l => factory.Multiply(l, l)))))
			{
				return name;
			}
		}
		return null;
	}

	private static SgExpression ViewDirection(SgExpressionFactory factory, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.ViewDirectionWorld, component));
	}

	private static bool IsOrthographicTest(SgExpression condition)
	{
		HashSet<SgSource> sources = SgExpressionQueries.Sources(condition);
		return condition.Op == SgOp.Compare && sources.Count == 1 && sources.All(s => s.Kind == SgSourceKind.Global && s.Name == "unity_OrthoParams" && s.Component == 3);
	}

	/// <summary>
	/// Whether <paramref name="lane"/> is component <paramref name="component"/> of <c>normalize(_WorldSpaceCameraPos - positionWS)</c>.
	/// </summary>
	private static bool IsNormalizedViewVector(SgExpression lane, int component, SgExpressionFactory factory)
	{
		if (lane.Op != SgOp.Multiply || !lane.Children.Any(c => c.Op == SgOp.ReciprocalSquareRoot))
		{
			return false;
		}
		SgExpression vector = SgExpressionQueries.StripNormalization(lane, factory);
		SgExpression expected = factory.Subtract(
			factory.Source(new SgSource(SgSourceKind.Global, "_WorldSpaceCameraPos", component)),
			factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, component)));
		if (!ReferenceEquals(vector, expected))
		{
			return false;
		}
		SgExpression rsqrt = lane.Children.First(c => c.Op == SgOp.ReciprocalSquareRoot);
		HashSet<SgSource> sources = SgExpressionQueries.Sources(rsqrt);
		return sources.All(s => (s.Kind == SgSourceKind.Global && s.Name == "_WorldSpaceCameraPos") || (s.Kind == SgSourceKind.Semantic && s.Name == SgSource.PositionWorld));
	}
}
