using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Recognizes the screen space inputs Shader Graph 16 and later computes in the fragment stage: the Screen Position node
/// (Default, Pixel and the z and w of Raw) and the Scene Depth and Scene Color nodes at the default screen position.
/// </summary>
/// <remarks>
/// <para>
/// Universal graphs build these inputs from the pixel position (<c>SV_Position</c>): the pixel position flipped so that y counts
/// from the bottom (<c>(_ProjectionParams.x &lt; 0) ? _ScaledScreenParams.y - y : y</c>, with <c>&gt;</c> on OpenGL), the
/// normalized position <c>pixel / _ScaledScreenParams.xy</c> with y turned into <c>1 - y</c>, and the Raw screen position from the
/// world position through <c>unity_MatrixVP</c>. The depth and color samples read <c>_CameraDepthTexture</c> and
/// <c>_CameraOpaqueTexture</c> at the normalized position, clamped half a texel from the edge and scaled by
/// <c>_RTHandleScale</c> (<c>ClampAndScaleUVForBilinear</c>), or unscaled in older pipelines.
/// </para>
/// <para>
/// Each shape is built with the same factory as the program's values, so a match is a reference comparison. Values that only
/// resemble these shapes stay what they are, which keeps them out of the graph rather than giving them a wrong node.
/// </para>
/// </remarks>
internal sealed class ScreenInputRecognizer
{
	private const string DepthTexture = "_CameraDepthTexture";
	private const string ColorTexture = "_CameraOpaqueTexture";
	private const string ClipMatrix = "unity_MatrixVP";

	private readonly SgExpressionFactory factory;
	private readonly Dictionary<SgExpression, SgExpression> replacements = [];
	private readonly SgExpression[] screen;
	private readonly SgExpression[] world;

	/// <summary>
	/// Builds the shapes with <paramref name="factory"/>.
	/// </summary>
	public ScreenInputRecognizer(SgExpressionFactory factory)
	{
		this.factory = factory;
		SgExpression pixelX = Semantic(SgSource.PixelPosition, 0);
		SgExpression pixelY = Semantic(SgSource.PixelPosition, 1);
		SgExpression widthPixels = Global("_ScaledScreenParams", 0);
		SgExpression heightPixels = Global("_ScaledScreenParams", 1);
		SgExpression projectionSign = Global("_ProjectionParams", 0);
		screen = [Semantic(SgSource.ScreenPosition, 0), Semantic(SgSource.ScreenPosition, 1)];
		world = [Semantic(SgSource.PositionWorld, 0), Semantic(SgSource.PositionWorld, 1), Semantic(SgSource.PositionWorld, 2)];

		replacements[pixelX] = Semantic(SgSource.ScreenPixel, 0);
		Add(factory.Divide(pixelX, widthPixels), screen[0]);
		Add(factory.Multiply(pixelX, factory.Unary(SgOp.Reciprocal, widthPixels)), screen[0]);
		// UNITY_UV_STARTS_AT_TOP flips when the projection sign is negative, OpenGL when it is positive.
		foreach (SgCompare relation in (ReadOnlySpan<SgCompare>)[SgCompare.Less, SgCompare.Greater])
		{
			SgExpression flipped = factory.Select(factory.Compare(relation, projectionSign, factory.Constant(0), false), factory.Subtract(heightPixels, pixelY), pixelY);
			Add(flipped, Semantic(SgSource.ScreenPixel, 1));
			Add(factory.Subtract(factory.Constant(1), factory.Divide(flipped, heightPixels)), screen[1]);
			Add(factory.Subtract(factory.Constant(1), factory.Multiply(flipped, factory.Unary(SgOp.Reciprocal, heightPixels))), screen[1]);
		}
	}

	/// <summary>
	/// The input <paramref name="expression"/> stands for, or null when it is none of them.
	/// </summary>
	public SgExpression? Match(SgExpression expression)
	{
		if (replacements.TryGetValue(expression, out SgExpression? known))
		{
			return known;
		}
		if (expression.Op == SgOp.Sample)
		{
			return MatchSceneSample(expression);
		}
		if (expression.Op == SgOp.Add)
		{
			// The Raw screen position's z and w are the clip space z and w of the world position.
			for (int row = 2; row < 4; row++)
			{
				if (SgExpressionQueries.TryDecomposeTransform(expression, ClipMatrix, row, false, factory, out SgExpression[]? vector, out bool translated)
					&& translated && vector.SequenceEqual(world))
				{
					return Semantic(SgSource.ScreenPositionRaw, row);
				}
			}
		}
		return null;
	}

	/// <summary>
	/// A sample of the camera depth or opaque texture at the default screen position.
	/// </summary>
	private SgExpression? MatchSceneSample(SgExpression sample)
	{
		SgTexture texture = sample.Texture!;
		bool depth = string.Equals(texture.Name, DepthTexture, StringComparison.Ordinal);
		bool color = string.Equals(texture.Name, ColorTexture, StringComparison.Ordinal);
		if ((!depth && !color) || texture.Dimension != 2 || texture.CoordinateCount != 2 || (depth && sample.Channel != 0) || (color && sample.Channel > 2))
		{
			return null;
		}
		bool levelOk = texture.Kind switch
		{
			SgSampleKind.Sample => true,
			SgSampleKind.Level => sample.Children[2].IsConstant(0),
			SgSampleKind.Bias => sample.Children[2] is { Op: SgOp.Source } bias && bias.Source.Kind == SgSourceKind.Global && bias.Source.Name == "_GlobalMipBias",
			_ => false,
		};
		if (!levelOk)
		{
			return null;
		}
		for (int component = 0; component < 2; component++)
		{
			SgExpression coordinate = Unscale(sample.Children[component], texture.Name, component);
			if (!ReferenceEquals(Match(coordinate), screen[component]))
			{
				return null;
			}
		}
		return depth ? Semantic(SgSource.SceneDepth, 0) : Semantic(SgSource.SceneColor, sample.Channel);
	}

	/// <summary>
	/// Removes <c>ClampAndScaleUVForBilinear</c>: <c>min(uv, 1 - 0.5 * texelSize) * _RTHandleScale</c>, either part optional.
	/// </summary>
	private SgExpression Unscale(SgExpression coordinate, string textureName, int component)
	{
		SgExpression scale = Global("_RTHandleScale", component);
		if (coordinate.Op == SgOp.Multiply && coordinate.Children.Length == 2 && coordinate.Children.Contains(scale))
		{
			coordinate = ReferenceEquals(coordinate.Children[0], scale) ? coordinate.Children[1] : coordinate.Children[0];
		}
		SgExpression limit = factory.Add(factory.Multiply(Global($"{textureName}_TexelSize", component), factory.Constant(-0.5f)), factory.Constant(1));
		if (coordinate.Op == SgOp.Minimum && coordinate.Children.Contains(limit))
		{
			coordinate = ReferenceEquals(coordinate.Children[0], limit) ? coordinate.Children[1] : coordinate.Children[0];
		}
		return coordinate;
	}

	private void Add(SgExpression shape, SgExpression input)
	{
		replacements.TryAdd(shape, input);
	}

	private SgExpression Semantic(string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Semantic, name, component));
	}

	private SgExpression Global(string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Global, name, component));
	}
}
