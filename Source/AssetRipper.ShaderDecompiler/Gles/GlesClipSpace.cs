using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Restores the clip space conventions Unity compiled into a GLSL vertex stage as constants, for the APIs that use other ones.
/// </summary>
/// <remarks>
/// <para>
/// Unity compiles GLSL with OpenGL's clip space: depth from -w (near) to w (far) and texture coordinates with the origin at the
/// bottom. Direct3D, Vulkan and Metal use reversed depth from w (near) to 0 (far) and the origin at the top. Positions computed with
/// Unity's matrices follow the API on their own, because Unity sets the matrices per API. Constants do not: the fullscreen triangle of
/// Unity's blit and post-processing shaders is drawn at depth <c>UNITY_NEAR_CLIP_VALUE</c>, which is -1 in GLSL, outside the depth
/// range of the other APIs, where the triangle would be clipped away.
/// </para>
/// <para>
/// When every write of the position's depth is the constant -1 or 1, OpenGL's near and far plane, the vertex entry returns through
/// <see cref="HelperName"/>, which maps the depth from OpenGL's range to reversed depth (near -1 becomes 1 and far 1 becomes 0, the values
/// <c>UNITY_NEAR_CLIP_VALUE</c> and <c>UNITY_RAW_FAR_CLIP_VALUE</c> have there). Other constants, such as the depth 0 that shaders
/// written for every API use, are inside every API's range and stay as they are. When the stage also has no vertex inputs and its position comes from the vertex index,
/// it is a fullscreen triangle whose texture coordinates were computed without <c>UNITY_UV_STARTS_AT_TOP</c>'s flip; flipping the
/// position vertically instead gives every pixel the coordinates the flip would. That reverses the triangle's winding, so it is only
/// done for passes that cull nothing (<c>Cull Off</c>, as Unity's blit and post-processing passes have). Positions a fullscreen pass
/// reconstructs from its texture coordinates keep OpenGL's convention either way. The helper leaves OpenGL targets unchanged, so
/// Unity's own OpenGL compilation of the output still gets the original program.
/// </para>
/// </remarks>
internal static class GlesClipSpace
{
	/// <summary>
	/// The helper the vertex entry returns through.
	/// </summary>
	public const string HelperName = "glsl_toApiClipSpace";

	/// <summary>
	/// The condition under which Unity compiles for OpenGL, where the program's own conventions apply.
	/// </summary>
	private const string OpenGLCondition = "defined(SHADER_API_GLES) || defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE) || defined(SHADER_API_OPENGL)";

	/// <summary>
	/// What the vertex stage needs.
	/// </summary>
	public enum Conversion
	{
		/// <summary>
		/// Nothing: the position follows Unity's matrices or does not have a constant depth.
		/// </summary>
		None,
		/// <summary>
		/// The constant depth is mapped to reversed depth.
		/// </summary>
		Depth,
		/// <summary>
		/// A fullscreen triangle: the constant depth is mapped and the position flipped vertically.
		/// </summary>
		FullScreen,
	}

	/// <summary>
	/// Finds the conversion a vertex stage needs.
	/// </summary>
	/// <param name="vertex">The parsed vertex stage.</param>
	/// <param name="hasInputs">Whether the stage has vertex inputs.</param>
	/// <param name="usesVertexIndex">Whether the stage reads gl_VertexID or gl_VertexIndex.</param>
	/// <param name="cullsNothing">Whether the pass culls no faces. Flipping a triangle reverses its winding, so a fullscreen triangle of a
	/// pass that culls is only converted in depth.</param>
	public static Conversion Analyze(GlslTranslationUnit vertex, bool hasInputs, bool usesVertexIndex, bool cullsNothing)
	{
		List<GlslAssignmentExpression> writes = [];
		foreach (GlslFunctionDefinition function in vertex.Declarations.OfType<GlslFunctionDefinition>())
		{
			CollectPositionWrites(function.Body, writes);
		}
		bool anyDepth = false;
		foreach (GlslAssignmentExpression write in writes)
		{
			switch (GetDepth(write))
			{
				case DepthWrite.Constant:
					anyDepth = true;
					break;
				case DepthWrite.Other:
					return Conversion.None;
			}
		}
		if (!anyDepth)
		{
			return Conversion.None;
		}
		return !hasInputs && usesVertexIndex && cullsNothing ? Conversion.FullScreen : Conversion.Depth;
	}

