using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates GLSL built-in variables (gl_Position, gl_FragCoord and so on) to entry point members and parameters.
/// </summary>
/// <remarks>
/// The member and parameter names follow the naming of the Direct3D output (<c>positionCS</c>, <c>vertexID</c>, <c>facing</c>).
/// GLSL declares gl_VertexID, gl_InstanceID and gl_SampleID as int, while the HLSL system values are uint, so reads convert.
/// gl_FragCoord.w is 1/w in GLSL and w in Direct3D; the fragment entry builds a GLSL-style value once (<see cref="FragCoordLocal"/>).
/// The multiview index becomes the variable of Unity's multiview declaration (<see cref="MultiviewDeclaration"/>).
/// </remarks>
internal static class GlesBuiltinVariables
{
	/// <summary>
	/// The name of the vertex input struct parameter.
	/// </summary>
	public const string VertexInput = "v";

	/// <summary>
	/// The name of the output struct variable in both entry points.
	/// </summary>
	public const string Output = "o";

	/// <summary>
	/// The name of the fragment input struct parameter.
	/// </summary>
	public const string FragmentInput = "i";

	/// <summary>
	/// The local holding gl_FragCoord in GLSL convention.
	/// </summary>
	public const string FragCoordLocal = "fragCoord";

	/// <summary>
	/// The local standing in for gl_PointSize, which Direct3D 11 does not have.
	/// </summary>
	public const string PointSizeLocal = "pointSize";

	/// <summary>
	/// The member of the vertex output struct that holds the clip space position (SV_POSITION).
	/// </summary>
	public const string PositionMember = "positionCS";

	/// <summary>
	/// The vertex input member that holds the vertex index (SV_VertexID).
	/// </summary>
	public const string VertexIdMember = "vertexID";

	/// <summary>
	/// The vertex input member that holds the instance index (SV_InstanceID).
	/// </summary>
	public const string InstanceIdMember = "instanceID";

	/// <summary>
	/// The view index of a multiview program, as Unity's UNITY_DECLARE_MULTIVIEW declares it.
	/// </summary>
	public const string MultiviewViewId = "gl_ViewID";

	/// <summary>
	/// The declaration Unity's UNITY_DECLARE_MULTIVIEW macro makes: a constant buffer named OVR_multiview that HLSLcc turns back into
	/// <c>gl_ViewID_OVR</c> and <c>layout(num_views = N) in;</c>. Direct3D 11 has no multiview, so there the view index reads 0.
	/// </summary>
	public static HlslDeclaration MultiviewDeclaration(int views)
	{
		string count = string.Create(CultureInfo.InvariantCulture, $"numViews_{views}");
		return new HlslDeclaration(HlslDeclarationKind.ConstantBuffer, "OVR_multiview", $"cbuffer OVR_multiview\n{{\n\tuint {MultiviewViewId};\n\tuint {count};\n}};", ["OVR_multiview", MultiviewViewId, count]);
	}

	/// <summary>
	/// Whether a built-in variable that <see cref="TryTranslate"/> knows becomes part of the entry point: a member of its structs, one
	/// of its parameters or a local it declares. Only the multiview index is a global.
	/// </summary>
	public static bool IsEntryScoped(string name)
	{
		return name is not ("gl_ViewID_OVR" or "gl_ViewIndex" or "gl_WorkGroupSize");
	}

	/// <summary>
	/// The HLSL parameter names and semantics of the thread ID built-ins of compute kernels, in parameter order. A kernel whose
	/// source uses one of the names numbers its parameter, see <see cref="GlslStageTranslator.NameComputeParameters"/>.
	/// </summary>
	public static IReadOnlyList<(string Builtin, string Type, string Name, string Semantic)> ComputeParameters { get; } =
	[
		("gl_GlobalInvocationID", "uint3", "threadID", "SV_DispatchThreadID"),
		("gl_WorkGroupID", "uint3", "groupID", "SV_GroupID"),
		("gl_LocalInvocationID", "uint3", "groupThreadID", "SV_GroupThreadID"),
		("gl_LocalInvocationIndex", "uint", "groupIndex", "SV_GroupIndex"),
	];

