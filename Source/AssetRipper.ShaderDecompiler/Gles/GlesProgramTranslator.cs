using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates a Unity GLSL program (both stages) to HLSL with <c>vert</c> and <c>frag</c> entry points.
/// </summary>
/// <remarks>
/// <para>
/// Each stage is preprocessed with its stage macro, parsed and translated by <see cref="GlslStageTranslator"/>. The stages are linked
/// through one <c>v2f</c> struct whose members carry the semantics recovered from the varying names, so the vertex outputs and fragment
/// inputs match as they did in the original Direct3D program. Vertex inputs go to <c>appdata</c> and fragment outputs to <c>fout</c>.
/// </para>
/// <para>
/// GLSL compile-time conventions stay baked into the code: Unity compiled it with UNITY_REVERSED_Z 0, UNITY_UV_STARTS_AT_TOP 0 and a
/// near clip value of -1, so code that depends on them (depth, shadow and screen-space UV code) can differ from the Direct3D original.
/// </para>
/// </remarks>
internal static class GlesProgramTranslator
{
	private const string AppDataName = "appdata";
	private const string VertexToFragmentName = "v2f";
	private const string FragmentOutputName = "fout";

	private static readonly string[] OtherStages = ["GEOMETRY", "HULL", "DOMAIN"];

	/// <summary>
	/// Translates a program whose stages are both in <paramref name="source"/>, in #ifdef VERTEX and #ifdef FRAGMENT sections.
	/// </summary>
	/// <exception cref="GlslTranslationException">The program cannot be translated.</exception>
	public static GlesTranslatedProgram Translate(string source)
	{
		return Translate(source, source);
	}

