using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;

/// <summary>
/// Recovers the blocks of a High Definition Lit or Unlit graph from its passes.
/// </summary>
/// <remarks>
/// <para>
/// Lit graphs are read from the GBuffer pass, which HDRP's <c>EncodeIntoGBuffer</c> fills with the surface: GBuffer0 holds the
/// diffuse color <c>baseColor * (1 - metallic)</c>, GBuffer1 the encoded normal and the perceptual roughness
/// <c>1 - smoothness</c>, GBuffer2 the fresnel color <c>lerp(0.04, baseColor, metallic)</c> through <c>FastLinearToSRGB</c> and the
/// material feature id, and GBuffer3 the baked diffuse lighting times the ambient occlusion plus the emission, pre-exposed. The base
/// color and metallic are solved from GBuffer0 and GBuffer2, the normal is found where the lighting evaluates the ambient probe
/// with it, and the emission is the part of GBuffer3 that reads no lighting.
/// </para>
/// <para>
/// Unlit graphs are read from the ForwardOnly pass, which writes <c>baseColor * _DeExposureMultiplier + emission * exposure</c>.
/// The vertex blocks and the alpha clip are read like Universal graphs (see <see cref="SurfaceExtractor.ExtractGeometry"/>).
/// </para>
/// </remarks>
/// <param name="factory">The expression factory the passes were evaluated with.</param>
/// <param name="shared">The Universal extractor, for the vertex blocks, the alpha clip and its notion of a surface value.</param>
/// <param name="settings">The target settings.</param>
internal sealed class HighDefinitionSurfaceExtractor(SgExpressionFactory factory, SurfaceExtractor shared, GraphTargetSettings settings)
{
	/// <summary>
	/// HDRP's <c>DEFAULT_SPECULAR_VALUE</c>: the fresnel color of a dielectric.
	/// </summary>
	private const float DielectricFresnel = 0.04f;

	private const float Tolerance = 2e-3f;

	/// <summary>
	/// The material type HDRP encoded in GBuffer2's alpha, or -1 when it could not be read: 0 standard, 1 subsurface scattering,
	/// 2 transmission, 3 transmission with subsurface scattering, 4 anisotropy, 5 iridescence.
	/// </summary>
	public int MaterialFeature { get; private set; } = -1;

	/// <summary>
	/// The blocks a High Definition sub-target shows by default.
	/// </summary>
	public static IEnumerable<SurfaceBlockKind> GetBlocks(GraphTargetKind kind)
	{
		yield return SurfaceBlockKind.VertexPosition;
		yield return SurfaceBlockKind.VertexNormal;
		yield return SurfaceBlockKind.VertexTangent;
		yield return SurfaceBlockKind.BaseColor;
		if (kind == GraphTargetKind.HighDefinitionLit)
		{
			yield return SurfaceBlockKind.NormalTS;
			yield return SurfaceBlockKind.BentNormal;
			yield return SurfaceBlockKind.Metallic;
			yield return SurfaceBlockKind.Smoothness;
			yield return SurfaceBlockKind.Occlusion;
		}
		yield return SurfaceBlockKind.Emission;
		yield return SurfaceBlockKind.Alpha;
		yield return SurfaceBlockKind.AlphaClipThreshold;
	}

