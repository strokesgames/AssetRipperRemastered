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
/// When every write of the position's depth is the constant -1 or 1 (with w 1, OpenGL's near and far plane), the vertex entry returns
/// through <see cref="HelperName"/>, which maps the depth from OpenGL's range to reversed depth (near -1 becomes 1 and far 1 becomes 0,
/// the values <c>UNITY_NEAR_CLIP_VALUE</c> and <c>UNITY_RAW_FAR_CLIP_VALUE</c> have there), so the program keeps the depth it has on
/// OpenGL. A shader that writes 1 for every API, such as URP's lens flares, therefore stays at the far plane, where Direct3D's own
/// compilation of it draws at the near plane; those passes test depth with <c>ZTest Always</c>. Other constants, such as the depth 0
/// that shaders written for every API use, are inside every API's range and stay as they are.
/// </para>
/// <para>
/// When the stage also has no vertex inputs and the x and y of its position come from the vertex index alone
/// (<see cref="GlslVertexIndexPosition"/>), it is Unity's fullscreen triangle or quad, whose texture coordinates were computed without
/// <c>UNITY_UV_STARTS_AT_TOP</c>'s flip; flipping the position vertically instead gives every pixel the coordinates the flip would. A
/// quad that uniforms place, such as a lens flare, keeps its position. The flip reverses the triangle's winding, so it is only done for
/// passes that cull nothing (<c>Cull Off</c>, as Unity's blit and post-processing passes have). Positions a fullscreen pass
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
		/// A fullscreen triangle or quad made from the vertex index: the constant depth is mapped and the position flipped vertically.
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
		return !hasInputs && usesVertexIndex && cullsNothing && GlslVertexIndexPosition.IsComputedFromVertexIndex(vertex) ? Conversion.FullScreen : Conversion.Depth;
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
		GlslExpression? component = swizzle.Length == 1 ? write.Value : FindComponent(write.Value, depth, swizzle.Length);
		return TryEvaluate(component, out double value) && Math.Abs(value) == 1 ? DepthWrite.Constant : DepthWrite.Other;
	}

	/// <summary>
	/// Finds the scalar argument that gives component <paramref name="index"/> of a vector constructor, such as the -1.0 of SPIRV-Cross's
	/// <c>vec4(xy, -1.0, 1.0)</c>, or null.
	/// </summary>
	/// <remarks>
	/// The arguments are counted from the first one while their sizes are known, and otherwise from the last one, which finds the depth
	/// after an xy argument of unknown size.
	/// </remarks>
	/// <param name="value">The assigned value.</param>
	/// <param name="index">The component.</param>
	/// <param name="count">The number of components the value has.</param>
	private static GlslExpression? FindComponent(GlslExpression value, int index, int count)
	{
		if (value is not GlslCallExpression { IsArrayConstructor: false } constructor || GetComponentCount(constructor) != count || count < 2)
		{
			return null;
		}
		if (constructor.Arguments is [GlslExpression single] && GetComponentCount(single) == 1)
		{
			// A vector made of one scalar repeats it.
			return single;
		}
		int offset = 0;
		foreach (GlslExpression argument in constructor.Arguments)
		{
			int size = GetComponentCount(argument);
			if (size == 0)
			{
				break;
			}
			if (index < offset + size)
			{
				return size == 1 ? argument : FindComponent(argument, index - offset, size);
			}
			offset += size;
		}
		offset = count;
		for (int i = constructor.Arguments.Count - 1; i >= 0; i--)
		{
			GlslExpression argument = constructor.Arguments[i];
			int size = GetComponentCount(argument);
			if (size == 0)
			{
				return null;
			}
			offset -= size;
			if (index >= offset)
			{
				return size == 1 ? argument : FindComponent(argument, index - offset, size);
			}
		}
		return null;
	}

	/// <summary>
	/// The number of components of an expression whose size shows in its syntax (a literal, a constructor, a swizzle), or 0.
	/// </summary>
	private static int GetComponentCount(GlslExpression expression)
	{
		switch (expression)
		{
			case GlslLiteralExpression:
				return 1;
			case GlslUnaryExpression { Operator: "-" or "+", IsPostfix: false } unary:
				return GetComponentCount(unary.Operand);
			case GlslCallExpression { IsArrayConstructor: false, Callee: "float" or "int" or "uint" or "bool" or "double" }:
				return 1;
			case GlslCallExpression { IsArrayConstructor: false } call when call.Callee.Length >= 4 && call.Callee[^1] is >= '2' and <= '4'
				&& call.Callee[..^1] is "vec" or "ivec" or "uvec" or "bvec" or "dvec":
				return call.Callee[^1] - '0';
			case GlslMemberExpression member when member.Member.Length <= 4 && member.Member.All(c => "xyzwrgbastpq".Contains(c)):
				return member.Member.Length;
			default:
				return 0;
		}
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
