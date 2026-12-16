namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Marks the loop exits of a kernel translated to text with <c>[flatten]</c>, so that the compiler builds each into one
/// conditional jump as in the original program.
/// </summary>
/// <remarks>
/// The Metal and OpenGL compilers write a DXBC <c>breakc</c> or <c>continuec</c> as an <c>if</c> whose only statement is
/// <c>break</c> or <c>continue</c>. The Direct3D compiler keeps such an <c>if</c> as <c>if</c>, <c>break</c> and <c>endif</c>, and builds
/// it into one <c>breakc</c> with the attribute, as for programs decompiled from DXBC (see
/// <see cref="Usil.UsilInstruction.IsConditionalJump"/>). The attribute does not change what the jump does.
/// </remarks>
internal static class ComputeTextJumps
{
	private const string Attribute = "[flatten] ";

	/// <summary>
	/// Adds <c>[flatten]</c> to every <c>if</c> without <c>else</c> whose block only breaks or continues.
	/// </summary>
	/// <param name="lines">The lines of a function, one statement or brace each.</param>
	public static List<string> Flatten(IReadOnlyList<string> lines)
	{
		List<string> result = [.. lines];
		for (int i = 0; i + 3 < result.Count; i++)
		{
			string line = result[i];
			string trimmed = line.TrimStart('\t', ' ');
			if (!trimmed.StartsWith("if (", StringComparison.Ordinal) || !trimmed.EndsWith(')')
				|| !string.Equals(result[i + 1].Trim(), "{", StringComparison.Ordinal)
				|| result[i + 2].Trim() is not ("break;" or "continue;")
				|| !string.Equals(result[i + 3].Trim(), "}", StringComparison.Ordinal)
				|| i + 4 < result.Count && result[i + 4].TrimStart('\t', ' ').StartsWith("else", StringComparison.Ordinal))
			{
				continue;
			}
			result[i] = string.Concat(line.AsSpan(0, line.Length - trimmed.Length), Attribute, trimmed);
		}
		return result;
	}
}