	/// <summary>
	/// Recovers the blocks of <paramref name="kind"/> from <paramref name="passes"/>.
	/// </summary>
	public Dictionary<SurfaceBlockKind, SurfaceBlock> Extract(GraphTargetKind kind, HighDefinitionPasses passes)
	{
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		foreach (SurfaceBlockKind block in GetBlocks(kind))
		{
			blocks[block] = new SurfaceBlock(block);
		}

		GraphPassSet geometry = new();
		geometry.DepthOnly = passes.Depth;
		geometry.Forward = passes.Surface;
		geometry.ShadowCaster = passes.ShadowCaster;
		shared.ExtractGeometry(geometry, blocks);
		if (blocks[SurfaceBlockKind.AlphaClipThreshold].Status == SurfaceBlockStatus.Recovered)
		{
			settings.HighDefinition!.AlphaTest = true;
		}
		else if (settings.HighDefinition!.AlphaTest)
		{
			foreach (SurfaceBlockKind clipBlock in (ReadOnlySpan<SurfaceBlockKind>)[SurfaceBlockKind.Alpha, SurfaceBlockKind.AlphaClipThreshold])
			{
				if (blocks[clipBlock].Notes.Count == 0)
				{
					blocks[clipBlock].Notes.Add("Alpha clipping is on, but no loaded depth, shadow or GBuffer variant discards, so the value could not be read.");
				}
			}
		}

		if (kind == GraphTargetKind.HighDefinitionLit)
		{
			ExtractGBuffer(passes.Surface, blocks);
			blocks[SurfaceBlockKind.BentNormal].SetDefault(string.Empty, "HDRP uses the bent normal only for specular occlusion from ambient occlusion and bent normal, which the passes do not show; the block keeps its default.");
			if (settings.SurfaceType == 1)
			{
				ExtractTransparentAlpha(passes.Forward, blocks[SurfaceBlockKind.Alpha], "Forward");
			}
		}
		else
		{
			ExtractUnlit(passes.Surface, blocks);
		}

		SurfaceExtractor.RemoveClamp(blocks);
		if (!settings.HighDefinition!.AlphaTest)
		{
			blocks.Remove(SurfaceBlockKind.AlphaClipThreshold);
		}
		if (settings.SurfaceType == 0 && !settings.HighDefinition.AlphaTest && blocks.TryGetValue(SurfaceBlockKind.Alpha, out SurfaceBlock? alpha)
			&& alpha.Status != SurfaceBlockStatus.Recovered)
		{
			alpha.SetDefault(string.Empty, "An opaque surface without alpha clipping does not use its alpha; the block keeps its default.");
		}
		return blocks;
	}

	private void ExtractGBuffer(GraphPassProgram? pass, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		SgExpression?[]?[] targets = [.. Enumerable.Range(0, 4).Select(i => pass?.Fragment?.GetOutput("SV_Target", i))];
		if (pass is null || targets.Any(t => t is null || t.Length < 4 || t.Take(3).Any(l => l is null)))
		{
			foreach (SurfaceBlockKind kind in (ReadOnlySpan<SurfaceBlockKind>)[SurfaceBlockKind.BaseColor, SurfaceBlockKind.NormalTS, SurfaceBlockKind.Metallic, SurfaceBlockKind.Smoothness, SurfaceBlockKind.Emission, SurfaceBlockKind.Occlusion])
			{
				blocks[kind].Notes.Add("No GBuffer pass with four readable render targets was found.");
			}
			return;
		}
		SgExpression[] diffuse = [.. targets[0]!.Take(3).Select(l => l!)];
		SgExpression[] encodedFresnel = [.. targets[2]!.Take(3).Select(l => l!)];
		if (targets[2]![3] is { Op: SgOp.Constant } feature)
		{
			// PackFloatInt8bit(coatMask, materialFeatureId, 8): the id in the top three bits of the 8-bit channel.
			MaterialFeature = (int)MathF.Floor(feature.Value * 255 / 32 + 1e-3f);
		}
		if (MaterialFeature is >= 1 and <= 3)
		{
			// Subsurface scattering and transmission store the diffuse color, which is the base color, and no fresnel color.
			shared.SetSurfaceValue(blocks[SurfaceBlockKind.BaseColor], diffuse, "GBuffer pass diffuse color (subsurface scattering or transmission)");
			blocks[SurfaceBlockKind.Metallic].SetDefault(string.Empty, "Subsurface scattering and transmission materials have no metallic; the block keeps its default.");
		}
		else
		{
			ExtractBaseColorAndMetallic(diffuse, encodedFresnel, blocks[SurfaceBlockKind.BaseColor], blocks[SurfaceBlockKind.Metallic]);
		}

		ExtractSmoothness(targets[1]![3], blocks[SurfaceBlockKind.Smoothness]);

		SgExpression[] lighting = [.. targets[3]!.Take(3).Select(l => l!)];
		lighting = StripAmbientOcclusionTag(lighting);
		ExtractNormal([.. lighting, .. targets[1]!.Take(3).OfType<SgExpression>()], lighting, blocks[SurfaceBlockKind.NormalTS]);
		SgExpression[]? unexposed = lighting.Select(StripExposure).ToArray() is { } stripped && stripped.All(l => l is not null) ? [.. stripped.Select(l => l!)] : null;
		if (unexposed is null)
		{
			blocks[SurfaceBlockKind.Emission].Notes.Add("GBuffer3 is not multiplied by HDRP's exposure, so its emission cannot be told apart.");
			blocks[SurfaceBlockKind.Occlusion].Notes.Add("GBuffer3 is not multiplied by HDRP's exposure, so its ambient occlusion cannot be told apart.");
			return;
		}
		ExtractEmission(unexposed, blocks[SurfaceBlockKind.Emission], "GBuffer3 terms without lighting");
		ExtractOcclusion(unexposed, diffuse, targets[0]![3], blocks[SurfaceBlockKind.Occlusion]);
	}

