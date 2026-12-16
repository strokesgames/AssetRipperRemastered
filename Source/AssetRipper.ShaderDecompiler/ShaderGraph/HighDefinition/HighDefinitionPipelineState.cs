using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using System.Runtime.CompilerServices;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;

/// <summary>
/// Resolves the pipeline state that HDRP's generated passes test at run time, so that what remains is what the graph computes for
/// an ordinary camera, and recognizes HDRP's camera-relative graph inputs.
/// </summary>
/// <remarks>
/// <para>
/// HDRP's passes branch on pipeline values that no graph sets: decals (<c>_EnableDecals</c>), off-screen rendering, recursive
/// ray tracing, the indirect diffuse and reflection modes, light probe proxy volumes, light layers and the projection type. They are
/// replaced with the values of an ordinary perspective camera without decals, which removes the decal branch from the surface
/// values; comparisons and selections that become constant are folded. The material properties HDRP adds (such as
/// <c>_BlendMode</c>) are replaced with their defaults, which are the graph's target settings, except the double-sided
/// constants, which are those of a front face, because HDRP applies the double-sided normal mode around the graph.
/// </para>
/// <para>
/// HDRP computes positions relative to the camera, so its Position node in Object space is the world-to-object transform of the
/// relative position plus the camera position, and its View Direction is the normalized difference between the view matrix's
/// position and the relative position. Both are replaced with the graph inputs they stand for.
/// </para>
/// </remarks>
internal sealed class HighDefinitionPipelineState
{
	/// <summary>
	/// Pipeline values and the values of an ordinary camera without decals, by name and component (-1 for every component).
	/// </summary>
	private static readonly Dictionary<(string Name, int Component), float> PipelineValues = new()
	{
		[("_EnableDecals", -1)] = 0,
		[("_OffScreenRendering", -1)] = 0,
		[("_EnableRecursiveRayTracing", -1)] = 0,
		[("_IndirectDiffuseMode", -1)] = 0,
		[("_ReflectionsMode", -1)] = 0,
		[("_EnableLightLayers", -1)] = 0,
		[("_EnableSSRefraction", -1)] = 0,
		[("unity_ProbeVolumeParams", 0)] = 0,
		// A perspective projection: IsPerspectiveProjection() tests _ProjMatrix._m33 == 0.
		[("_ProjMatrix", 15)] = 0,
		// The double-sided normal mode's constants as for a front face, the None mode: HDRP flips or mirrors the normal of back faces
		// with them (ApplyDoubleSidedFlipOrMirror, GetNormalWS) before and after the graph, as the graph's Double-Sided Mode setting
		// asks, so the graph itself computes the values of a front face.
		[("_DoubleSidedConstants", 0)] = 1,
		[("_DoubleSidedConstants", 1)] = 1,
		[("_DoubleSidedConstants", 2)] = 1,
	};

	private readonly SgExpressionFactory factory;
	private readonly IReadOnlyDictionary<string, float[]> materialDefaults;
	private readonly Dictionary<SgExpression, SgExpression> cache = [];
	private readonly Dictionary<SgExpression, SgExpression> inputs = [];
	private readonly SgExpression viewLengthInverse;
	private readonly SgExpression[] viewVector;
	private readonly SgExpression normalLengthInverse;
	private readonly SgExpression normalRenormalization;
	private readonly SgExpression[] normal;

	/// <summary>
	/// Creates the resolver.
	/// </summary>
	/// <param name="factory">The factory the programs were evaluated with.</param>
	/// <param name="materialDefaults">The defaults of the material properties HDRP adds, by name: the four components of the default.</param>
	public HighDefinitionPipelineState(SgExpressionFactory factory, IReadOnlyDictionary<string, float[]> materialDefaults)
	{
		this.factory = factory;
		this.materialDefaults = materialDefaults;
		foreach (string camera in CameraRelativePositions.CameraNames)
		{
			for (int row = 0; row < 3; row++)
			{
				// TransformWorldToObject(GetAbsolutePositionWS(positionRWS)): W[row] . (P + camera) + W[row][3], distributed.
				List<SgExpression> terms = [];
				for (int k = 0; k < 3; k++)
				{
					SgExpression w = Global("unity_WorldToObject", row * 4 + k);
					terms.Add(factory.Multiply(w, Semantic(SgSource.PositionWorld, k)));
					terms.Add(factory.Multiply(w, Global(camera, k)));
				}
				terms.Add(Global("unity_WorldToObject", row * 4 + 3));
				inputs[factory.Add(terms)] = Semantic(SgSource.PositionObject, row);
			}
		}
		for (int row = 0; row < 3; row++)
		{
			// The vertex stage's TransformObjectToWorld of the mesh position: relative to the camera it is the World position
			// input; without the camera it is the absolute world position, the World position plus the camera position.
			List<SgExpression> terms = [];
			for (int k = 0; k < 3; k++)
			{
				terms.Add(factory.Multiply(Global("unity_ObjectToWorld", row * 4 + k), factory.Source(new SgSource(SgSourceKind.Attribute, "POSITION", k))));
			}
			terms.Add(Global("unity_ObjectToWorld", row * 4 + 3));
			SgExpression world = Semantic(SgSource.PositionWorld, row);
			inputs[factory.Add(terms)] = factory.Add(world, Global(CameraPosition, row));
			foreach (string camera in CameraRelativePositions.CameraNames)
			{
				inputs[factory.Add([.. terms, factory.Negate(Global(camera, row))])] = world;
			}
		}

		viewVector = [.. Enumerable.Range(0, 3).Select(ViewVector)];
		viewLengthInverse = factory.Unary(SgOp.ReciprocalSquareRoot, factory.Add(viewVector.Select(v => factory.Multiply(v, v))));
		normal = [.. Enumerable.Range(0, 3).Select(c => Semantic(SgSource.NormalWorld, c))];
		// HDRP renormalizes the interpolated normal with 1 / max(length, FLT_MIN), and the Normal Vector node normalizes that again.
		normalRenormalization = factory.Unary(SgOp.Reciprocal, factory.MinMax(true,
			factory.Unary(SgOp.SquareRoot, factory.Add(normal.Select(n => factory.Multiply(n, n)))), factory.Constant(1.1754944E-38f)));
		normalLengthInverse = factory.Unary(SgOp.ReciprocalSquareRoot, factory.Add(normal.Select(n => factory.Multiply(n, n, normalRenormalization, normalRenormalization))));
	}

