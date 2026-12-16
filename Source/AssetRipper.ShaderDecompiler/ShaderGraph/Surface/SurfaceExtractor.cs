using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

/// <summary>
/// Recovers the values a Universal graph feeds into its blocks by reading each one where the generated code exposes it best.
/// </summary>
/// <remarks>
/// <para>
/// The surface and vertex description functions are inlined into every pass, so each block is read from the pass that uses it
/// most directly ("pass slicing"): the vertex position from the DepthOnly vertex program (clip = VP * (M * position)); base color
/// and alpha from the Universal2D pass (Lit) or the forward pass without fog (Unlit); the tangent space normal from the
/// DepthNormals pass (the vector the TBN frame multiplies); the alpha clip threshold from the discard of the DepthOnly pass;
/// emission from the terms of the forward output that read no lighting data.
/// </para>
/// <para>
/// Metallic and smoothness are folded into lighting constants when they are constant. Smoothness is recovered from the mip level
/// of the reflection probe sample (<c>6 * r * (1.7 - 0.7 * r)</c> with <c>r = 1 - smoothness</c>), metallic from the diffuse
/// factor <c>0.96 * (1 - metallic)</c> applied to the base color. A constant occlusion is solved from the share of the ambient
/// light (see <see cref="TrySolveConstantOcclusion"/>); otherwise it stays at its default, which the report says.
/// </para>
/// </remarks>
/// <param name="factory">The expression factory the passes were evaluated with.</param>
/// <param name="textureNames">The texture properties.</param>
/// <param name="settings">The target settings; alpha clipping is updated when a discard is found.</param>
internal sealed partial class SurfaceExtractor(SgExpressionFactory factory, IReadOnlySet<string> textureNames, GraphTargetSettings settings)
{
	/// <summary>
	/// <c>1 - kDielectricSpec.a</c>: the diffuse share of a non-metal in URP's BRDF.
	/// </summary>
	private const float OneMinusDielectricSpecular = 0.96f;

	/// <summary>
	/// Recovers the blocks of <paramref name="kind"/> from <paramref name="passes"/>.
	/// </summary>
	public Dictionary<SurfaceBlockKind, SurfaceBlock> Extract(GraphTargetKind kind, GraphPassSet passes)
	{
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		foreach (SurfaceBlockKind block in GetBlocks(kind))
		{
			blocks[block] = new SurfaceBlock(block);
		}

		ExtractVertex(passes, blocks);
		ExtractAlphaClip(passes, blocks);
		if (kind == GraphTargetKind.UniversalUnlit)
		{
			ExtractUnlitColor(passes, blocks);
		}
		else
		{
			ExtractLitColor(passes, blocks);
			ExtractNormal(passes, blocks[SurfaceBlockKind.NormalTS]);
			ExtractEmission(passes, blocks[SurfaceBlockKind.Emission]);
			ExtractSmoothness(passes, blocks[SurfaceBlockKind.Smoothness]);
			ExtractMetallic(passes, blocks[SurfaceBlockKind.Metallic], blocks[SurfaceBlockKind.BaseColor]);
			ExtractOcclusion(passes, blocks[SurfaceBlockKind.Occlusion]);
		}

		RemoveTargetSaturate(blocks);
		if (settings.AllowMaterialOverride)
		{
			// With Allow Material Override, Shader Graph keeps both blocks active, because materials can turn clipping and
			// transparency on; a value that no variant shows is not recovered rather than left out.
			NoteUnreadAlpha(blocks);
		}
		else
		{
			if (!settings.AlphaClip)
			{
				blocks.Remove(SurfaceBlockKind.AlphaClipThreshold);
			}
			if (!settings.AlphaClip && settings.SurfaceType == 0)
			{
				blocks.Remove(SurfaceBlockKind.Alpha);
			}
		}
		return blocks;
	}

	private static void NoteUnreadAlpha(Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		foreach (SurfaceBlockKind kind in (ReadOnlySpan<SurfaceBlockKind>)[SurfaceBlockKind.Alpha, SurfaceBlockKind.AlphaClipThreshold])
		{
			if (blocks.TryGetValue(kind, out SurfaceBlock? block) && block.Status == SurfaceBlockStatus.NotRecovered)
			{
				block.Notes.Add("Allow Material Override keeps this block, but no variant in the build clips or blends with it, so its value could not be read.");
			}
		}
	}

	/// <summary>
	/// URP clamps metallic, smoothness, occlusion and alpha with <c>saturate</c> after the surface function; that clamp belongs to
	/// the target, not the graph, so it is removed from the recovered values.
	/// </summary>
	private static void RemoveTargetSaturate(Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		foreach (SurfaceBlockKind kind in (ReadOnlySpan<SurfaceBlockKind>)[SurfaceBlockKind.Metallic, SurfaceBlockKind.Smoothness, SurfaceBlockKind.Occlusion, SurfaceBlockKind.Alpha])
		{
			if (blocks.TryGetValue(kind, out SurfaceBlock? block) && block.Lanes is [{ Op: SgOp.Saturate } lane])
			{
				block.Lanes = [lane.Children[0]];
			}
		}
	}

	/// <summary>
	/// The blocks a sub-target shows by default.
	/// </summary>
	public static IEnumerable<SurfaceBlockKind> GetBlocks(GraphTargetKind kind)
	{
		yield return SurfaceBlockKind.VertexPosition;
		yield return SurfaceBlockKind.VertexNormal;
		yield return SurfaceBlockKind.VertexTangent;
		yield return SurfaceBlockKind.BaseColor;
		if (kind == GraphTargetKind.UniversalLit)
		{
			yield return SurfaceBlockKind.NormalTS;
			yield return SurfaceBlockKind.Metallic;
			yield return SurfaceBlockKind.Smoothness;
			yield return SurfaceBlockKind.Emission;
			yield return SurfaceBlockKind.Occlusion;
		}
		yield return SurfaceBlockKind.Alpha;
		yield return SurfaceBlockKind.AlphaClipThreshold;
	}