	/// <summary>
	/// Solves the base color and metallic from the diffuse color <c>baseColor * (1 - metallic)</c> and the fresnel color
	/// <c>0.04 + metallic * (baseColor - 0.04)</c>.
	/// </summary>
	private void ExtractBaseColorAndMetallic(SgExpression[] diffuse, SgExpression[] encodedFresnel, SurfaceBlock baseColor, SurfaceBlock metallic)
	{
		SgExpression?[] fresnel = [.. encodedFresnel.Select(DecodeFastSrgb)];
		if (fresnel.Any(f => f is null))
		{
			baseColor.Notes.Add("GBuffer2 is not FastLinearToSRGB of a fresnel color.");
			metallic.Notes.Add("GBuffer2 is not FastLinearToSRGB of a fresnel color.");
			return;
		}
		if (fresnel.All(f => f!.Op == SgOp.Constant))
		{
			if (diffuse.Any(d => d.Op != SgOp.Constant))
			{
				// A fresnel color that does not follow a varying base color has a metallic of 0, so it is HDRP's dielectric 0.04.
				if (fresnel.All(f => MathF.Abs(f!.Value - DielectricFresnel) < Tolerance))
				{
					shared.SetSurfaceValue(baseColor, diffuse, "GBuffer pass diffuse color");
					metallic.SetDefault("GBuffer pass fresnel color", "The fresnel color is the dielectric 0.04, so metallic is 0, the block's default.");
				}
				else
				{
					metallic.Notes.Add("The fresnel color is constant but not the dielectric 0.04 although the base color varies (a specular color workflow?).");
					baseColor.Notes.Add("The diffuse color could not be separated from the metallic.");
				}
				return;
			}
			SolveConstant(diffuse, fresnel!, baseColor, metallic);
			return;
		}
		if (diffuse.All(d => d.IsConstant(0)))
		{
			shared.SetSurfaceValue(baseColor, [.. fresnel.Select(f => f!)], "GBuffer pass fresnel color");
			metallic.SetRecovered([factory.Constant(1)], "GBuffer pass diffuse color");
			metallic.Notes.Add("The diffuse color is black, so metallic is 1 and the fresnel color is the base color.");
			return;
		}

		// fresnel = 0.04 + metallic * (baseColor - 0.04), diffuse = baseColor * (1 - metallic).
		SgExpression[] bases = new SgExpression[3];
		SgExpression? metal = null;
		for (int lane = 0; lane < 3; lane++)
		{
			if (!TrySplitFresnel(fresnel[lane]!, out SgExpression? laneBase, out SgExpression? laneMetal)
				|| (metal is not null && !ReferenceEquals(metal, laneMetal))
				|| !SgNumericEvaluator.AreEquivalent(diffuse[lane], factory.Multiply(laneBase, factory.Subtract(factory.Constant(1), laneMetal))))
			{
				baseColor.Notes.Add("The diffuse and fresnel colors of the GBuffer pass are not baseColor * (1 - metallic) and lerp(0.04, baseColor, metallic) of one base color and metallic.");
				metallic.Notes.Add("The fresnel color of the GBuffer pass could not be split into the base color and metallic.");
				return;
			}
			bases[lane] = laneBase;
			metal = laneMetal;
		}
		shared.SetSurfaceValue(baseColor, bases, "GBuffer pass fresnel and diffuse colors");
		shared.SetSurfaceValue(metallic, [metal!], "GBuffer pass fresnel and diffuse colors");
	}

