using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl.Libraries;

/// <summary>
/// A constant buffer member declaration, such as <c>float4x4 unity_ObjectToWorld</c> or <c>float4 unity_LightIndices[2]</c>,
/// reduced to what decides its layout.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="ComponentType">The component type: float, int, uint or bool. Unity's lower precision names (half, real, fixed,
/// min16float) are float, which is how Direct3D 11 stores them in constant buffers.</param>
/// <param name="Rows">The rows of a matrix, or 1.</param>
/// <param name="Columns">The columns of a matrix, or the components of a vector.</param>
/// <param name="IsMatrix">Whether it is a matrix.</param>
/// <param name="ArraySize">The array size, or 0.</param>
internal sealed partial record class ShaderMemberDeclaration(string Name, string ComponentType, int Rows, int Columns, bool IsMatrix, int ArraySize)
{
	/// <summary>
	/// Parses a declaration, with or without a trailing semicolon.
	/// </summary>
	/// <exception cref="FormatException">The text is not a numeric member declaration.</exception>
	public static ShaderMemberDeclaration Parse(string declaration)
	{
		return TryParse(declaration) ?? throw new FormatException($"'{declaration}' is not a constant buffer member declaration.");
	}

	/// <summary>
	/// Parses a declaration, or returns null when it is not a numeric member declaration.
	/// </summary>
	public static ShaderMemberDeclaration? TryParse(string declaration)
	{
		Match match = Pattern().Match(declaration.Trim());
		if (!match.Success)
		{
			return null;
		}
		string componentType = match.Groups["type"].Value switch
		{
			"half" or "real" or "fixed" or "min16float" or "min10float" => "float",
			"min16int" => "int",
			"min16uint" => "uint",
			string other => other,
		};
		int first = match.Groups["first"].Success ? int.Parse(match.Groups["first"].Value, CultureInfo.InvariantCulture) : 1;
		bool isMatrix = match.Groups["second"].Success;
		int rows = isMatrix ? first : 1;
		int columns = isMatrix ? int.Parse(match.Groups["second"].Value, CultureInfo.InvariantCulture) : first;
		int arraySize = match.Groups["array"].Success ? int.Parse(match.Groups["array"].Value, CultureInfo.InvariantCulture) : 0;
		return new ShaderMemberDeclaration(match.Groups["name"].Value, componentType, rows, columns, isMatrix, arraySize);
	}

	[GeneratedRegex(@"^(?:row_major\s+|column_major\s+)?(?<type>float|half|real|fixed|min16float|min10float|int|min16int|uint|min16uint|bool)(?<first>[1-4])?(?:x(?<second>[1-4]))?\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\[\s*(?<array>[0-9]+)\s*\])?\s*;?$")]
	private static partial Regex Pattern();
}