	private void ExtractVertex(GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		SurfaceBlock position = blocks[SurfaceBlockKind.VertexPosition];
		SurfaceBlock normal = blocks[SurfaceBlockKind.VertexNormal];
		SurfaceBlock tangent = blocks[SurfaceBlockKind.VertexTangent];
		GraphPassProgram? source = new[] { passes.DepthOnly, passes.Forward, passes.Universal2D, passes.DepthNormals, passes.ShadowCaster }
			.FirstOrDefault(p => p?.Vertex is not null);
		if (source?.Vertex is null)
		{
			position.Notes.Add("No vertex program could be read.");
			return;
		}

		SgExpression?[]? clip = source.Vertex.GetOutput("SV_Position", 0);
		if (clip is null || clip.Length < 4 || clip.Any(c => c is null))
		{
			position.Notes.Add($"The {source.Name} vertex program has no readable SV_Position.");
		}
		else if (TryGetObjectPosition(clip!, out SgExpression[]? objectPosition))
		{
			SgExpression[] lanes = objectPosition.Select(ToGraphInputs).ToArray();
			if (IsSemantic(lanes, SgSource.PositionObject))
			{
				position.SetDefault(source.Name, "The vertex program transforms the mesh position unchanged.");
			}
			else
			{
				position.SetRecovered(lanes, $"{source.Name} vertex program");
			}
		}
		else
		{
			position.Notes.Add($"SV_Position of the {source.Name} vertex program is not unity_MatrixVP * unity_ObjectToWorld * position.");
		}

		ExtractVertexDirection(passes, normal, "NORMAL", InterpolatorClassifier.WorldToObject, true, SgSource.NormalObject);
		ExtractVertexDirection(passes, tangent, "TANGENT", InterpolatorClassifier.ObjectToWorld, false, SgSource.TangentObject);
	}