	/// <summary>
	/// Splits <c>0.04 + metallic * (baseColor - 0.04)</c>.
	/// </summary>
	private bool TrySplitFresnel(SgExpression fresnel, [NotNullWhen(true)] out SgExpression? baseColor, [NotNullWhen(true)] out SgExpression? metallic)
	{
		baseColor = null;
		metallic = null;
		if (fresnel.Op != SgOp.Add || fresnel.Children.Length != 2 || fresnel.Children.FirstOrDefault(c => c.Op == SgOp.Constant) is not { } offset
			|| MathF.Abs(offset.Value - DielectricFresnel) > Tolerance || fresnel.Children.FirstOrDefault(c => c.Op == SgOp.Multiply) is not { } product)
		{
			return false;
		}
		foreach (SgExpression factor in product.Children)
		{
			if (factor.Op != SgOp.Add || factor.Children.FirstOrDefault(c => c.Op == SgOp.Constant && MathF.Abs(c.Value + DielectricFresnel) < Tolerance) is not { } shift)
			{
				continue;
			}
			baseColor = factory.Add(factor.Children.Where(c => !ReferenceEquals(c, shift)));
			List<SgExpression> rest = [.. product.Children];
			rest.Remove(factor);
			metallic = factory.Multiply(rest);
			return true;
		}
		return false;
	}

	/// <summary>
	/// Solves a constant base color and metallic from constant diffuse and fresnel colors: with <c>d = b (1 - m)</c> and
	/// <c>f = 0.04 (1 - m) + b m</c>, <c>0.04 m^2 + (d + f - 0.08) m + 0.04 - f = 0</c> in every lane.
	/// </summary>
	private void SolveConstant(SgExpression[] diffuse, SgExpression[] fresnel, SurfaceBlock baseColor, SurfaceBlock metallic)
	{
		double? solved = null;
		for (int lane = 0; lane < 3; lane++)
		{
			double d = diffuse[lane].Value;
			double f = fresnel[lane].Value;
			double a = DielectricFresnel;
			double b = d + f - 2 * DielectricFresnel;
			double c = DielectricFresnel - f;
			double discriminant = b * b - 4 * a * c;
			if (discriminant < 0)
			{
				solved = null;
				break;
			}
			double root = (-b + Math.Sqrt(discriminant)) / (2 * a);
			if (root < -Tolerance || root > 1 + Tolerance || (solved is { } previous && Math.Abs(previous - root) > 1e-2))
			{
				solved = null;
				break;
			}
			solved = Math.Clamp(root, 0, 1);
		}
		if (solved is not { } m || m > 1 - 1e-3)
		{
			metallic.Notes.Add("The constant diffuse and fresnel colors are not those of one base color and metallic.");
			baseColor.Notes.Add("The constant diffuse and fresnel colors are not those of one base color and metallic.");
			return;
		}
		float value = (float)Math.Round(m, 4);
		baseColor.SetRecovered([.. diffuse.Select(d => factory.Constant((float)Math.Round(d.Value / (1 - m), 4)))], "GBuffer pass diffuse and fresnel colors");
		if (value == 0)
		{
			metallic.SetDefault("GBuffer pass diffuse and fresnel colors", "Solved from the constant diffuse and fresnel colors: metallic is 0, the block's default.");
		}
		else
		{
			metallic.SetRecovered([factory.Constant(value)], "GBuffer pass diffuse and fresnel colors");
			metallic.Notes.Add("Solved from the constant diffuse and fresnel colors.");
		}
	}

	/// <summary>
	/// The color <c>FastLinearToSRGB</c> encoded: <c>saturate(1.055 * exp2(log2(abs(c)) / 2.4) - 0.055)</c>, or for a constant its
	/// inverse.
	/// </summary>
	private SgExpression? DecodeFastSrgb(SgExpression encoded)
	{
		if (encoded.Op == SgOp.Constant)
		{
			double c = encoded.Value;
			return factory.Constant((float)Math.Round(Math.Pow((c + 0.055) / 1.055, 2.4), 5));
		}
		if (encoded.Op != SgOp.Saturate || encoded.Children[0] is not { Op: SgOp.Add } sum || sum.Children.Length != 2
			|| !sum.Children.Any(c => c.Op == SgOp.Constant && MathF.Abs(c.Value + 0.055f) < 1e-4f)
			|| sum.Children.FirstOrDefault(c => c.Op == SgOp.Multiply) is not { } scaled || scaled.Children.Length != 2
			|| !scaled.Children.Any(c => c.Op == SgOp.Constant && MathF.Abs(c.Value - 1.055f) < 1e-4f)
			|| scaled.Children.FirstOrDefault(c => c.Op == SgOp.Exponent2) is not { } power
			|| power.Children[0] is not { Op: SgOp.Multiply } exponent || exponent.Children.Length != 2
			|| !exponent.Children.Any(c => c.Op == SgOp.Constant && MathF.Abs(c.Value - 1 / 2.4f) < 1e-4f)
			|| exponent.Children.FirstOrDefault(c => c.Op == SgOp.Logarithm2) is not { } logarithm)
		{
			return null;
		}
		SgExpression argument = logarithm.Children[0];
		if (argument.Op == SgOp.Maximum && argument.Children.FirstOrDefault(c => c.Op == SgOp.Absolute) is { } bounded)
		{
			argument = bounded;
		}
		// The fresnel color is never negative, so its absolute value is the color.
		return argument.Op == SgOp.Absolute ? argument.Children[0] : null;
	}