	/// <summary>
	/// HDRP's name for the absolute camera position, which its <c>_WorldSpaceCameraPos</c> macro and Camera node read.
	/// </summary>
	private const string CameraPosition = "_WorldSpaceCameraPos";

	/// <summary>
	/// Resolves the pipeline state in every output and discard condition of <paramref name="evaluation"/>.
	/// </summary>
	public void Apply(ProgramEvaluation? evaluation)
	{
		if (evaluation is null)
		{
			return;
		}
		foreach (SgExpression?[] lanes in evaluation.Outputs.Values)
		{
			for (int i = 0; i < lanes.Length; i++)
			{
				if (lanes[i] is { } lane)
				{
					lanes[i] = Simplify(lane);
				}
			}
		}
		for (int i = 0; i < evaluation.Discards.Count; i++)
		{
			if (evaluation.Discards[i] is { } condition)
			{
				evaluation.Discards[i] = Simplify(condition);
			}
		}
		// A discard whose condition became false never happens.
		evaluation.Discards.RemoveAll(d => d is not null && TryEvaluate(d, out bool happens) && !happens);
	}

	/// <summary>
	/// <paramref name="expression"/> with the pipeline state resolved and the camera-relative inputs recognized.
	/// </summary>
	public SgExpression Simplify(SgExpression expression)
	{
		if (cache.TryGetValue(expression, out SgExpression? done))
		{
			return done;
		}
		RuntimeHelpers.EnsureSufficientExecutionStack();
		SgExpression result;
		if (expression.Op == SgOp.Source)
		{
			result = Substitute(expression) ?? expression;
		}
		else if (expression.Children.Length == 0)
		{
			result = expression;
		}
		else
		{
			SgExpression[] children = new SgExpression[expression.Children.Length];
			bool changed = false;
			for (int i = 0; i < children.Length; i++)
			{
				children[i] = Simplify(expression.Children[i]);
				changed |= !ReferenceEquals(children[i], expression.Children[i]);
			}
			if (expression.Op == SgOp.Select && TryEvaluate(children[0], out bool condition))
			{
				result = condition ? children[1] : children[2];
			}
			else
			{
				result = changed ? factory.Rebuild(expression, children) : expression;
				result = Recognize(result) ?? result;
			}
		}
		cache[expression] = result;
		return result;
	}

	/// <summary>
	/// The value of a boolean whose operands are all constant.
	/// </summary>
	public static bool TryEvaluate(SgExpression condition, out bool value)
	{
		value = false;
		switch (condition.Op)
		{
			case SgOp.Not:
				if (TryEvaluate(condition.Children[0], out bool inner))
				{
					value = !inner;
					return true;
				}
				return false;
			case SgOp.And:
			case SgOp.Or:
				{
					bool or = condition.Op == SgOp.Or;
					bool leftKnown = TryEvaluate(condition.Children[0], out bool left);
					bool rightKnown = TryEvaluate(condition.Children[1], out bool right);
					// One operand decides the result when it is false for and, or true for or.
					if ((leftKnown && left == or) || (rightKnown && right == or))
					{
						value = or;
						return true;
					}
					if (leftKnown && rightKnown)
					{
						value = or ? left || right : left && right;
						return true;
					}
					return false;
				}
			case SgOp.Compare:
				return TryCompare(condition, out value);
			default:
				return false;
		}
	}