	/// <remarks>
	/// HDRP's view-projection matrix expects positions relative to the camera, which its object-to-world transform makes by
	/// subtracting the camera position; that term is removed before the transform is read.
	/// </remarks>
	private bool TryGetObjectPosition(SgExpression?[] clip, [NotNullWhen(true)] out SgExpression[]? objectPosition)
	{
		objectPosition = null;
		SgExpression[]? world = null;
		foreach (string matrix in CameraRelativePositions.ClipMatrices)
		{
			if (SgExpressionQueries.TryDecomposeTransform(clip[0]!, matrix, 0, false, factory, out world, out _))
			{
				break;
			}
		}
		if (world is null)
		{
			return false;
		}
		SgExpression[]? found = null;
		for (int row = 0; row < 3; row++)
		{
			if (world[row] is { Op: SgOp.Source } input && input.Source.Kind == SgSourceKind.Semantic && input.Source.Name == SgSource.PositionWorld && input.Source.Component == row)
			{
				// A camera-relative position already recognized as the world position input: the mesh position, unchanged.
				SgExpression[] mesh = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Attribute, "POSITION", c)))];
				if (found is not null && !found.SequenceEqual(mesh))
				{
					return false;
				}
				found = mesh;
				continue;
			}
			SgExpression absolute = CameraRelativePositions.TryRemoveCamera(world[row], row, factory) ?? world[row];
			if (!SgExpressionQueries.TryDecomposeTransform(absolute, InterpolatorClassifier.ObjectToWorld, row, false, factory, out SgExpression[]? local, out bool translated) || !translated)
			{
				return false;
			}
			if (found is null)
			{
				found = local;
			}
			else if (!found.SequenceEqual(local))
			{
				return false;
			}
		}
		objectPosition = found;
		return found is not null;
	}

	/// <summary>
	/// Reads the vertex normal or tangent block from the world space direction the DepthNormals or forward vertex program
	/// outputs.
	/// </summary>
	/// <remarks>
	/// The direction is usually a transform of the mesh attribute. A graph can also set the block to a value that does not
	/// read the attribute, such as a constant up vector for foliage; the transform is then of that value. Only when no vertex
	/// program outputs a transformed direction at all (an Unlit graph without a DepthNormals pass) is the block left at its
	/// default, the mesh value; a transformed direction that cannot be read back leaves the block not recovered.
	/// </remarks>
	private void ExtractVertexDirection(GraphPassSet passes, SurfaceBlock block, string attribute, string matrix, bool vectorOnLeft, string defaultSemantic)
	{
		GraphPassProgram[] sources = [.. new[] { passes.DepthNormals, passes.Forward }.OfType<GraphPassProgram>().Where(p => p.Vertex is not null)];
		foreach (GraphPassProgram pass in sources)
		{
			foreach (SgExpression?[] lanes in pass.Vertex!.Outputs.Values)
			{
				for (int start = 0; start + 2 < lanes.Length; start++)
				{
					if (lanes[start] is not { } first || !SgExpressionQueries.Reads(first, SgSourceKind.Attribute, attribute))
					{
						continue;
					}
					SgExpression direction = SgExpressionQueries.StripNormalization(first, factory);
					if (!SgExpressionQueries.TryDecomposeTransform(direction, matrix, 0, vectorOnLeft, factory, out SgExpression[]? local, out bool translated, true) || translated)
					{
						continue;
					}
					SgExpression[] converted = local.Select(ToGraphInputs).ToArray();
					if (IsSemantic(converted, defaultSemantic))
					{
						block.SetDefault($"{pass.Name} vertex program", "The vertex program transforms the mesh direction unchanged.");
					}
					else
					{
						block.SetRecovered(converted, $"{pass.Name} vertex program");
					}
					return;
				}
			}
		}

		foreach (GraphPassProgram pass in sources)
		{
			List<SgExpression[]> candidates = FindDirectionsNotFromTheMesh(pass.Vertex!, matrix, vectorOnLeft);
			if (candidates.Count == 1)
			{
				block.SetRecovered([.. candidates[0].Select(ToGraphInputs)], $"{pass.Name} vertex program");
				block.Notes.Add($"The vertex program transforms a direction that does not read the mesh {attribute}; the block is that direction.");
				return;
			}
			if (candidates.Count > 1)
			{
				block.Notes.Add($"The {pass.Name} vertex program transforms {candidates.Count.ToString(CultureInfo.InvariantCulture)} directions that do not read the mesh {attribute}, so which one is the block is unknown.");
				return;
			}
		}

		if (sources.Length == 0)
		{
			block.Notes.Add("No DepthNormals or forward vertex program could be read, so the direction is unknown.");
			return;
		}
		foreach (GraphPassProgram pass in sources)
		{
			if (pass.Vertex!.Outputs.Values.Any(lanes => lanes.Any(lane => lane is not null && SgExpressionQueries.IsTransformedDirection(lane, matrix, vectorOnLeft, factory))))
			{
				block.Notes.Add($"The {pass.Name} vertex program outputs a direction transformed by {matrix} that could not be read back.");
				return;
			}
		}
		block.SetDefault(string.Empty, "No vertex program outputs a transformed copy of the vertex direction; the mesh value is assumed.");
	}

	/// <summary>
	/// The distinct directions <paramref name="vertex"/> outputs transformed by <paramref name="matrix"/> that read neither the
	/// mesh normal nor the mesh tangent.
	/// </summary>
	private List<SgExpression[]> FindDirectionsNotFromTheMesh(ProgramEvaluation vertex, string matrix, bool vectorOnLeft)
	{
		List<SgExpression[]> found = [];
		foreach (SgExpression?[] lanes in vertex.Outputs.Values)
		{
			for (int start = 0; start + 2 < lanes.Length; start++)
			{
				if (!SgExpressionQueries.TryDecomposeDirection(lanes, start, matrix, vectorOnLeft, factory, out SgExpression[]? local)
					|| local.Any(c => SgExpressionQueries.Reads(c, SgSourceKind.Attribute, "NORMAL") || SgExpressionQueries.Reads(c, SgSourceKind.Attribute, "TANGENT")))
				{
					continue;
				}
				if (!found.Any(f => f.SequenceEqual(local)))
				{
					found.Add(local);
				}
			}
		}
		return found;
	}

	private void ExtractAlphaClip(GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		foreach (GraphPassProgram pass in new[] { passes.DepthOnly, passes.ShadowCaster, passes.Universal2D, passes.Forward, passes.AlphaClipVariant }.OfType<GraphPassProgram>())
		{
			if (pass.Fragment is null || pass.Fragment.Discards.Count == 0)
			{
				continue;
			}
			SgExpression? condition = pass.Fragment.Discards[0];
			if (condition is null || !TrySplitClip(condition, out SgExpression? alpha, out SgExpression? threshold))
			{
				blocks[SurfaceBlockKind.Alpha].Notes.Add($"The {pass.Name} pass discards, but not as clip(alpha - threshold).");
				continue;
			}
			if (ReferenceEquals(pass, passes.AlphaClipVariant))
			{
				// Materials turn clipping on with the keyword; the graph's own default stays off.
				blocks[SurfaceBlockKind.Alpha].SetRecovered([alpha], $"{pass.Name} pass discard (_ALPHATEST_ON variant)");
				blocks[SurfaceBlockKind.AlphaClipThreshold].SetRecovered([threshold], $"{pass.Name} pass discard (_ALPHATEST_ON variant)");
				settings.Notes.Add($"Alpha Clipping stays off by default, but materials can turn it on: the _ALPHATEST_ON variant of the {pass.Name} pass discards with clip(alpha - threshold).");
				return;
			}
			settings.AlphaClip = true;
			blocks[SurfaceBlockKind.Alpha].SetRecovered([alpha], $"{pass.Name} pass discard");
			blocks[SurfaceBlockKind.AlphaClipThreshold].SetRecovered([threshold], $"{pass.Name} pass discard");
			settings.Notes.Add($"Alpha Clipping is on: the {pass.Name} pass discards with clip(alpha - threshold).");
			return;
		}
	}

	/// <summary>
	/// Splits the discard condition of <c>clip(alpha - threshold)</c> into its two values.
	/// </summary>
	private bool TrySplitClip(SgExpression condition, [NotNullWhen(true)] out SgExpression? alpha, [NotNullWhen(true)] out SgExpression? threshold)
	{
		alpha = null;
		threshold = null;
		if (condition.Op != SgOp.Compare || condition.IsIntegerComparison)
		{
			return false;
		}
		SgExpression left = condition.Children[0];
		SgExpression right = condition.Children[1];
		switch (condition.Relation)
		{
			case SgCompare.Less when right.IsConstant(0):
				break;
			case SgCompare.Greater when left.IsConstant(0):
				(left, right) = (right, left);
				break;
			case SgCompare.Less:
				alpha = left;
				threshold = right;
				return IsSurface(alpha) && IsSurface(threshold);
			case SgCompare.Greater:
				alpha = right;
				threshold = left;
				return IsSurface(alpha) && IsSurface(threshold);
			default:
				return false;
		}

		// left < 0, with left = alpha - threshold.
		List<SgExpression> positive = [];
		List<SgExpression> negative = [];
		foreach (SgExpression term in SgExpressionQueries.Terms(left))
		{
			if (term.Op == SgOp.Constant)
			{
				negative.Add(factory.Constant(-term.Value));
			}
			else if (term.Op == SgOp.Negate)
			{
				negative.Add(term.Children[0]);
			}
			else if (term.Op == SgOp.Multiply && term.Children.Any(c => c.Op == SgOp.Constant && c.Value < 0))
			{
				negative.Add(factory.Negate(term));
			}
			else
			{
				positive.Add(term);
			}
		}
		if (positive.Count == 0)
		{
			return false;
		}
		alpha = factory.Add(positive);
		threshold = negative.Count == 0 ? factory.Constant(0) : factory.Add(negative);
		return IsSurface(alpha) && IsSurface(threshold);
	}

	private void ExtractUnlitColor(GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		SurfaceBlock baseColor = blocks[SurfaceBlockKind.BaseColor];
		GraphPassProgram? forward = passes.Forward;
		SgExpression?[]? color = ColorOutput(forward);
		if (forward is null || color is null || color.Length < 3)
		{
			baseColor.Notes.Add("The forward pass has no readable color output.");
			return;
		}
		NoteFog(forward, baseColor);
		SgExpression[] rgb = [.. color.Take(3).Select(c => c ?? factory.Constant(0))];
		SgExpression? alpha = color.Length > 3 ? color[3] : null;
		if (settings.SurfaceType == 1 && alpha is not null && rgb.All(c => TryRemoveFactor(c, alpha, out _)))
		{
			// Premultiplied output: the shader multiplied the color by alpha before writing it.
			rgb = [.. rgb.Select(c => TryRemoveFactor(c, alpha, out SgExpression? rest) ? rest : c)];
			baseColor.Notes.Add("The forward output is premultiplied by alpha; the factor was removed.");
		}
		SetIfSurface(baseColor, rgb, $"{forward.Name} pass output");
		if (settings.SurfaceType == 1 && alpha is not null && blocks.TryGetValue(SurfaceBlockKind.Alpha, out SurfaceBlock? alphaBlock))
		{
			SetIfSurface(alphaBlock, [alpha], $"{forward.Name} pass output");
		}
	}

	private void ExtractLitColor(GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		SurfaceBlock baseColor = blocks[SurfaceBlockKind.BaseColor];
		SgExpression?[]? color = ColorOutput(passes.Universal2D);
		if (color is { Length: >= 3 } && color.Take(3).All(c => c is not null && IsSurface(c)))
		{
			SgExpression[] rgb = [.. color.Take(3).Select(c => c!)];
			SgExpression? alpha = color.Length > 3 ? color[3] : null;
			if (alpha is not null && !alpha.IsConstant(1) && rgb.All(c => TryRemoveFactor(c, alpha, out _)))
			{
				rgb = [.. rgb.Select(c => TryRemoveFactor(c, alpha, out SgExpression? rest) ? rest : c)];
				baseColor.Notes.Add("The Universal2D output is premultiplied by alpha; the factor was removed.");
			}
			baseColor.SetRecovered(rgb, "Universal2D pass output");
			if (settings.SurfaceType == 1 && alpha is not null && blocks.TryGetValue(SurfaceBlockKind.Alpha, out SurfaceBlock? alphaBlock) && alphaBlock.Status != SurfaceBlockStatus.Recovered)
			{
				SetIfSurface(alphaBlock, [alpha], "Universal2D pass output");
			}
			return;
		}

		// Without the 2D pass, find the albedo where the BRDF scales it by its diffuse share.
		SgExpression?[]? forward = ColorOutput(passes.Forward);
		if (forward is { Length: >= 3 } && forward.Take(3).All(c => c is not null))
		{
			SgExpression[] albedo = new SgExpression[3];
			for (int lane = 0; lane < 3; lane++)
			{
				if (FindDiffuseAlbedo(forward[lane]!) is not { } found)
				{
					baseColor.Notes.Add("Neither a Universal2D pass nor the diffuse term of the forward pass shows the base color.");
					return;
				}
				albedo[lane] = found;
			}
			baseColor.SetRecovered(albedo, "forward pass diffuse term");
			baseColor.Notes.Add("Read from the forward pass's diffuse term (albedo * 0.96 * (1 - metallic)); less certain than a Universal2D pass.");
			return;
		}
		baseColor.Notes.Add("No pass shows the base color.");
	}

	/// <summary>
	/// The surface value the BRDF multiplies by a diffuse share between 0 and 0.96, in one lane of the forward output.
	/// </summary>
	private SgExpression? FindDiffuseAlbedo(SgExpression lane)
	{
		SgExpression? best = null;
		float bestDistance = float.MaxValue;
		foreach (SgExpression node in SgExpressionQueries.Nodes([lane]))
		{
			if (node.Op != SgOp.Multiply)
			{
				continue;
			}
			SgExpression[] constants = [.. node.Children.Where(c => c.Op == SgOp.Constant)];
			if (constants.Length == 0 && node.Children.FirstOrDefault(IsVariableDiffuseShare) is { } variableShare)
			{
				// A metallic that is not constant: the share is 0.96 - 0.96 * metallic, a factor of its own.
				SgExpression[] albedo = [.. node.Children.Where(c => !ReferenceEquals(c, variableShare) && IsSurface(c))];
				if (albedo.Length > 0 && IsSurface(variableShare))
				{
					best = factory.Multiply(albedo);
					bestDistance = 0;
				}
				continue;
			}
			if (constants.Length != 1 || constants[0].Value <= 0 || constants[0].Value > OneMinusDielectricSpecular + 1e-4f)
			{
				continue;
			}
			// The product may also hold the light it is lit by, because products are flattened; keep the surface factors.
			SgExpression[] surface = [.. node.Children.Where(c => c.Op != SgOp.Constant && IsSurface(c))];
			if (surface.Length == 0)
			{
				continue;
			}
			SgExpression rest = factory.Multiply(surface);
			float distance = MathF.Abs(constants[0].Value - OneMinusDielectricSpecular);
			if (distance < bestDistance)
			{
				best = rest;
				bestDistance = distance;
			}
		}
		return best;
	}

	/// <summary>
	/// Whether <paramref name="factor"/> is the diffuse share of a metallic that is not constant: <c>0.96 - 0.96 * metallic</c>.
	/// </summary>
	private static bool IsVariableDiffuseShare(SgExpression factor)
	{
		return factor.Op == SgOp.Add && factor.Children.Length == 2
			&& factor.Children.Any(c => MathF.Abs(c.Value - OneMinusDielectricSpecular) < 1e-4f && c.Op == SgOp.Constant)
			&& factor.Children.Any(c => c.Op == SgOp.Multiply && c.Children.Any(f => f.Op == SgOp.Constant && MathF.Abs(f.Value + OneMinusDielectricSpecular) < 1e-4f));
	}

	private void ExtractNormal(GraphPassSet passes, SurfaceBlock block)
	{
		foreach (GraphPassProgram pass in new[] { passes.DepthNormals, passes.Forward }.OfType<GraphPassProgram>())
		{
			SgExpression?[]? output = ColorOutput(pass);
			if (output is null)
			{
				continue;
			}
			IEnumerable<SgExpression> roots = pass == passes.DepthNormals ? output.Take(3).OfType<SgExpression>() : output.OfType<SgExpression>();
			if (FindTangentSpaceNormal(roots) is { } normal)
			{
				if (normal[0].IsConstant(0) && normal[1].IsConstant(0) && normal[2].IsConstant(1))
				{
					block.SetDefault(pass.Name, "The normal is the interpolated vertex normal.");
				}
				else
				{
					block.SetRecovered(normal, $"{pass.Name} pass tangent frame");
					settings.NormalDropOffSpace = 0;
				}
				return;
			}
			SgExpression[] written = [.. output.Take(3).OfType<SgExpression>()];
			// The renormalization of the interpolated normal is already folded into the NormalWS leaf by GraphInputRecognizer.
			if (pass == passes.DepthNormals && written.Length == 3
				&& (IsSemantic(written, SgSource.NormalWorld) || (SgExpressionQueries.TryMatchNormalize(written, factory, out SgExpression[]? vector) && IsSemantic(vector, SgSource.NormalWorld))))
			{
				block.SetDefault(pass.Name, "The DepthNormals pass writes the interpolated vertex normal, so the graph's normal is unconnected.");
				return;
			}
		}
		block.Notes.Add("No pass multiplies a tangent space normal by the tangent frame.");
	}

	/// <summary>
	/// Finds <c>normalize(T * n.x + B * n.y + N * n.z)</c> and returns <c>n</c>.
	/// </summary>
	private SgExpression[]? FindTangentSpaceNormal(IEnumerable<SgExpression> roots, bool wholeVector = false)
	{
		foreach (SgExpression node in SgExpressionQueries.Nodes(roots).OrderByDescending(n => n.Size))
		{
			if (node.Op != SgOp.Multiply || !node.Children.Any(c => c.Op == SgOp.ReciprocalSquareRoot))
			{
				continue;
			}
			SgExpression direction = SgExpressionQueries.StripNormalization(node, factory);
			if (wholeVector && !IsNormalizedComponent(node, direction))
			{
				continue;
			}
			if (TryDecomposeTangentFrame(direction, out SgExpression[]? normal))
			{
				return normal;
			}
		}
		return null;
	}

	private bool TryDecomposeTangentFrame(SgExpression worldX, [NotNullWhen(true)] out SgExpression[]? normal)
	{
		normal = null;
		List<SgExpression> x = [];
		List<SgExpression> y = [];
		List<SgExpression> z = [];
		bool tangentTerm = false;
		bool normalTerm = false;
		SgExpression? bitangentCoefficient = null;
		SgExpression? frameScale = null;
		// HDRP scales all three frame vectors by the inverse length of the interpolated normal; the normalization after the
		// product removes a scale that all of them share, so it is taken out of the tangent and normal terms.
		bool TakeFrameScale(List<SgExpression> factors)
		{
			SgExpression scale = factory.Multiply(factors.Where(IsFrameValue));
			factors.RemoveAll(IsFrameValue);
			frameScale ??= scale;
			return ReferenceEquals(frameScale, scale) && (scale.IsConstant(1) || SgExpressionQueries.Sources(scale).All(s => s.Kind == SgSourceKind.Semantic && s.Name == SgSource.NormalWorld));
		}
		foreach (SgExpression term in SgExpressionQueries.Terms(worldX))
		{
			List<SgExpression> factors = SgExpressionQueries.Factors(term, factory);
			int tangent = factors.FindIndex(f => IsSemanticLeaf(f, SgSource.TangentWorld, 0));
			int normalIndex = factors.FindIndex(f => IsSemanticLeaf(f, SgSource.NormalWorld, 0));
			if (tangent >= 0 && normalIndex < 0)
			{
				factors.RemoveAt(tangent);
				if (!TakeFrameScale(factors))
				{
					return false;
				}
				x.Add(factory.Multiply(factors));
				tangentTerm = true;
				continue;
			}
			if (normalIndex >= 0 && tangent < 0)
			{
				factors.RemoveAt(normalIndex);
				if (!TakeFrameScale(factors))
				{
					return false;
				}
				z.Add(factory.Multiply(factors));
				normalTerm = true;
				continue;
			}
			// A bitangent term: the frame factors (cross product and handedness) times n.y. When the compiler expanded the
			// cross product into two terms, their coefficients differ only in sign; the term with N.y keeps the positive one.
			List<SgExpression> coefficient = [.. factors.Where(f => !IsFrameValue(f))];
			if (coefficient.Count == 0 || coefficient.All(f => f.Op == SgOp.Constant) || !factors.Any(IsFrameValue))
			{
				return false;
			}
			SgExpression value = factory.Multiply(coefficient);
			if (bitangentCoefficient is null)
			{
				bitangentCoefficient = value;
			}
			else if (ReferenceEquals(factory.Negate(bitangentCoefficient), value))
			{
				if (factors.Any(f => IsSemanticLeaf(f, SgSource.NormalWorld, 1)))
				{
					bitangentCoefficient = value;
				}
			}
			else if (!ReferenceEquals(bitangentCoefficient, value))
			{
				return false;
			}
		}
		if (bitangentCoefficient is not null)
		{
			y.Add(bitangentCoefficient);
		}
		if (!tangentTerm && !normalTerm)
		{
			return false;
		}
		normal = [factory.Add(x), factory.Add(y), factory.Add(z)];
		return normal.All(IsSurface);
	}

	/// <summary>
	/// Whether a factor belongs to the tangent frame: it reads only frame vectors, the handedness or the transform sign.
	/// </summary>
	private static bool IsFrameValue(SgExpression expression)
	{
		HashSet<SgSource> sources = SgExpressionQueries.Sources(expression);
		return sources.Count > 0 && sources.All(s => s.Kind switch
		{
			SgSourceKind.Semantic => s.Name is SgSource.NormalWorld or SgSource.TangentWorld or SgSource.TangentSign,
			SgSourceKind.Global => s.Name == "unity_WorldTransformParams",
			_ => false,
		});
	}

	private void ExtractEmission(GraphPassSet passes, SurfaceBlock block)
	{
		GraphPassProgram? forward = passes.Forward;
		SgExpression?[]? color = ColorOutput(forward);
		if (forward is null || color is null || color.Length < 3 || color.Take(3).Any(c => c is null))
		{
			block.Notes.Add("The forward pass has no readable color output.");
			return;
		}
		NoteFog(forward, block);
		SgExpression[] emission = new SgExpression[3];
		bool any = false;
		for (int lane = 0; lane < 3; lane++)
		{
			List<SgExpression> terms = [.. SgExpressionQueries.Terms(color[lane]!).Where(IsSurface)];
			any |= terms.Count > 0;
			emission[lane] = factory.Add(terms);
		}
		if (!any)
		{
			block.SetDefault($"{forward.Name} pass output", "The forward output has no term without lighting, so there is no emission.");
			return;
		}
		block.SetRecovered(emission, $"{forward.Name} pass output (terms without lighting)");
	}

	private void ExtractSmoothness(GraphPassSet passes, SurfaceBlock block)
	{
		SgExpression?[]? color = ColorOutput(passes.Forward);
		if (color is null)
		{
			block.Notes.Add("The forward pass has no readable color output.");
			return;
		}
		SgExpression? level = SgExpressionQueries.Nodes(color.OfType<SgExpression>())
			.Where(n => n.Op == SgOp.Sample && n.Texture!.Kind == SgSampleKind.Level && IsReflectionProbe(n.Texture.Name))
			.Select(n => n.Children[^1])
			.FirstOrDefault();
		if (level is null)
		{
			block.Notes.Add("The forward pass does not sample the reflection probe with an explicit mip level, which is where smoothness shows.");
			return;
		}
		if (level.Op == SgOp.Constant)
		{
			double mip = level.Value / 6.0;
			double discriminant = 1.7 * 1.7 - 4 * 0.7 * mip;
			if (discriminant < 0)
			{
				block.Notes.Add($"The reflection probe mip level {level.Value.ToString(CultureInfo.InvariantCulture)} is not one URP's roughness mapping produces.");
				return;
			}
			double perceptualRoughness = (1.7 - Math.Sqrt(discriminant)) / 1.4;
			float smoothness = (float)Math.Round(1 - perceptualRoughness, 4);
			block.SetRecovered([factory.Constant(smoothness)], "forward pass reflection probe mip level");
			block.Notes.Add($"Solved from the constant mip level {level.Value.ToString(CultureInfo.InvariantCulture)}.");
			return;
		}
		foreach (SgExpression candidate in SgExpressionQueries.Nodes([level]).Where(n => n.Op != SgOp.Constant && IsSurface(n)).OrderByDescending(n => n.Size))
		{
			// The candidate is either the perceptual roughness r or the smoothness 1 - r itself.
			if (SgNumericEvaluator.AreEquivalent(MipLevel(candidate), level))
			{
				SgExpression smoothness = candidate.Op == SgOp.Add && candidate.Children.Length == 2 && candidate.Children.Any(c => c.IsConstant(1)) && candidate.Children.Any(c => c.Op == SgOp.Negate)
					? candidate.Children.First(c => c.Op == SgOp.Negate).Children[0]
					: factory.Subtract(factory.Constant(1), candidate);
				block.SetRecovered([smoothness], "forward pass reflection probe mip level");
				return;
			}
			if (SgNumericEvaluator.AreEquivalent(MipLevel(factory.Subtract(factory.Constant(1), candidate)), level))
			{
				block.SetRecovered([candidate], "forward pass reflection probe mip level");
				return;
			}
		}
		block.Notes.Add("The reflection probe mip level is not 6 * r * (1.7 - 0.7 * r) of a surface value.");
	}

	/// <summary>
	/// Whether <paramref name="texture"/> is a reflection probe cube map that URP samples at the smoothness's mip level: the
	/// object's probe, or the sky's (<c>_GlossyEnvironmentCubeMap</c>), which Forward+ with a reflection probe atlas samples
	/// directly while the probes come from the atlas at interpolated mip levels.
	/// </summary>
	private static bool IsReflectionProbe(string texture)
	{
		return texture.StartsWith("unity_SpecCube0", StringComparison.Ordinal) || string.Equals(texture, "_GlossyEnvironmentCubeMap", StringComparison.Ordinal);
	}

	/// <summary>
	/// URP's <c>PerceptualRoughnessToMipmapLevel</c>: <c>6 * r * (1.7 - 0.7 * r)</c>.
	/// </summary>
	private SgExpression MipLevel(SgExpression perceptualRoughness)
	{
		return factory.Multiply(factory.Constant(6), perceptualRoughness, factory.Add(factory.Constant(1.7f), factory.Multiply(factory.Constant(-0.7f), perceptualRoughness)));
	}

	private void ExtractMetallic(GraphPassSet passes, SurfaceBlock block, SurfaceBlock baseColor)
	{
		SgExpression?[]? color = ColorOutput(passes.Forward);
		if (color is null || color[0] is null || baseColor.Lanes is null)
		{
			block.Notes.Add("Metallic is read from the diffuse share of the base color, which needs the base color and the forward pass.");
			return;
		}
		List<SgExpression> albedo = SgExpressionQueries.Factors(baseColor.Lanes[0], factory);
		albedoFactors = albedo;
		float bestShare = -1;
		SgExpression? surfaceShare = null;
		foreach (SgExpression node in SgExpressionQueries.Nodes([color[0]!]))
		{
			if (node.Op != SgOp.Multiply)
			{
				continue;
			}
			List<SgExpression> rest = [.. node.Children];
			bool containsAlbedo = true;
			foreach (SgExpression factor in albedo)
			{
				int index = rest.IndexOf(factor);
				if (index < 0)
				{
					containsAlbedo = false;
					break;
				}
				rest.RemoveAt(index);
			}
			if (!containsAlbedo || rest.Count == 0)
			{
				continue;
			}
			// Lighting factors flattened into the product are not part of the share.
			SgExpression share = factory.Multiply(rest.Where(f => f.Op == SgOp.Constant || IsSurface(f)));
			if (share.Op == SgOp.Constant)
			{
				// The diffuse share is the largest factor the BRDF applies to the albedo.
				if (share.Value > bestShare && share.Value <= OneMinusDielectricSpecular + 1e-4f)
				{
					bestShare = share.Value;
				}
			}
			else if (IsSurface(share) && surfaceShare is null)
			{
				surfaceShare = share;
			}
		}
		if (surfaceShare is not null)
		{
			variableDiffuseShare = surfaceShare;
			SgExpression metallic = factory.Subtract(factory.Constant(1), factory.Multiply(surfaceShare, factory.Constant(1 / OneMinusDielectricSpecular)));
			foreach (SgExpression candidate in SgExpressionQueries.Nodes([surfaceShare]).Where(n => n.Op != SgOp.Constant && IsSurface(n)))
			{
				if (SgNumericEvaluator.AreEquivalent(candidate, metallic))
				{
					metallic = candidate;
					break;
				}
			}
			block.SetRecovered([metallic], "forward pass diffuse share");
			return;
		}
		if (bestShare > 0)
		{
			diffuseShare = bestShare;
			float value = (float)Math.Round(1 - bestShare / OneMinusDielectricSpecular, 4);
			block.SetRecovered([factory.Constant(Math.Clamp(value, 0, 1))], "forward pass diffuse share");
			return;
		}
		block.Notes.Add("No product of the base color with a diffuse share was found in the forward pass.");
	}

	/// <summary>
	/// URP limits the ambient occlusion of the surface with <c>min(screenSpaceOcclusion, occlusion)</c>, which without screen
	/// space occlusion is <c>min(1, occlusion)</c>; a constant occlusion is folded into the lighting constants and cannot be told apart.
	/// </summary>
	private void ExtractOcclusion(GraphPassSet passes, SurfaceBlock block)
	{
		SgExpression?[]? color = ColorOutput(passes.Forward);
		if (color is not null)
		{
			List<SgExpression> nodes = SgExpressionQueries.Nodes(color.OfType<SgExpression>());
			foreach (SgExpression node in nodes)
			{
				if (node.Op != SgOp.Minimum || !node.Children.Any(c => c.IsConstant(1)) || node.Children.FirstOrDefault(c => !c.IsConstant(1)) is not { } occlusion
					|| occlusion.Op == SgOp.Constant || !IsSurface(occlusion))
				{
					continue;
				}
				// Other clamps to 1 exist (the normal map unpack has one); the occlusion one scales the ambient light.
				bool scalesAmbient = nodes.Any(n => n.Op == SgOp.Multiply && n.Children.Contains(node)
					&& n.Children.Any(c => !ReferenceEquals(c, node) && ReadsAmbient(c)));
				if (scalesAmbient)
				{
					block.SetRecovered([occlusion], "forward pass min(1, occlusion) on the ambient light");
					return;
				}
			}
			if (TrySolveConstantOcclusion(nodes, out float constant))
			{
				if (MathF.Abs(constant - 1) < 1e-4f)
				{
					block.SetDefault("forward pass ambient term", "The ambient light gets the same diffuse share as the direct light, so the occlusion is 1, the block's default.");
				}
				else
				{
					block.SetRecovered([factory.Constant(constant)], "forward pass ambient term");
					block.Notes.Add($"Solved from the share of the ambient light ({constant.ToString(CultureInfo.InvariantCulture)} of the direct light's).");
				}
				return;
			}
		}
		block.Notes.Add("A constant occlusion is folded into the lighting constants of the forward pass and cannot be read back; the block keeps the default of 1, which is right when the graph left it at 1.");
	}

	/// <summary>
	/// The diffuse share <c>0.96 * (1 - metallic)</c> found by <see cref="ExtractMetallic"/> when metallic is constant, or 0.
	/// </summary>
	private float diffuseShare;

	/// <summary>
	/// The albedo factors of the base color, set by <see cref="ExtractMetallic"/>.
	/// </summary>
	private List<SgExpression>? albedoFactors;

	/// <summary>
	/// Solves a constant occlusion from the ambient term of the forward output.
	/// </summary>
	/// <remarks>
	/// URP multiplies the ambient light (the spherical harmonics times the albedo's diffuse share, plus the reflection) by
	/// <c>min(1, occlusion)</c>. With a constant occlusion the compiler folds it into the diffuse share of the ambient product, or
	/// into a factor on the whole ambient sum, so the occlusion is the ambient product's constant divided by the direct light's
	/// diffuse share, times that factor. Only a constant metallic gives a known diffuse share; a metallic of 1 leaves no diffuse
	/// share at all.
	/// </remarks>
	/// <param name="nodes">The nodes of the forward output.</param>
	/// <param name="occlusion">The occlusion.</param>
	private bool TrySolveConstantOcclusion(List<SgExpression> nodes, out float occlusion)
	{
		occlusion = 0;
		if (diffuseShare <= 0 && albedoFactors is not null && variableDiffuseShare is not null)
		{
			return TrySolveOcclusionWithVariableShare(nodes, out occlusion);
		}
		if (diffuseShare <= 0 || albedoFactors is null)
		{
			return false;
		}
		foreach (SgExpression node in nodes)
		{
			if (node.Op != SgOp.Multiply || !TryRemoveAll(node.Children, albedoFactors, out List<SgExpression>? rest))
			{
				continue;
			}
			SgExpression[] ambient = [.. rest.Where(f => f.Op != SgOp.Constant)];
			if (ambient.Length != 1 || !ReadsSphericalHarmonics(ambient[0]))
			{
				continue;
			}
			float share = rest.Where(f => f.Op == SgOp.Constant).Aggregate(1f, (product, f) => product * f.Value);
			// A factor on the whole ambient sum: (diffuse + reflection) * occlusion.
			foreach (SgExpression scaled in nodes)
			{
				if (scaled.Op == SgOp.Multiply && scaled.Children.Length == 2 && scaled.Children.Any(c => c.Op == SgOp.Constant)
					&& scaled.Children.FirstOrDefault(c => c.Op == SgOp.Add) is { } sum && sum.Children.Contains(node))
				{
					share *= scaled.Children.First(c => c.Op == SgOp.Constant).Value;
					break;
				}
			}
			float value = share / diffuseShare;
			if (value <= 0 || value > 1 + 1e-4f)
			{
				return false;
			}
			occlusion = MathF.Min((float)Math.Round(value, 4), 1);
			return true;
		}
		return false;
	}

	private static bool TryRemoveAll(SgExpression[] factors, List<SgExpression> remove, [NotNullWhen(true)] out List<SgExpression>? rest)
	{
		rest = [.. factors];
		foreach (SgExpression factor in remove)
		{
			if (!rest.Remove(factor))
			{
				rest = null;
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether <paramref name="expression"/> reads the ambient probe's spherical harmonics.
	/// </summary>
	private static bool ReadsSphericalHarmonics(SgExpression expression)
	{
		return SgExpressionQueries.Sources(expression).Any(IsSphericalHarmonics);
	}

	/// <summary>
	/// Whether <paramref name="source"/> is the ambient probe's spherical harmonics, read directly or evaluated by the vertex program.
	/// </summary>
	private static bool IsSphericalHarmonics(SgSource source)
	{
		return (source.Kind == SgSourceKind.Global && source.Name.StartsWith("unity_SH", StringComparison.Ordinal))
			|| (source.Kind == SgSourceKind.Interpolator && source.Name.StartsWith(InterpolatorClassifier.VertexAmbientPrefix, StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether <paramref name="expression"/> reads the ambient probe or the reflection probe.
	/// </summary>
	private static bool ReadsAmbient(SgExpression expression)
	{
		foreach (SgExpression node in SgExpressionQueries.Nodes([expression]))
		{
			if ((node.Op == SgOp.Source && IsSphericalHarmonics(node.Source))
				|| (node.Op == SgOp.Sample && node.Texture!.Name.StartsWith("unity_SpecCube", StringComparison.Ordinal)))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The color output (SV_Target) of <paramref name="pass"/>, without the clamp to the largest half value that mobile programs
	/// apply last (<c>min(color, 65504)</c>), or null.
	/// </summary>
	/// <remarks>
	/// The clamp only guards half precision against overflow; leaving it in would hide the terms of the sum below it, such as the
	/// emission.
	/// </remarks>
	private static SgExpression?[]? ColorOutput(GraphPassProgram? pass)
	{
		SgExpression?[]? output = pass?.Fragment?.GetOutput("SV_Target", 0);
		if (output is null)
		{
			return null;
		}
		SgExpression?[] lanes = new SgExpression?[output.Length];
		for (int i = 0; i < lanes.Length; i++)
		{
			lanes[i] = output[i] is { Op: SgOp.Minimum } clamped && clamped.Children.FirstOrDefault(c => c.IsConstant(HalfMax)) is { } limit
				? clamped.Children.First(c => !ReferenceEquals(c, limit))
				: output[i];
		}
		return lanes;
	}

	/// <summary>
	/// The largest finite half precision value.
	/// </summary>
	private const float HalfMax = 65504;

	private static void NoteFog(GraphPassProgram pass, SurfaceBlock block)
	{
		if (pass.Keywords.Keywords.Any(k => k.StartsWith("FOG_", StringComparison.Ordinal)))
		{
			block.Notes.Add($"Only fog variants of {pass.Name} were found, so the value includes fog.");
		}
	}

	private void SetIfSurface(SurfaceBlock block, SgExpression[] lanes, string origin)
	{
		if (lanes.All(IsSurface))
		{
			block.SetRecovered(lanes, origin);
		}
		else
		{
			block.Notes.Add($"The {origin} reads values that are not surface inputs (lighting, fog or unrecognized interpolators): {UnreadableInputs.Describe(lanes, IsSurfaceLeaf)}.");
		}
	}

	private bool TryRemoveFactor(SgExpression value, SgExpression factor, [NotNullWhen(true)] out SgExpression? rest)
	{
		rest = null;
		if (value.Op != SgOp.Multiply)
		{
			return false;
		}
		List<SgExpression> factors = [.. value.Children];
		if (!factors.Remove(factor))
		{
			return false;
		}
		rest = factory.Multiply(factors);
		return true;
	}

	private readonly Dictionary<SgExpression, bool> surface = [];

	/// <summary>
	/// <see cref="SgExpressionQueries.IsSurfaceOnly"/>, memoized per node because forward passes are large and the
	/// recognizers ask about many overlapping subtrees.
	/// </summary>
	private bool IsSurface(SgExpression expression)
	{
		if (surface.TryGetValue(expression, out bool known))
		{
			return known;
		}
		// Deep expressions throw a catchable exception here instead of overflowing the stack, which would end the export.
		RuntimeHelpers.EnsureSufficientExecutionStack();
		bool result = IsSurfaceLeaf(expression);
		if (result)
		{
			foreach (SgExpression child in expression.Children)
			{
				if (!IsSurface(child))
				{
					result = false;
					break;
				}
			}
		}
		surface[expression] = result;
		return result;
	}

	/// <summary>
	/// The part of <see cref="IsSurface"/> that looks at <paramref name="expression"/> alone, without its operands: whether a
	/// leaf is an input the surface may read, and whether a sample reads a texture property.
	/// </summary>
	private bool IsSurfaceLeaf(SgExpression expression)
	{
		return expression.Op switch
		{
			SgOp.Unknown => false,
			SgOp.Source => expression.Source.Kind switch
			{
				SgSourceKind.Interpolator or SgSourceKind.Attribute => false,
				SgSourceKind.Global => SgExpressionQueries.IsSurfaceGlobal(expression.Source.Name)
					|| (settings.Kind == GraphTargetKind.UniversalUnlit && PipelineGlobals.IsKnown(expression.Source.Name))
					|| (settings.HighDefinition is not null && expression.Source.Name is "unity_ObjectToWorld" or "unity_WorldToObject"),
				_ => true,
			},
			SgOp.Sample when !textureNames.Contains(expression.Texture!.Name) => false,
			_ => true,
		};
	}

	private static bool IsSemanticLeaf(SgExpression expression, string name, int component)
	{
		return expression.Op == SgOp.Source && expression.Source.Kind == SgSourceKind.Semantic
			&& string.Equals(expression.Source.Name, name, StringComparison.Ordinal) && expression.Source.Component == component;
	}

	private static bool IsSemantic(IReadOnlyList<SgExpression> lanes, string name)
	{
		for (int i = 0; i < lanes.Count; i++)
		{
			if (!IsSemanticLeaf(lanes[i], name, i))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Turns the vertex attribute leaves of a vertex program value into the graph inputs they stand for.
	/// </summary>
	private SgExpression ToGraphInputs(SgExpression expression)
	{
		return factory.Rewrite(expression, e => e.Op == SgOp.Source && e.Source.Kind == SgSourceKind.Attribute
			? factory.Source(InterpolatorClassifier.FromAttribute(e.Source))
			: null);
	}
}