	private void ExtractSmoothness(SgExpression? roughness, SurfaceBlock block)
	{
		if (roughness is null)
		{
			block.Notes.Add("GBuffer1 has no readable alpha, where HDRP writes the perceptual roughness.");
			return;
		}
		SgExpression smoothness = roughness.Op == SgOp.Constant
			? factory.Constant((float)Math.Round(1 - roughness.Value, 4))
			: roughness.Op == SgOp.Add && roughness.Children.Length == 2 && roughness.Children.Any(c => c.IsConstant(1)) && roughness.Children.FirstOrDefault(c => c.Op == SgOp.Negate) is { } negated
				? negated.Children[0]
				: factory.Subtract(factory.Constant(1), roughness);
		shared.SetSurfaceValue(block, [smoothness], "GBuffer pass perceptual roughness (1 - smoothness)");
	}

	private void ExtractNormal(SgExpression[] roots, SgExpression[] lighting, SurfaceBlock block)
	{
		if (shared.FindTangentNormal(roots) is { } normal)
		{
			if (normal[0].IsConstant(0) && normal[1].IsConstant(0) && normal[2].IsConstant(1))
			{
				block.SetDefault("GBuffer pass", "The normal is the interpolated vertex normal.");
			}
			else
			{
				shared.SetSurfaceValue(block, normal, "GBuffer pass tangent frame");
				settings.NormalDropOffSpace = 0;
			}
			return;
		}
		HashSet<SgSource> sources = [.. lighting.SelectMany(SgExpressionQueries.Sources)];
		bool readsNormal = sources.Any(s => s.Kind == SgSourceKind.Semantic && s.Name == SgSource.NormalWorld);
		bool readsTangent = sources.Any(s => s.Kind == SgSourceKind.Semantic && s.Name is SgSource.TangentWorld or SgSource.TangentSign);
		if (readsNormal && !readsTangent)
		{
			block.SetDefault("GBuffer pass", "The ambient lighting is evaluated with the interpolated vertex normal, so the graph's normal is unconnected.");
			return;
		}
		block.Notes.Add("No tangent frame product was found where the GBuffer pass evaluates the ambient lighting.");
	}

	/// <summary>
	/// HDRP writes the ambient occlusion with a tag into GBuffer3 when the lighting and emission are both 0; the value without
	/// that selection is the lighting and emission.
	/// </summary>
	private static SgExpression[] StripAmbientOcclusionTag(SgExpression[] lanes)
	{
		if (lanes.All(l => l.Op == SgOp.Select) && lanes.Select(l => l.Children[0]).Distinct().Count() == 1)
		{
			SgExpression[] values = [.. lanes.Select(l => l.Children[2])];
			HashSet<SgExpression> tested = [.. SgExpressionQueries.Nodes([lanes[0].Children[0]]).Where(n => n.Op == SgOp.Compare && n.Relation == SgCompare.Equal && n.Children[1].IsConstant(0)).Select(n => n.Children[0])];
			if (values.All(tested.Contains))
			{
				return values;
			}
		}
		return lanes;
	}