	/// <summary>
	/// Translates a program whose vertex and fragment stages may come from separate texts.
	/// </summary>
	/// <exception cref="GlslTranslationException">The program cannot be translated.</exception>
	/// <param name="vertexSource">The text holding the vertex stage.</param>
	/// <param name="fragmentSource">The text holding the fragment stage.</param>
	/// <param name="options">What Unity's metadata tells about the program, or null for nothing.</param>
	public static GlesTranslatedProgram Translate(string vertexSource, string fragmentSource, GlesTranslationOptions? options = null)
	{
		options ??= GlesTranslationOptions.None;
		GlesTranslatedProgram program = new();
		foreach (string stage in OtherStages)
		{
			if (vertexSource.Contains($"#ifdef {stage}", StringComparison.Ordinal))
			{
				program.UnsupportedStages.Add(stage[0] + stage[1..].ToLowerInvariant());
			}
		}

		GlslPreprocessorResult vertexText = GlslPreprocessor.Process(vertexSource, ["VERTEX"]);
		GlslPreprocessorResult fragmentText = GlslPreprocessor.Process(fragmentSource, ["FRAGMENT"]);
		(vertexText, fragmentText) = GlslLegacyBuiltins.Apply(vertexText, fragmentText);
		program.GlslVersion = vertexText.IsEs && vertexText.Version != 100
			? string.Create(CultureInfo.InvariantCulture, $"{vertexText.Version} es")
			: vertexText.Version.ToString(CultureInfo.InvariantCulture);
		GlslTranslationUnit vertexUnit = GlslParser.Parse(vertexText.Text);
		GlslTranslationUnit fragmentUnit = GlslParser.Parse(fragmentText.Text);
		GlslStageTranslator vertex = new(GlesShaderStage.Vertex, vertexUnit, null, options);
		GlslStageTranslator fragment = new(GlesShaderStage.Fragment, fragmentUnit, null, options);
		if (!vertex.HasMain)
		{
			throw new GlslTranslationException("The program has no vertex stage.");
		}
		if (!fragment.HasMain)
		{
			throw new GlslTranslationException("The program has no fragment stage.");
		}

		Dictionary<string, string> vertexMembers = new(StringComparer.Ordinal);
		Dictionary<string, string> fragmentMembers = new(StringComparer.Ordinal);
		List<GlesStructMember> appData = BuildInputs(vertex, vertexMembers, program.VertexIssues);
		List<GlesStructMember> varyings = BuildVaryings(vertex, fragment, vertexMembers, fragmentMembers);
		List<(string Target, bool Declare, int Index, GlslType Type)> fetches = [];
		List<GlesStructMember> fragmentOutputs = BuildOutputs(fragment, fragmentMembers, fetches);

		bool fragmentWrites = fragmentOutputs.Count > 0 || fragment.References("gl_FragColor") || fragment.References("gl_FragData")
			|| fragment.References("gl_FragDepth") || fragment.References("gl_FragDepthEXT");
		string fragmentReturn = fragmentWrites ? $"return {GlesBuiltinVariables.Output};" : "return;";

		GlesClipSpace.Conversion clipSpace = GlesClipSpace.Analyze(vertexUnit, vertex.Inputs.Count > 0, vertex.References("gl_VertexID") || vertex.References("gl_VertexIndex"), options.CullsNothing);
		string vertexReturn = clipSpace == GlesClipSpace.Conversion.None
			? $"return {GlesBuiltinVariables.Output};"
			: $"return {GlesClipSpace.HelperName}({GlesBuiltinVariables.Output});";
		GlesStageOutput vertexOutput = vertex.Translate(vertexMembers, vertexReturn);
		GlesStageOutput fragmentOutput = fragment.Translate(fragmentMembers, fragmentReturn);
		Dictionary<string, string> renames = FindConflictingFunctions(vertexOutput, fragmentOutput);
		if (renames.Count > 0)
		{
			GlslStageTranslator renamed = new(GlesShaderStage.Fragment, fragmentUnit, renames, options);
			fragmentOutput = renamed.Translate(fragmentMembers, fragmentReturn);
		}

		AddBuiltinMembers(vertexOutput, fragmentOutput, appData, varyings, fragmentOutputs, out List<GlesStructMember> fragmentParameters);
		MergeDeclarations(program.Declarations, vertexOutput.Declarations.Concat(fragmentOutput.Declarations));
		MergeDeclarations(program.Declarations, fetches.Select(f => GlesFramebufferFetch.Declaration(f.Index, f.Type.Base)));
		GlesUavRegisters.Fit(program.Declarations, CountRenderTargets(fragmentOutputs));

		StringBuilder code = new();
		WriteStruct(code, AppDataName, appData);
		WriteStruct(code, VertexToFragmentName, varyings);
		WriteStruct(code, FragmentOutputName, fragmentOutputs);
		if (clipSpace != GlesClipSpace.Conversion.None)
		{
			code.Append(GlesClipSpace.Helper(clipSpace, VertexToFragmentName, GlesBuiltinVariables.PositionMember)).Append("\n\n");
		}
		HashSet<string> written = new(StringComparer.Ordinal);
		foreach (string helper in vertexOutput.Helpers.Concat(fragmentOutput.Helpers))
		{
			if (written.Add(helper))
			{
				code.Append(helper).Append("\n\n");
			}
		}
		foreach ((string _, string text) in vertexOutput.Functions.Concat(fragmentOutput.Functions))
		{
			if (written.Add(text))
			{
				code.Append(text).Append("\n\n");
			}
		}
		WriteVertexEntry(code, appData.Count > 0, vertexOutput, vertexReturn);
		code.Append('\n');
		WriteFragmentEntry(code, fragmentOutputs.Count > 0, fragmentParameters, varyings, fetches, fragmentOutput);

		// HLSLcc's temporaries that only hold samples of one texture are named after it (see HlslTextLocalNamer).
		program.Code = HlslTextLocalNamer.Apply(code.ToString());
		program.VertexIssues.AddRange(vertexOutput.Issues);
		program.FragmentIssues.AddRange(fragmentOutput.Issues);
		program.NeedsShaderModel5 = vertexOutput.NeedsShaderModel5 || fragmentOutput.NeedsShaderModel5;
		return program;
	}

