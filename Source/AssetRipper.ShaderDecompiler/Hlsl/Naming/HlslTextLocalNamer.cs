using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Gives readable names to the temporaries of HLSL translated from GLSL or MSL text, whose variables keep the names
/// Unity's HLSLcc gave them (<c>u_xlat0</c>, <c>u_xlat16_1</c>).
/// </summary>
/// <remarks>
/// <para>
/// HLSLcc names a variable after the Direct3D register it came from and reuses it for unrelated values, so only a variable
/// whose every write is a sample of one texture is renamed, after that texture (see <see cref="HlslNameRules.ResourceValue"/>).
/// Renaming a local everywhere in its function to a name nothing else in the program uses changes no value.
/// </para>
/// <para>
/// A variable passed to a function that may write it (<c>sincos</c>, <c>modf</c>, the <c>Interlocked</c> functions) or
/// written by a compound assignment keeps its name, because such a write is not recognized as a sample.
/// </para>
/// </remarks>
internal static partial class HlslTextLocalNamer
{
	/// <summary>
	/// Renames the sampled temporaries of every function in <paramref name="code"/>.
	/// </summary>
	/// <param name="code">The HLSL text, with each function's signature and braces on lines of their own.</param>
	/// <returns>The text with the renamed variables.</returns>
	public static string Apply(string code)
	{
		if (!code.Contains("u_xlat", StringComparison.Ordinal))
		{
			return code;
		}
		string newline = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		List<string> lines = [.. code.Split(newline)];
		HashSet<string> used = new(StringComparer.Ordinal);
		foreach (Match match in Identifier().Matches(code))
		{
			used.Add(match.Value);
		}
		Dictionary<string, int> sampleCounts = new(StringComparer.Ordinal);
		foreach (Match match in SampleCall().Matches(code))
		{
			string texture = match.Groups["texture"].Value;
			sampleCounts[texture] = sampleCounts.GetValueOrDefault(texture) + 1;
		}
		foreach ((int start, int end) in FindFunctionBodies(lines))
		{
			RenameInFunction(lines, start, end, used, sampleCounts);
		}
		return string.Join(newline, lines);
	}

	/// <summary>
	/// The first and last line of every function body: from the line with the opening brace that follows a signature to
	/// the line with its closing brace.
	/// </summary>
	private static List<(int Start, int End)> FindFunctionBodies(List<string> lines)
	{
		List<(int, int)> bodies = [];
		for (int i = 0; i + 1 < lines.Count; i++)
		{
			if (!Signature().IsMatch(lines[i]) || lines[i + 1].Trim() != "{")
			{
				continue;
			}
			int depth = 0;
			int j = i + 1;
			for (; j < lines.Count; j++)
			{
				depth += lines[j].Count(c => c == '{') - lines[j].Count(c => c == '}');
				if (depth == 0)
				{
					break;
				}
			}
			if (j >= lines.Count)
			{
				break;
			}
			bodies.Add((i + 1, j));
			i = j;
		}
		return bodies;
	}

	private static void RenameInFunction(List<string> lines, int start, int end, HashSet<string> used, Dictionary<string, int> sampleCounts)
	{
		Dictionary<string, int> declarations = new(StringComparer.Ordinal);
		for (int i = start; i <= end; i++)
		{
			Match declaration = FloatDeclaration().Match(lines[i]);
			if (declaration.Success)
			{
				string name = declaration.Groups["name"].Value;
				declarations[name] = declarations.ContainsKey(name) ? -1 : i;
			}
		}
		foreach ((string name, int declarationLine) in declarations)
		{
			if (declarationLine < 0 || FindSampledTexture(lines, start, end, name, declarationLine) is not { } texture
				|| HlslNameRules.ResourceValue(texture, "Sample", sampleCounts.GetValueOrDefault(texture) == 1) is not { } baseName)
			{
				continue;
			}
			string newName = HlslIdentifiers.MakeUnique(baseName, used);
			Regex token = TokenOf(name);
			for (int i = start; i <= end; i++)
			{
				lines[i] = token.Replace(lines[i], newName);
			}
		}
	}

	/// <summary>
	/// The texture every write of <paramref name="name"/> samples, or null when a write is anything else.
	/// </summary>
	private static string? FindSampledTexture(List<string> lines, int start, int end, string name, int declarationLine)
	{
		Regex token = TokenOf(name);
		string? texture = null;
		for (int i = start; i <= end; i++)
		{
			if (i == declarationLine || !token.IsMatch(lines[i]))
			{
				continue;
			}
			string line = lines[i].Trim();
			if (line.StartsWith(name, StringComparison.Ordinal))
			{
				Match write = Write().Match(line[name.Length..]);
				if (write.Success)
				{
					Match sample = SampleCall().Match(write.Groups["value"].Value);
					if (!write.Groups["operator"].Value.Equals("=", StringComparison.Ordinal) || !sample.Success || sample.Index != 0
						|| (texture is not null && texture != sample.Groups["texture"].Value))
					{
						return null;
					}
					texture = sample.Groups["texture"].Value;
					continue;
				}
			}
			if (OutArgumentCall().IsMatch(line) || IncrementOf(name).IsMatch(line))
			{
				return null;
			}
		}
		return texture;
	}

	private static Regex TokenOf(string name)
	{
		return new Regex($@"(?<![\w.]){Regex.Escape(name)}(?!\w)", RegexOptions.CultureInvariant);
	}

	private static Regex IncrementOf(string name)
	{
		return new Regex($@"(?<![\w.]){Regex.Escape(name)}(?:\.[xyzw]{{1,4}})?\s*(?:\+\+|--)|(?:\+\+|--)\s*{Regex.Escape(name)}(?!\w)", RegexOptions.CultureInvariant);
	}

	[GeneratedRegex(@"^[A-Za-z_][\w<>, ]*\s+[A-Za-z_]\w*\s*\(.*\)\s*(?::\s*\w+\s*)?$")]
	private static partial Regex Signature();

	[GeneratedRegex(@"^\s*(?:float|half|min16float)[1-4]?\s+(?<name>u_xlat(?:16_|10_)?[0-9]+)\s*;\s*$")]
	private static partial Regex FloatDeclaration();

	[GeneratedRegex(@"^(?:\.[xyzw]{1,4})?\s*(?<operator>[-+*/%&|^]?=)(?!=)\s*(?<value>.*)$")]
	private static partial Regex Write();

	[GeneratedRegex(@"(?<![\w.])(?<texture>[A-Za-z_]\w*)\.(?:Sample|SampleLevel|SampleBias|SampleGrad|SampleCmp|SampleCmpLevelZero|Gather|GatherRed|GatherGreen|GatherBlue|GatherAlpha|GatherCmp)\(")]
	private static partial Regex SampleCall();

	[GeneratedRegex(@"\b(?:sincos|modf|frexp|Interlocked\w+|GetDimensions)\s*\(")]
	private static partial Regex OutArgumentCall();

	[GeneratedRegex(@"[A-Za-z_]\w*")]
	private static partial Regex Identifier();
}