	/// <summary>
	/// <paramref name="lane"/> without HDRP's pre-exposure (<c>_ExposureTexture</c> times <c>_ProbeExposureScale</c>), or null when
	/// it is not multiplied by it.
	/// </summary>
	private SgExpression? StripExposure(SgExpression lane)
	{
		if (lane.IsConstant(0))
		{
			return lane;
		}
		if (lane.Op == SgOp.Add)
		{
			SgExpression?[] terms = [.. lane.Children.Select(StripExposure)];
			return terms.All(t => t is not null) ? factory.Add(terms.Select(t => t!)) : null;
		}
		if (lane.Op != SgOp.Multiply)
		{
			return null;
		}
		List<SgExpression> factors = [.. lane.Children];
		int texture = factors.FindIndex(f => f.Op == SgOp.Source && f.Source.Kind == SgSourceKind.Global && f.Source.Name == "_ExposureTexture" && f.Source.Component == 0);
		if (texture < 0)
		{
			return null;
		}
		factors.RemoveAt(texture);
		factors.RemoveAll(f => f.Op == SgOp.Source && f.Source.Kind == SgSourceKind.Global && f.Source.Name == "_ProbeExposureScale");
		return factory.Multiply(factors);
	}

	private void ExtractEmission(SgExpression[] lanes, SurfaceBlock block, string origin)
	{
		SgExpression[] emission = new SgExpression[3];
		bool any = false;
		for (int lane = 0; lane < 3; lane++)
		{
			List<SgExpression> terms = [.. SgExpressionQueries.Terms(lanes[lane]).Where(shared.IsSurfaceValue)];
			any |= terms.Any(t => !t.IsConstant(0));
			emission[lane] = factory.Add(terms);
		}
		if (!any)
		{
			block.SetDefault(origin, "No term reads only surface inputs, so there is no emission.");
			return;
		}
		block.SetRecovered(emission, origin);
	}

	/// <summary>
	/// Reads the ambient occlusion from the term of GBuffer3 that evaluates the ambient probe (<c>unity_SH*</c>): HDRP multiplies
	/// the baked diffuse lighting by it, so it is the factor the three channels' terms share that reads only surface inputs.
	/// </summary>
	/// <remarks>
	/// The channels' terms also hold their own diffuse color, which differs per channel, so only the shared factors count, and
	/// the factors the diffuse color of GBuffer0 has itself (such as <c>1 - metallic</c>) belong to the diffuse color. A shared
	/// constant factor is a constant occlusion; with no shared factor the occlusion is 1.
	/// </remarks>
	private void ExtractOcclusion(SgExpression[] lanes, SgExpression[] diffuse, SgExpression? specularOcclusion, SurfaceBlock block)
	{
		List<SgExpression>? commonFactors = null;
		bool containsDiffuse = true;
		for (int lane = 0; lane < 3; lane++)
		{
			SgExpression[] ambient = [.. SgExpressionQueries.Terms(lanes[lane]).Where(t => SgExpressionQueries.Sources(t).Any(s => s.Kind == SgSourceKind.Global && s.Name.StartsWith("unity_SH", StringComparison.Ordinal)))];
			if (ambient.Length != 1)
			{
				block.Notes.Add("GBuffer3 has no single ambient probe term to read the ambient occlusion from.");
				return;
			}
			List<SgExpression> factors = ambient[0].Op == SgOp.Multiply ? [.. ambient[0].Children] : [ambient[0]];
			List<SgExpression> diffuseFactors = diffuse[lane].Op == SgOp.Multiply ? [.. diffuse[lane].Children] : [diffuse[lane]];
			// When the term multiplies the diffuse color itself, its factors (such as 1 - metallic) belong to the diffuse color.
			if (diffuseFactors.Where(f => f.Op != SgOp.Constant).All(factors.Contains))
			{
				foreach (SgExpression factor in diffuseFactors.Where(f => f.Op != SgOp.Constant))
				{
					factors.Remove(factor);
				}
				float diffuseConstant = diffuseFactors.Where(f => f.Op == SgOp.Constant).Aggregate(1f, (product, f) => product * f.Value);
				if (diffuseConstant != 1 && factors.FindIndex(f => f.Op == SgOp.Constant) is int index and >= 0)
				{
					factors[index] = factory.Constant(factors[index].Value / diffuseConstant);
				}
			}
			else
			{
				containsDiffuse = false;
			}
			if (commonFactors is null)
			{
				commonFactors = factors;
			}
			else
			{
				List<SgExpression> common = [];
				foreach (SgExpression factor in factors)
				{
					if (commonFactors.Remove(factor))
					{
						common.Add(factor);
					}
				}
				commonFactors = common;
			}
		}
		SgExpression[] surface = [.. commonFactors!.Where(f => f.Op != SgOp.Constant && shared.IsSurfaceValue(f))];
		float constant = commonFactors!.Where(f => f.Op == SgOp.Constant).Aggregate(1f, (product, f) => product * f.Value);
		if (surface.Length > 0)
		{
			shared.SetSurfaceValue(block, [factory.Multiply([.. surface, factory.Constant(constant)])], "GBuffer3 ambient probe term");
			if (specularOcclusion is { } so && so.IsConstant(1))
			{
				block.Notes.Add("The specular occlusion in GBuffer0 is 1, so HDRP does not compute it from this occlusion (Specular Occlusion Mode Off, or a value that is not connected).");
			}
			return;
		}
		if (!containsDiffuse && constant != 1)
		{
			block.Notes.Add($"The ambient probe term has the constant factor {constant.ToString(CultureInfo.InvariantCulture)}, which may belong to the diffuse color, so the occlusion cannot be told apart.");
			return;
		}
		if (constant <= 0 || constant > 1 + Tolerance)
		{
			block.Notes.Add($"The ambient probe term has the constant factor {constant.ToString(CultureInfo.InvariantCulture)}, which is not an occlusion.");
			return;
		}
		if (MathF.Abs(constant - 1) < Tolerance)
		{
			block.SetDefault("GBuffer3 ambient probe term", "The baked diffuse lighting has no occlusion factor, so the occlusion is 1, the block's default.");
			return;
		}
		block.SetRecovered([factory.Constant((float)Math.Round(constant, 4))], "GBuffer3 ambient probe term");
		block.Notes.Add("Solved from the constant factor of the baked diffuse lighting.");
	}