	/// <summary>
	/// The helper for <paramref name="conversion"/>, which takes and returns the vertex output struct.
	/// </summary>
	public static string Helper(Conversion conversion, string outputType, string positionMember)
	{
		string flip = conversion == Conversion.FullScreen
			? $"\n\t// A fullscreen triangle: its texture coordinates follow OpenGL's bottom origin.\n\to.{positionMember}.y = -o.{positionMember}.y;"
			: string.Empty;
		return $$"""
			{{outputType}} {{HelperName}}({{outputType}} o)
			{
			#if !({{OpenGLCondition}})
				// OpenGL depth from -w (near) to w (far) becomes reversed depth from w (near) to 0 (far).
				o.{{positionMember}}.z = (o.{{positionMember}}.w - o.{{positionMember}}.z) * 0.5;{{flip}}
			#endif
				return o;
			}
			""";
	}

	private enum DepthWrite
	{
		None,
		Constant,
		Other,
	}

	/// <summary>
	/// Whether a write of gl_Position writes its depth, and whether as a constant.
	/// </summary>
	private static DepthWrite GetDepth(GlslAssignmentExpression write)
	{
		string swizzle = write.Target is GlslMemberExpression member ? member.Member : "xyzw";
		int depth = swizzle.IndexOfAny(['z', 'b', 'p']);
		if (depth < 0)
		{
			return DepthWrite.None;
		}
		if (write.Operator != "=")
		{
			return DepthWrite.Other;
		}
		GlslExpression? component = write.Value switch
		{
			GlslLiteralExpression literal when swizzle.Length == 1 => literal,
			GlslCallExpression { IsArrayConstructor: false } constructor when constructor.Arguments.Count == swizzle.Length
				&& constructor.Callee is "vec2" or "vec3" or "vec4" => constructor.Arguments[depth],
			_ => null,
		};
		return TryEvaluate(component, out double value) && Math.Abs(value) == 1 ? DepthWrite.Constant : DepthWrite.Other;
	}

	/// <summary>
	/// Evaluates a literal with an optional sign.
	/// </summary>
	private static bool TryEvaluate(GlslExpression? expression, out double value)
	{
		switch (expression)
		{
			case GlslLiteralExpression literal:
				return double.TryParse(literal.Text.TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
			case GlslUnaryExpression { Operator: "-", IsPostfix: false } negation when TryEvaluate(negation.Operand, out double operand):
				value = -operand;
				return true;
			case GlslUnaryExpression { Operator: "+", IsPostfix: false } plus:
				return TryEvaluate(plus.Operand, out value);
			default:
				value = 0;
				return false;
		}
	}

	private static void CollectPositionWrites(GlslStatement? statement, List<GlslAssignmentExpression> writes)
	{
		switch (statement)
		{
			case GlslBlockStatement block:
				foreach (GlslStatement inner in block.Statements)
				{
					CollectPositionWrites(inner, writes);
				}
				break;
			case GlslExpressionStatement { Expression: GlslAssignmentExpression assignment } when IsPosition(assignment.Target):
				writes.Add(assignment);
				break;
			case GlslIfStatement conditional:
				CollectPositionWrites(conditional.Then, writes);
				CollectPositionWrites(conditional.Else, writes);
				break;
			case GlslForStatement loop:
				CollectPositionWrites(loop.Body, writes);
				break;
			case GlslWhileStatement loop:
				CollectPositionWrites(loop.Body, writes);
				break;
			case GlslDoWhileStatement loop:
				CollectPositionWrites(loop.Body, writes);
				break;
			case GlslSwitchStatement switchStatement:
				foreach (GlslStatement inner in switchStatement.Body)
				{
					CollectPositionWrites(inner, writes);
				}
				break;
		}
	}

	private static bool IsPosition(GlslExpression target)
	{
		return target is GlslIdentifierExpression { Name: "gl_Position" } or GlslMemberExpression { Target: GlslIdentifierExpression { Name: "gl_Position" } };
	}
}
