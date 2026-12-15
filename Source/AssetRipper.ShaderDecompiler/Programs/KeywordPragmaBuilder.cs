namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// Turns the keyword sets of the variants found in a build back into <c>#pragma multi_compile</c> and
/// <c>#pragma shader_feature_local</c> lines.
/// </summary>
/// <remarks>
/// <para>
/// Unity compiles every combination of the options of all keyword lines, so the lines are chosen to cover every recovered
/// set with as few extra combinations as possible. Keywords are taken in the shader's own keyword order, which follows the
/// order of the original declarations, and a line is a maximal run of consecutive keywords that never appear together in
/// one variant. Such keywords were usually declared on one line, and grouping them keeps combinations the build never
/// had from being compiled. A line gets the empty option <c>__</c> when some variant has none of its keywords.
/// </para>
/// <para>
/// Global keywords become <c>multi_compile</c> and local keywords <c>shader_feature_local</c>: local keywords are
/// material features, and shader_feature only compiles the combinations materials use. <c>INSTANCING_ON</c> becomes
/// <c>#pragma multi_compile_instancing</c>, but only when a recovered variant has it; otherwise instanced draws would
/// fall back to a variant without instancing support.
/// </para>
/// </remarks>
internal static class KeywordPragmaBuilder
{
	/// <summary>
	/// The keyword Unity's instancing pragma adds.
	/// </summary>
	public const string InstancingKeyword = "INSTANCING_ON";

	/// <summary>
	/// Builds the pragma lines.
	/// </summary>
	/// <param name="sets">The keyword sets of the recovered variants.</param>
	/// <param name="getOrder">The position of a keyword in the shader's keyword list; keywords without one sort last by name.</param>
	/// <param name="isLocal">Whether a keyword is local.</param>
	/// <param name="localDirective">The pragma of local keywords; compute shaders have no shader_feature and use multi_compile_local.</param>
	public static List<string> Build(IReadOnlyList<ShaderKeywordSet> sets, Func<string, int> getOrder, Func<string, bool> isLocal, string localDirective = "shader_feature_local")
	{
		List<string> lines = [];
		List<string> keywords = sets.SelectMany(s => s.Keywords).Distinct(StringComparer.Ordinal)
			.OrderBy(getOrder).ThenBy(k => k, StringComparer.Ordinal).ToList();
		if (keywords.Remove(InstancingKeyword))
		{
			lines.Add("#pragma multi_compile_instancing");
		}

		bool[] scopes = [false, true];
		foreach (bool local in scopes)
		{
			List<string> scoped = keywords.Where(k => isLocal(k) == local).ToList();
			string directive = local ? localDirective : "multi_compile";
			foreach (List<string> line in GroupExclusive(scoped, sets))
			{
				bool needsEmpty = sets.Any(s => !line.Any(s.Contains));
				lines.Add($"#pragma {directive} {(needsEmpty ? "__ " : string.Empty)}{string.Join(' ', line)}");
			}
		}
		return lines;
	}

	/// <summary>
	/// Splits keywords into runs of consecutive keywords that are mutually exclusive in every set.
	/// </summary>
	public static List<List<string>> GroupExclusive(IReadOnlyList<string> keywords, IReadOnlyList<ShaderKeywordSet> sets)
	{
		List<List<string>> groups = [];
		List<string> current = [];
		foreach (string keyword in keywords)
		{
			bool exclusive = current.All(other => !sets.Any(s => s.Contains(keyword) && s.Contains(other)));
			if (!exclusive)
			{
				groups.Add(current);
				current = [];
			}
			current.Add(keyword);
		}
		if (current.Count > 0)
		{
			groups.Add(current);
		}
		return groups;
	}
}