	private void ExtractTransparentAlpha(GraphPassProgram? forward, SurfaceBlock block, string passName)
	{
		SgExpression?[]? output = forward?.Fragment?.GetOutput("SV_Target", 0);
		if (output is not { Length: >= 4 } || output[3] is not { } alpha)
		{
			block.Notes.Add($"The {passName} pass has no readable alpha output.");
			return;
		}
		shared.SetSurfaceValue(block, [alpha], $"{forward!.Name} pass output alpha");
	}

	private void ExtractUnlit(GraphPassProgram? pass, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		SurfaceBlock baseColor = blocks[SurfaceBlockKind.BaseColor];
		SurfaceBlock emission = blocks[SurfaceBlockKind.Emission];
		SgExpression?[]? output = pass?.Fragment?.GetOutput("SV_Target", 0);
		if (pass is null || output is not { Length: >= 4 } || output.Take(4).Any(l => l is null))
		{
			baseColor.Notes.Add("The ForwardOnly pass has no readable color output.");
			emission.Notes.Add("The ForwardOnly pass has no readable color output.");
			return;
		}
		SgExpression alpha = output[3]!;
		SgExpression[] outputColor = [output[0]!, output[1]!, output[2]!];
		if (settings.SurfaceType == 1 && settings.HighDefinition!.BlendMode is 0 or 1)
		{
			// Alpha and additive blending multiply the color by the opacity in the shader (ApplyBlendMode).
			for (int lane = 0; lane < 3; lane++)
			{
				if (RemoveOpacity(outputColor[lane], alpha) is not { } color)
				{
					const string Note = "The ForwardOnly pass multiplies its color by the alpha for alpha or additive blending, but the color output is not a multiple of the alpha output, so the color cannot be separated from the opacity.";
					baseColor.Notes.Add(Note);
					emission.Notes.Add(Note);
					ExtractUnlitAlpha(pass, alpha, blocks);
					return;
				}
				outputColor[lane] = color;
			}
		}
		bool deExposed = outputColor.Any(l => SgExpressionQueries.Reads(l, SgSourceKind.Global, "_DeExposureMultiplier"));
		SgExpression[] colors = new SgExpression[3];
		SgExpression[] emissive = new SgExpression[3];
		for (int lane = 0; lane < 3; lane++)
		{
			List<SgExpression> colorTerms = [];
			List<SgExpression> emissionTerms = [];
			foreach (SgExpression term in SgExpressionQueries.Terms(outputColor[lane]))
			{
				SgExpression value = term;
				if (StripExposure(value) is { } unexposed && !ReferenceEquals(unexposed, value))
				{
					emissionTerms.Add(unexposed);
				}
				else if (!deExposed)
				{
					colorTerms.Add(value);
				}
				else if (RemoveGlobalFactor(value, "_DeExposureMultiplier") is { } color)
				{
					colorTerms.Add(color);
				}
				else
				{
					colorTerms.Add(factory.Unknown("a term of the ForwardOnly output that is neither de-exposed nor exposed"));
				}
			}
			colors[lane] = factory.Add(colorTerms);
			emissive[lane] = factory.Add(emissionTerms);
		}
		shared.SetSurfaceValue(baseColor, colors, $"{pass.Name} pass output");
		if (emissive.All(e => e.IsConstant(0)))
		{
			emission.SetDefault($"{pass.Name} pass output", "The output has no exposed term, so there is no emission.");
		}
		else
		{
			shared.SetSurfaceValue(emission, emissive, $"{pass.Name} pass output (exposed terms)");
		}
		ExtractUnlitAlpha(pass, alpha, blocks);
	}

