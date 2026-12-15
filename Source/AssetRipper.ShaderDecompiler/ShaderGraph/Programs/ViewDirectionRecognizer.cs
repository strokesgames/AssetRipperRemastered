using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Replaces the generated computation of the normalized world space view direction with a <see cref="SgSource.ViewDirectionWorld"/> leaf.
/// </summary>
/// <remarks>
/// URP computes it with <c>GetWorldSpaceNormalizeViewDir</c>: <c>normalize(_WorldSpaceCameraPos - positionWS)</c> for perspective
/// cameras and the view matrix's forward row for orthographic ones, selected on <c>unity_OrthoParams.w</c>. The selection reads
/// camera globals no surface input stands for, so without this step a fresnel or rim term would not count as a surface value.
/// </remarks>
internal static class ViewDirectionRecognizer
{
	/// <summary>
	/// Rewrites <paramref name="evaluation"/>'s outputs and discard conditions.
	/// </summary>
	public static void Apply(ProgramEvaluation evaluation, SgExpressionFactory factory)
	{
		Dictionary<SgExpression, SgExpression> cache = [];
		foreach (SgExpression?[] lanes in evaluation.Outputs.Values)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				if (lanes[i] is { } lane)
				{
					lanes[i] = factory.Rewrite(lane, e => Match(e, factory), cache);
				}
			}
		}
		for (int i = 0; i < evaluation.Discards.Count; i++)
		{
			if (evaluation.Discards[i] is { } condition)
			{
				evaluation.Discards[i] = factory.Rewrite(condition, e => Match(e, factory), cache);
			}
		}
	}

	private static SgExpression? Match(SgExpression expression, SgExpressionFactory factory)
	{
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