	private static bool TryCompare(SgExpression comparison, out bool value)
	{
		value = false;
		SgExpression a = comparison.Children[0];
		SgExpression b = comparison.Children[1];
		if (comparison.IsIntegerComparison)
		{
			if (!SgIntegerOps.TryGetBits(a, out uint left) || !SgIntegerOps.TryGetBits(b, out uint right))
			{
				return false;
			}
			int order = comparison.IsUnsignedComparison ? left.CompareTo(right) : unchecked((int)left).CompareTo(unchecked((int)right));
			value = Holds(comparison.Relation, order);
			return true;
		}
		if (a.Op != SgOp.Constant || b.Op != SgOp.Constant)
		{
			return false;
		}
		float x = a.Value;
		float y = b.Value;
		value = comparison.Relation switch
		{
			SgCompare.Equal => x == y,
			SgCompare.NotEqual => x != y,
			SgCompare.Less => x < y,
			SgCompare.LessEqual => x <= y,
			SgCompare.Greater => x > y,
			_ => x >= y,
		};
		return true;
	}

	private static bool Holds(SgCompare relation, int order)
	{
		return relation switch
		{
			SgCompare.Equal => order == 0,
			SgCompare.NotEqual => order != 0,
			SgCompare.Less => order < 0,
			SgCompare.LessEqual => order <= 0,
			SgCompare.Greater => order > 0,
			_ => order >= 0,
		};
	}

	private SgExpression? Substitute(SgExpression leaf)
	{
		SgSource source = leaf.Source;
		if (source.Kind is not (SgSourceKind.Global or SgSourceKind.Property))
		{
			return null;
		}
		if (PipelineValues.TryGetValue((source.Name, source.Component), out float value) || PipelineValues.TryGetValue((source.Name, -1), out value))
		{
			return factory.Constant(value);
		}
		if (source.Kind == SgSourceKind.Global && source.Name == "_WorldSpaceCameraPos_Internal" && source.Component < 3)
		{
			// HDRP 14 defines _WorldSpaceCameraPos as _WorldSpaceCameraPos_Internal.xyz.
			return Global(CameraPosition, source.Component);
		}
		return materialDefaults.TryGetValue(source.Name, out float[]? material) && source.Component >= 0 && source.Component < material.Length
			? factory.Constant(material[source.Component])
			: null;
	}

	/// <summary>
	/// The graph input <paramref name="expression"/> stands for: the object space position, or the view direction.
	/// </summary>
	private SgExpression? Recognize(SgExpression expression)
	{
		if (inputs.TryGetValue(expression, out SgExpression? input))
		{
			return input;
		}
		if (expression.Op != SgOp.Multiply || !expression.Children.Any(c => c.Op == SgOp.ReciprocalSquareRoot))
		{
			return null;
		}
		if (RecognizeInProduct(expression) is { } product)
		{
			return product;
		}
		SgExpression vector = SgExpressionQueries.StripNormalization(expression, factory);
		for (int component = 0; component < 3; component++)
		{
			if (ReferenceEquals(vector, ViewVector(component)) && ReadsOnlyViewVector(expression.Children.First(c => c.Op == SgOp.ReciprocalSquareRoot)))
			{
				return Semantic(SgSource.ViewDirectionWorld, component);
			}
		}
		return null;
	}

	/// <summary>
	/// Replaces the normalized view vector and the normalized normal inside a product, where the factory flattened their factors
	/// together with those of other values (as in <c>dot(normal, view)</c>): the inverse length and one component of the vector
	/// become the input's component.
	/// </summary>
	private SgExpression? RecognizeInProduct(SgExpression product)
	{
		List<SgExpression> factors = [.. product.Children];
		bool changed = false;
		if (factors.Remove(viewLengthInverse))
		{
			int[] components = [.. Enumerable.Range(0, 3).Where(c => factors.Contains(viewVector[c]))];
			if (components.Length == 1 && factors.Count(f => ReferenceEquals(f, viewVector[components[0]])) == 1)
			{
				factors.Remove(viewVector[components[0]]);
				factors.Add(Semantic(SgSource.ViewDirectionWorld, components[0]));
				changed = true;
			}
			else
			{
				factors.Add(viewLengthInverse);
			}
		}
		if (factors.Remove(normalLengthInverse))
		{
			int[] components = [.. Enumerable.Range(0, 3).Where(c => factors.Contains(normal[c]))];
			if (components.Length == 1 && factors.Count(f => ReferenceEquals(f, normal[components[0]])) == 1 && factors.Remove(normalRenormalization))
			{
				factors.Remove(normal[components[0]]);
				factors.Add(Semantic(SgSource.NormalWorld, components[0]));
				changed = true;
			}
			else
			{
				factors.Add(normalLengthInverse);
			}
		}
		return changed ? factory.Multiply(factors) : null;
	}

	/// <summary>
	/// Component <paramref name="component"/> of the camera-relative view vector: the view matrix's position minus the position.
	/// </summary>
	private SgExpression ViewVector(int component)
	{
		return factory.Subtract(Global("_InvViewMatrix", component * 4 + 3), Semantic(SgSource.PositionWorld, component));
	}

	private static bool ReadsOnlyViewVector(SgExpression expression)
	{
		return SgExpressionQueries.Sources(expression).All(s =>
			(s.Kind == SgSourceKind.Global && s.Name == "_InvViewMatrix") || (s.Kind == SgSourceKind.Semantic && s.Name == SgSource.PositionWorld));
	}

	private SgExpression Global(string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Global, name, component));
	}

	private SgExpression Semantic(string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Semantic, name, component));
	}
}
