using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Places the unordered access views of a translated program (RWTexture and RWStructuredBuffer) in Direct3D registers.
/// </summary>
/// <remarks>
/// <para>
/// Unity's GLSL keeps the register of an HLSL UAV as the binding of its image or storage buffer (<c>layout(binding = 2)</c> for
/// <c>register(u2)</c>), so the output declares the same register: scripts that bind random write targets by index
/// (<c>Graphics.SetRandomWriteTarget</c>) then find them where the original shader had them.
/// </para>
/// <para>
/// Pixel shader UAVs share their registers with the render targets, so a register below the number of render targets the fragment
/// stage writes cannot be used. Such a UAV, which only a hand-written GLSL program can have, is left for the compiler to place.
/// </para>
/// </remarks>
internal static partial class GlesUavRegisters
{
	/// <summary>
	/// The register clause for a UAV declared with <paramref name="qualifiers"/>, such as <c> : register(u1)</c>, or an empty string
	/// when the declaration has no binding.
	/// </summary>
	public static string GetRegister(GlslQualifiers qualifiers)
	{
		return int.TryParse(qualifiers.GetLayout("binding"), NumberStyles.None, CultureInfo.InvariantCulture, out int binding)
			? string.Create(CultureInfo.InvariantCulture, $" : register(u{binding})")
			: string.Empty;
	}

	/// <summary>
	/// Removes the register of the UAVs whose register a render target of the fragment stage takes.
	/// </summary>
	/// <param name="declarations">The program's declarations, changed in place.</param>
	/// <param name="renderTargets">The number of render target registers the fragment stage writes: the highest target index plus one.</param>
	public static void Fit(List<HlslDeclaration> declarations, int renderTargets)
	{
		for (int i = 0; i < declarations.Count; i++)
		{
			Match match = Register().Match(declarations[i].Text);
			if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int register) && register < renderTargets)
			{
				declarations[i] = declarations[i] with { Text = declarations[i].Text.Remove(match.Index, match.Length) };
			}
		}
	}

	[GeneratedRegex(@" : register\(u(\d+)\)")]
	private static partial Regex Register();
}