	private static List<GlesStructMember> BuildInputs(GlslStageTranslator vertex, Dictionary<string, string> members, List<string> issues)
	{
		List<GlesStructMember> result = [];
		HashSet<string> semantics = new(StringComparer.OrdinalIgnoreCase);
		int nextTexcoord = 0;
		foreach (GlesInterfaceVariable input in vertex.Inputs)
		{
			RejectArray(input);
			bool parsed = GlesSemantic.TryParse(input.Name, out GlesSemantic semantic);
			if (!parsed || semantics.Contains(semantic.Text))
			{
				string reason = parsed ? $"has the semantic {semantic.Text} of another input" : "has no recognizable semantic";
				semantic = AllocateTexcoord(semantics, ref nextTexcoord);
				// The semantic decides which mesh channel Unity binds, so a guessed one may read the wrong data.
				issues.Add($"The vertex input {input.Name} {reason}; it was given {semantic.Text}.");
			}
			semantics.Add(semantic.Text);
			// Vertex inputs are named the way Unity's shaders name them (positionOS, normalOS, uv0), as in the Direct3D output.
			string name = UniqueName(HlslInterfaceNames.VertexInput(semantic.Name, semantic.Index), result);
			result.Add(new GlesStructMember(name, input.Type.ToHlsl(), semantic.Text, string.Empty));
			members[input.Name] = $"{GlesBuiltinVariables.VertexInput}.{name}";
		}
		return result;
	}

	private static List<GlesStructMember> BuildVaryings(GlslStageTranslator vertex, GlslStageTranslator fragment, Dictionary<string, string> vertexMembers, Dictionary<string, string> fragmentMembers)
	{
		List<GlesStructMember> result = [new GlesStructMember(GlesBuiltinVariables.PositionMember, "float4", "SV_POSITION", string.Empty)];
		HashSet<string> semantics = new(["SV_POSITION"], StringComparer.OrdinalIgnoreCase);
		int nextTexcoord = 0;
		foreach (GlesInterfaceVariable variable in vertex.Outputs.Concat(fragment.Inputs))
		{
			if (fragmentMembers.ContainsKey(variable.Name))
			{
				// Declared by both stages: the vertex declaration already made the member for both.
				continue;
			}
			int count = Math.Max(variable.Type.ArrayLength, 1);
			if (!GlesSemantic.TryParse(variable.Name, out GlesSemantic semantic) || !AreFree(semantics, semantic, count))
			{
				semantic = AllocateTexcoord(semantics, ref nextTexcoord, count);
			}
			for (int element = 0; element < count; element++)
			{
				semantics.Add((semantic with { Index = semantic.Index + element }).Text);
			}
			GlesInterfaceVariable? fragmentDeclaration = fragment.Inputs.FirstOrDefault(i => string.Equals(i.Name, variable.Name, StringComparison.Ordinal));
			if (fragmentDeclaration is not null && fragmentDeclaration.Type.ArrayLength != variable.Type.ArrayLength)
			{
				throw new GlslTranslationException($"The stages declare the varying {variable.Name} as {variable.Type} and {fragmentDeclaration.Type}.");
			}
			string modifier = GetInterpolation((fragmentDeclaration ?? variable).Qualifiers, variable.Type);
			string name = UniqueName(semantic.MemberName, result);
			result.Add(new GlesStructMember(name, variable.Type.ToHlsl(), semantic.Text, modifier, variable.Type.IsArray ? variable.Type.ArrayLength : 0));
			vertexMembers[variable.Name] = $"{GlesBuiltinVariables.Output}.{name}";
			fragmentMembers[variable.Name] = $"{GlesBuiltinVariables.FragmentInput}.{name}";
		}
		return result;
	}