	private void ExtractUnlitAlpha(GraphPassProgram pass, SgExpression alpha, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		if (settings.SurfaceType == 1 || settings.HighDefinition!.AlphaTest)
		{
			SurfaceBlock alphaBlock = blocks[SurfaceBlockKind.Alpha];
			if (alphaBlock.Status != SurfaceBlockStatus.Recovered)
			{
				shared.SetSurfaceValue(alphaBlock, [alpha], $"{pass.Name} pass output alpha");
			}
		}
	}

	/// <summary>
	/// <paramref name="value"/> divided by <paramref name="alpha"/>, when it is a multiple of it.
	/// </summary>
	/// <remarks>
	/// The factory flattens products, so a compound alpha such as <c>tex.a * _BaseColor.a</c> is never a single factor of the
	/// color: every term of <paramref name="value"/> must have every factor of <paramref name="alpha"/>, which are removed, and its
	/// constant factor is divided by the alpha's (all of a constant alpha).
	/// </remarks>
	/// <returns>The quotient, or null when a term lacks a factor of the alpha or the alpha is 0.</returns>
	private SgExpression? RemoveOpacity(SgExpression value, SgExpression alpha)
	{
		(List<SgExpression> alphaFactors, float alphaConstant) = SplitProduct(alpha);
		if (alphaConstant == 0)
		{
			return null;
		}
		IEnumerable<SgExpression> terms = value.Op == SgOp.Add ? value.Children : [value];
		List<SgExpression> quotients = [];
		foreach (SgExpression term in terms)
		{
			(List<SgExpression> factors, float constant) = SplitProduct(term);
			if (constant != 0)
			{
				foreach (SgExpression factor in alphaFactors)
				{
					if (!factors.Remove(factor))
					{
						return null;
					}
				}
			}
			quotients.Add(factory.Multiply([.. factors, factory.Constant(constant / alphaConstant)]));
		}
		return factory.Add(quotients);
	}

	/// <summary>
	/// The factors of a product other than its constant, and the constant (with the sign of a negation).
	/// </summary>
	private static (List<SgExpression> Factors, float Constant) SplitProduct(SgExpression value)
	{
		switch (value.Op)
		{
			case SgOp.Constant:
				return ([], value.Value);
			case SgOp.Negate:
				{
					(List<SgExpression> factors, float constant) = SplitProduct(value.Children[0]);
					return (factors, -constant);
				}
			case SgOp.Multiply:
				{
					List<SgExpression> factors = [];
					float constant = 1;
					foreach (SgExpression child in value.Children)
					{
						if (child.Op == SgOp.Constant)
						{
							constant *= child.Value;
						}
						else
						{
							factors.Add(child);
						}
					}
					return (factors, constant);
				}
			default:
				return ([value], 1);
		}
	}

	private SgExpression? RemoveGlobalFactor(SgExpression value, string name)
	{
		if (value.Op == SgOp.Source && value.Source.Kind == SgSourceKind.Global && value.Source.Name == name)
		{
			return factory.Constant(1);
		}
		if (value.Op != SgOp.Multiply)
		{
			return null;
		}
		List<SgExpression> factors = [.. value.Children];
		int index = factors.FindIndex(f => f.Op == SgOp.Source && f.Source.Kind == SgSourceKind.Global && f.Source.Name == name);
		if (index < 0)
		{
			return null;
		}
		factors.RemoveAt(index);
		return factory.Multiply(factors);
	}
}