	/// <summary>
	/// Translates a built-in variable of a compute kernel: a thread ID parameter of the kernel, or the thread group size.
	/// </summary>
	private static bool TryTranslateCompute(string name, GlesTranslationContext context, out HlslExpression expression)
	{
		if (string.Equals(name, "gl_WorkGroupSize", StringComparison.Ordinal) && context.LocalSize.Length == 3)
		{
			string size = string.Join(", ", context.LocalSize.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s}u")));
			expression = HlslExpression.Primary($"uint3({size})", GlslType.Vector(GlslBaseType.UInt, 3));
			return true;
		}
		foreach ((string builtin, string type, string parameter, string _) in ComputeParameters)
		{
			if (string.Equals(name, builtin, StringComparison.Ordinal))
			{
				context.BuiltinsUsed.Add(name);
				string hlslName = context.ComputeParameterNames.GetValueOrDefault(builtin, parameter);
				expression = HlslExpression.Primary(hlslName, string.Equals(type, "uint", StringComparison.Ordinal) ? GlslType.UInt : GlslType.Vector(GlslBaseType.UInt, 3));
				return true;
			}
		}
		expression = default;
		return false;
	}

	/// <summary>
	/// Translates a built-in variable, or returns false when <paramref name="name"/> is not one.
	/// </summary>
	public static bool TryTranslate(string name, GlesTranslationContext context, out HlslExpression expression)
	{
		if (context.Stage == GlesShaderStage.Compute)
		{
			return TryTranslateCompute(name, context, out expression);
		}
		bool vertex = context.Stage == GlesShaderStage.Vertex;
		(string? text, GlslType? type, int precedence) = name switch
		{
			"gl_Position" when vertex => ($"{Output}.{PositionMember}", GlslType.Vector(GlslBaseType.Float, 4), HlslPrecedence.Postfix),
			"gl_PointSize" when vertex => (PointSizeLocal, GlslType.Float, HlslPrecedence.Primary),
			"gl_VertexID" or "gl_VertexIndex" when vertex => ($"int({VertexInput}.{VertexIdMember})", GlslType.Int, HlslPrecedence.Primary),
			"gl_InstanceID" or "gl_InstanceIndex" when vertex => ($"int({VertexInput}.{InstanceIdMember})", GlslType.Int, HlslPrecedence.Primary),
			"gl_Layer" when vertex => ($"{Output}.rendertargetarrayindex", GlslType.Int, HlslPrecedence.Postfix),
			"gl_ViewportIndex" when vertex => ($"{Output}.viewportarrayindex", GlslType.Int, HlslPrecedence.Postfix),
			"gl_FragCoord" when !vertex => (FragCoordLocal, GlslType.Vector(GlslBaseType.Float, 4), HlslPrecedence.Primary),
			"gl_FrontFacing" when !vertex => ("facing", GlslType.Bool, HlslPrecedence.Primary),
			"gl_FragDepth" or "gl_FragDepthEXT" when !vertex => ($"{Output}.depth", GlslType.Float, HlslPrecedence.Postfix),
			"gl_FragColor" when !vertex => ($"{Output}.{Hlsl.Naming.HlslInterfaceNames.FragmentOutput("SV_Target", 0)}", GlslType.Vector(GlslBaseType.Float, 4), HlslPrecedence.Postfix),
			"gl_SampleID" when !vertex => ("int(sampleindex)", GlslType.Int, HlslPrecedence.Primary),
			"gl_PrimitiveID" when !vertex => ("int(primitiveid)", GlslType.Int, HlslPrecedence.Primary),
			"gl_Layer" when !vertex => ("int(rendertargetarrayindex)", GlslType.Int, HlslPrecedence.Primary),
			"gl_ViewID_OVR" or "gl_ViewIndex" => (MultiviewViewId, GlslType.UInt, HlslPrecedence.Primary),
			"gl_LastFragColorARM" when !vertex => (GlesFramebufferFetch.Load(0, GlslType.Vector(GlslBaseType.Float, 4)), GlslType.Vector(GlslBaseType.Float, 4), HlslPrecedence.Postfix),
			_ => ((string?)null, (GlslType?)null, 0),
		};
		if (text is null || type is null)
		{
			expression = default;
			return false;
		}
		context.BuiltinsUsed.Add(name);
		if (name == "gl_LastFragColorARM")
		{
			context.FramebufferInputs[0] = GlslBaseType.Float;
		}
		if (name is "gl_SampleID" or "gl_Layer" or "gl_ViewportIndex")
		{
			context.NeedsShaderModel5 = true;
		}
		if (name == "gl_PointSize")
		{
			context.AddIssue("gl_PointSize has no Direct3D 11 equivalent and is ignored.");
		}
		expression = new HlslExpression(text, precedence, type);
		return true;
	}
}
