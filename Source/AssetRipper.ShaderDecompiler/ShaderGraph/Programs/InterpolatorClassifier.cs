using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// Recognizes what a vertex program writes into an interpolator lane, so that the fragment program's inputs become Shader Graph
/// inputs (UV0, world position, world normal and so on).
/// </summary>
/// <remarks>
/// Shader Graph packs its varyings into anonymous <c>INTERPn</c> semantics in an order that depends on the graph, so the
/// semantics say nothing; the vertex computation does. A lane is recognized only when its whole expression has the expected
/// shape: a plain attribute copy, an object-to-world position transform, or a normalized normal or tangent transform.
/// Everything else (shadow coordinates, fog factors, lighting) stays an <see cref="SgSourceKind.Interpolator"/> leaf.
/// </remarks>
internal static class InterpolatorClassifier
{
	/// <summary>
	/// The object-to-world matrix member.
	/// </summary>
	public const string ObjectToWorld = "unity_ObjectToWorld";

	/// <summary>
	/// The world-to-object matrix member.
	/// </summary>
	public const string WorldToObject = "unity_WorldToObject";

	/// <summary>
	/// The name prefix of an interpolator that carries the ambient light (spherical harmonics) the vertex program evaluated.
	/// </summary>
	public const string VertexAmbientPrefix = "VertexSH:";

	/// <summary>
	/// Classifies lane <paramref name="component"/> of an interpolator whose vertex value is <paramref name="value"/>.
	/// </summary>
	/// <param name="value">The vertex program's value for the lane, or null when it does not write it.</param>
	/// <param name="component">The component of the lane within its signature element.</param>
	/// <param name="semantic">The semantic of the element, used to name an unrecognized lane.</param>
	/// <param name="factory">The factory.</param>
	/// <param name="cameraRelative">Whether world positions are relative to the camera, as in HDRP, whose world space position
	/// node and interpolator are the object-to-world transform minus the camera position.</param>
	public static SgExpression Classify(SgExpression? value, int component, string semantic, SgExpressionFactory factory, bool cameraRelative = false)
	{
		if (value is null)
		{
			return factory.Unknown($"{semantic} is not written by the vertex program");
		}
		if (value.Op == SgOp.Source && value.Source.Kind == SgSourceKind.Attribute)
		{
			return factory.Source(FromAttribute(value.Source));
		}
		if (value.Op == SgOp.Source && value.Source.Kind == SgSourceKind.Semantic)
		{
			return value;
		}

		HashSet<SgSource> sources = SgExpressionQueries.Sources(value);
		bool clipSpace = sources.Any(s => s.Kind == SgSourceKind.Global && (s.Name.StartsWith("unity_Matrix", StringComparison.Ordinal) || s.Name.StartsWith("glstate_", StringComparison.Ordinal)));
		if (!clipSpace && component < 3)
		{
			bool readsPosition = sources.Any(s => s.Kind == SgSourceKind.Attribute && s.Name == "POSITION");
			if (readsPosition
				&& SgExpressionQueries.TryDecomposeTransform(value, ObjectToWorld, component, false, factory, out _, out bool translated) && translated)
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, component));
			}
			if (cameraRelative && readsPosition && CameraRelativePositions.TryRemoveCamera(value, component, factory) is { } absolute
				&& SgExpressionQueries.TryDecomposeTransform(absolute, ObjectToWorld, component, false, factory, out _, out bool relativeTranslated) && relativeTranslated)
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, component));
			}
			SgExpression direction = SgExpressionQueries.StripNormalization(value, factory);
			if (!readsPosition && sources.Any(s => s.Kind == SgSourceKind.Attribute && s.Name == "NORMAL")
				&& SgExpressionQueries.TryDecomposeTransform(direction, WorldToObject, component, true, factory, out _, out bool normalTranslated) && !normalTranslated)
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, component));
			}
			if (!readsPosition && sources.Any(s => s.Kind == SgSourceKind.Attribute && s.Name == "TANGENT")
				&& SgExpressionQueries.TryDecomposeTransform(direction, ObjectToWorld, component, false, factory, out _, out bool tangentTranslated) && !tangentTranslated)
			{
				return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.TangentWorld, component));
			}
		}
		if (sources.Any(s => s.Kind == SgSourceKind.Global && s.Name.StartsWith("unity_SH", StringComparison.Ordinal)))
		{
			// Ambient light the vertex program evaluates (EVALUATE_SH_VERTEX); it stays an interpolator, but the name says what it holds.
			return factory.Source(new SgSource(SgSourceKind.Interpolator, VertexAmbientPrefix + semantic, component));
		}
		return factory.Source(new SgSource(SgSourceKind.Interpolator, semantic, component));
	}

	/// <summary>
	/// The Shader Graph input a copied vertex attribute lane stands for.
	/// </summary>
	public static SgSource FromAttribute(SgSource attribute)
	{
		string name = attribute.Name;
		if (name.StartsWith("TEXCOORD", StringComparison.Ordinal))
		{
			string index = name.Length > "TEXCOORD".Length ? name["TEXCOORD".Length..] : "0";
			return new SgSource(SgSourceKind.Semantic, $"UV{index}", attribute.Component);
		}
		return name switch
		{
			"COLOR" or "COLOR0" => new SgSource(SgSourceKind.Semantic, SgSource.VertexColor, attribute.Component),
			"TANGENT" when attribute.Component == 3 => new SgSource(SgSourceKind.Semantic, SgSource.TangentSign, 0),
			"TANGENT" => new SgSource(SgSourceKind.Semantic, SgSource.TangentObject, attribute.Component),
			"NORMAL" => new SgSource(SgSourceKind.Semantic, SgSource.NormalObject, attribute.Component),
			"POSITION" => new SgSource(SgSourceKind.Semantic, SgSource.PositionObject, attribute.Component),
			_ => new SgSource(SgSourceKind.Interpolator, name, attribute.Component),
		};
	}

	/// <summary>
	/// The attribute name of a vertex input semantic: the semantic name with its index for texture coordinates and colors.
	/// </summary>
	public static string GetAttributeName(string semanticName, int semanticIndex)
	{
		string upper = semanticName.ToUpperInvariant();
		return upper switch
		{
			"TEXCOORD" => $"TEXCOORD{semanticIndex.ToString(CultureInfo.InvariantCulture)}",
			"COLOR" when semanticIndex > 0 => $"COLOR{semanticIndex.ToString(CultureInfo.InvariantCulture)}",
			_ => upper,
		};
	}
}