	/// <summary>
	/// Builds the fragment outputs. An inout output reads the framebuffer (see <see cref="GlesFramebufferFetch"/>): one the program
	/// writes is an output that starts with the fetched value, one it only reads is a local that holds it.
	/// </summary>
	/// <param name="fragment">The fragment stage.</param>
	/// <param name="members">Receives the HLSL expression of each output.</param>
	/// <param name="fetches">Receives what the entry point fetches: the variable, whether it must be declared, the input index and type.</param>
	private static List<GlesStructMember> BuildOutputs(GlslStageTranslator fragment, Dictionary<string, string> members, List<(string Target, bool Declare, int Index, GlslType Type)> fetches)
	{
		List<GlesStructMember> result = [];
		int nextTarget = 0;
		foreach (GlesInterfaceVariable output in fragment.Outputs)
		{
			RejectArray(output);
			GlesSemantic semantic;
			if (GlesSemantic.TryParse(output.Name, out GlesSemantic parsed) && parsed.Name.StartsWith("SV_", StringComparison.Ordinal))
			{
				semantic = parsed;
			}
			else
			{
				int location = int.TryParse(output.Qualifiers.GetLayout("location"), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : nextTarget;
				semantic = new GlesSemantic("SV_Target", location);
			}
			nextTarget = semantic.Index + 1;
			bool fetched = output.Qualifiers.Storage == "inout";
			if (fetched && !semantic.Name.Equals("SV_Target", StringComparison.OrdinalIgnoreCase))
			{
				throw new GlslTranslationException($"The framebuffer input {output.Name} is not a render target.");
			}
			if (fetched && !fragment.Writes(output.Name))
			{
				string local = string.Create(CultureInfo.InvariantCulture, $"fbinput{semantic.Index}");
				members[output.Name] = local;
				fetches.Add((local, true, semantic.Index, output.Type));
				continue;
			}
			string name = UniqueName(HlslInterfaceNames.FragmentOutput(semantic.Name, semantic.Index), result);
			result.Add(new GlesStructMember(name, output.Type.ToHlsl(), semantic.Text, string.Empty));
			members[output.Name] = $"{GlesBuiltinVariables.Output}.{name}";
			if (fetched)
			{
				fetches.Add((members[output.Name], false, semantic.Index, output.Type));
			}
		}
		return result;
	}

	/// <summary>
	/// The number of render target registers the fragment outputs take: the highest SV_Target index plus one.
	/// </summary>
	private static int CountRenderTargets(List<GlesStructMember> fragmentOutputs)
	{
		int count = 0;
		foreach (GlesStructMember output in fragmentOutputs)
		{
			if (output.Semantic.StartsWith("SV_Target", StringComparison.OrdinalIgnoreCase)
				&& int.TryParse(output.Semantic.AsSpan("SV_Target".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
			{
				count = Math.Max(count, index + 1);
			}
		}
		return count;
	}

	private static GlesSemantic AllocateTexcoord(HashSet<string> semantics, ref int next, int count = 1)
	{
		while (!AreFree(semantics, new GlesSemantic("TEXCOORD", next), count))
		{
			next++;
		}
		GlesSemantic semantic = new("TEXCOORD", next);
		next += count;
		return semantic;
	}

	/// <summary>
	/// Whether <paramref name="count"/> consecutive indices of <paramref name="semantic"/>, from its own index, are unused.
	/// </summary>
	private static bool AreFree(HashSet<string> semantics, GlesSemantic semantic, int count)
	{
		for (int element = 0; element < count; element++)
		{
			if (semantics.Contains((semantic with { Index = semantic.Index + element }).Text))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Vertex inputs and fragment outputs have no array form in the output structs.
	/// </summary>
	private static void RejectArray(GlesInterfaceVariable variable)
	{
		if (variable.Type.IsArray)
		{
			throw new GlslTranslationException($"The interface variable {variable.Name} of type {variable.Type} is not supported.");
		}
	}

	private static string UniqueName(string name, List<GlesStructMember> members)
	{
		string result = name;
		for (int i = 1; members.Any(m => string.Equals(m.Name, result, StringComparison.Ordinal)); i++)
		{
			result = string.Create(CultureInfo.InvariantCulture, $"{name}_{i}");
		}
		return result;
	}

	private static string GetInterpolation(GlslQualifiers qualifiers, GlslType type)
	{
		List<string> modifiers = [];
		if (qualifiers.Interpolation == "flat" || type.Base is GlslBaseType.Int or GlslBaseType.UInt or GlslBaseType.Bool)
		{
			modifiers.Add("nointerpolation");
		}
		else if (qualifiers.Interpolation == "noperspective")
		{
			modifiers.Add("noperspective");
		}
		if (qualifiers.IsCentroid)
		{
			modifiers.Add("centroid");
		}
		return string.Join(' ', modifiers);
	}

	/// <summary>
	/// Finds the GLSL functions both stages define with different code, and names the fragment stage's versions apart.
	/// </summary>
	private static Dictionary<string, string> FindConflictingFunctions(GlesStageOutput vertex, GlesStageOutput fragment)
	{
		Dictionary<string, string> renames = new(StringComparer.Ordinal);
		foreach (string name in fragment.Functions.Select(f => f.Name).Distinct(StringComparer.Ordinal))
		{
			List<string> vertexTexts = vertex.Functions.Where(f => f.Name == name).Select(f => f.Text).ToList();
			List<string> fragmentTexts = fragment.Functions.Where(f => f.Name == name).Select(f => f.Text).ToList();
			if (vertexTexts.Count > 0 && !vertexTexts.SequenceEqual(fragmentTexts, StringComparer.Ordinal))
			{
				renames.Add(name, $"{GlslStatementWriter.SafeName(name)}_frag");
			}
		}
		return renames;
	}

	private static void AddBuiltinMembers(GlesStageOutput vertex, GlesStageOutput fragment, List<GlesStructMember> appData, List<GlesStructMember> varyings, List<GlesStructMember> fragmentOutputs, out List<GlesStructMember> fragmentParameters)
	{
		if (vertex.BuiltinsUsed.Contains("gl_VertexID") || vertex.BuiltinsUsed.Contains("gl_VertexIndex"))
		{
			appData.Add(new GlesStructMember(GlesBuiltinVariables.VertexIdMember, "uint", "SV_VertexID", string.Empty));
		}
		if (vertex.BuiltinsUsed.Contains("gl_InstanceID") || vertex.BuiltinsUsed.Contains("gl_InstanceIndex"))
		{
			appData.Add(new GlesStructMember(GlesBuiltinVariables.InstanceIdMember, "uint", "SV_InstanceID", string.Empty));
		}
		if (vertex.BuiltinsUsed.Contains("gl_Layer"))
		{
			varyings.Add(new GlesStructMember("rendertargetarrayindex", "uint", "SV_RenderTargetArrayIndex", string.Empty));
		}
		if (vertex.BuiltinsUsed.Contains("gl_ViewportIndex"))
		{
			varyings.Add(new GlesStructMember("viewportarrayindex", "uint", "SV_ViewportArrayIndex", string.Empty));
		}

		fragmentParameters = [];
		if (fragment.BuiltinsUsed.Contains("gl_FrontFacing"))
		{
			fragmentParameters.Add(new GlesStructMember("facing", "bool", "SV_IsFrontFace", string.Empty));
		}
		if (fragment.BuiltinsUsed.Contains("gl_SampleID"))
		{
			fragmentParameters.Add(new GlesStructMember("sampleindex", "uint", "SV_SampleIndex", string.Empty));
		}
		if (fragment.BuiltinsUsed.Contains("gl_PrimitiveID"))
		{
			fragmentParameters.Add(new GlesStructMember("primitiveid", "uint", "SV_PrimitiveID", string.Empty));
		}
		if (fragment.BuiltinsUsed.Contains("gl_Layer") && !varyings.Any(m => m.Name == "rendertargetarrayindex"))
		{
			fragmentParameters.Add(new GlesStructMember("rendertargetarrayindex", "uint", "SV_RenderTargetArrayIndex", string.Empty));
		}
		if (fragment.BuiltinsUsed.Contains("gl_FragDepth") || fragment.BuiltinsUsed.Contains("gl_FragDepthEXT"))
		{
			fragmentOutputs.Add(new GlesStructMember("depth", "float", "SV_Depth", string.Empty));
		}
		foreach (string builtin in fragment.BuiltinsUsed.Order(StringComparer.Ordinal))
		{
			int target = builtin == "gl_FragColor" ? 0
				: builtin.StartsWith("gl_FragData", StringComparison.Ordinal) && int.TryParse(builtin.AsSpan("gl_FragData".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index
				: -1;
			string name = HlslInterfaceNames.FragmentOutput("SV_Target", Math.Max(target, 0));
			if (target >= 0 && !fragmentOutputs.Any(m => m.Name == name))
			{
				fragmentOutputs.Insert(Math.Min(target, fragmentOutputs.Count), new GlesStructMember(name, "float4", string.Create(CultureInfo.InvariantCulture, $"SV_Target{target}"), string.Empty));
			}
		}
	}

	/// <summary>
	/// Adds each declaration once. Two different declarations of one name cannot both be written.
	/// </summary>
	public static void MergeDeclarations(List<HlslDeclaration> result, IEnumerable<HlslDeclaration> declarations)
	{
		foreach (HlslDeclaration declaration in declarations)
		{
			HlslDeclaration? existing = result.FirstOrDefault(d => d.Kind == declaration.Kind && string.Equals(d.Name, declaration.Name, StringComparison.Ordinal));
			if (existing is not null)
			{
				if (!existing.IsSameAs(declaration))
				{
					throw new GlslTranslationException($"The stages declare {declaration.Name} differently.");
				}
				continue;
			}
			string? clash = declaration.Identifiers.FirstOrDefault(id => result.Any(d => d.Identifiers.Contains(id, StringComparer.Ordinal)));
			if (clash is not null)
			{
				throw new GlslTranslationException($"The stages declare {clash} in different places.");
			}
			result.Add(declaration);
		}
	}

	private static void WriteStruct(StringBuilder code, string name, List<GlesStructMember> members)
	{
		if (members.Count == 0)
		{
			return;
		}
		code.Append("struct ").Append(name).Append("\n{\n");
		foreach (GlesStructMember member in members)
		{
			code.Append('\t').Append(member.Declaration).Append('\n');
		}
		code.Append("};\n\n");
	}

	private static void WriteVertexEntry(StringBuilder code, bool hasInput, GlesStageOutput vertex, string returnStatement)
	{
		string parameter = hasInput ? $"{AppDataName} {GlesBuiltinVariables.VertexInput}" : string.Empty;
		code.Append(VertexToFragmentName).Append(' ').Append(HlslVariantWriter.VertexFunctionName).Append('(').Append(parameter).Append(")\n{\n");
		code.Append('\t').Append(VertexToFragmentName).Append(' ').Append(GlesBuiltinVariables.Output).Append(" = (").Append(VertexToFragmentName).Append(")0;\n");
		if (vertex.BuiltinsUsed.Contains("gl_PointSize"))
		{
			code.Append("\tfloat ").Append(GlesBuiltinVariables.PointSizeLocal).Append(" = 1.0;\n");
		}
		foreach (string line in vertex.EntryBody)
		{
			code.Append(line).Append('\n');
		}
		if (!vertex.EndsWithReturn)
		{
			code.Append('\t').Append(returnStatement).Append('\n');
		}
		code.Append("}\n");
	}

	private static void WriteFragmentEntry(StringBuilder code, bool hasOutput, List<GlesStructMember> parameters, List<GlesStructMember> varyings, List<(string Target, bool Declare, int Index, GlslType Type)> fetches, GlesStageOutput fragment)
	{
		List<string> parameterList = [$"{VertexToFragmentName} {GlesBuiltinVariables.FragmentInput}"];
		parameterList.AddRange(parameters.Select(p => p.Parameter));
		if (fragment.EarlyFragmentTests)
		{
			code.Append("[earlydepthstencil]\n");
		}
		code.Append(hasOutput ? FragmentOutputName : "void").Append(' ').Append(HlslVariantWriter.FragmentFunctionName).Append('(').Append(string.Join(", ", parameterList)).Append(")\n{\n");
		if (hasOutput)
		{
			code.Append('\t').Append(FragmentOutputName).Append(' ').Append(GlesBuiltinVariables.Output).Append(" = (").Append(FragmentOutputName).Append(")0;\n");
		}
		if (fragment.BuiltinsUsed.Contains("gl_FragCoord"))
		{
			// GLSL's gl_FragCoord.w is 1/w; Direct3D's SV_Position.w is w.
			code.Append("\tfloat4 ").Append(GlesBuiltinVariables.FragCoordLocal).Append(" = float4(").Append(GlesBuiltinVariables.FragmentInput)
				.Append('.').Append(GlesBuiltinVariables.PositionMember).Append(".xyz, 1.0 / ").Append(GlesBuiltinVariables.FragmentInput).Append('.').Append(GlesBuiltinVariables.PositionMember).Append(".w);\n");
		}
		foreach ((string target, bool declare, int index, GlslType type) in fetches)
		{
			code.Append('\t').Append(declare ? $"{type.ToHlsl()} " : string.Empty).Append(target).Append(" = ").Append(GlesFramebufferFetch.Load(index, type)).Append(";\n");
		}
		if (fragment.BuiltinsUsed.Contains("gl_Layer") && varyings.Any(m => m.Name == "rendertargetarrayindex"))
		{
			code.Append("\tuint rendertargetarrayindex = ").Append(GlesBuiltinVariables.FragmentInput).Append(".rendertargetarrayindex;\n");
		}
		foreach (string line in fragment.EntryBody)
		{
			code.Append(line).Append('\n');
		}
		if (hasOutput && !fragment.EndsWithReturn)
		{
			code.Append("\treturn ").Append(GlesBuiltinVariables.Output).Append(";\n");
		}
		code.Append("}\n");
	}
}
