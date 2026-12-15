using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A matrix that Unity's HLSL-to-GLSL compiler (HLSLcc) declared as an array of column vectors, such as
/// <c>vec4 hlslcc_mtx4x4unity_ObjectToWorld[4]</c>, and that the HLSL output declares as a real matrix again.
/// </summary>
/// <remarks>
/// Element <c>i</c> of the GLSL array is column <c>i % ColumnsPerMatrix</c> of matrix <c>i / ColumnsPerMatrix</c>. Unity fills the
/// Direct3D constant buffer of a column-major <c>float4x4</c> with the same columns, so a declared HLSL matrix reads the same values.
/// </remarks>
/// <param name="HlslName">The matrix name without the HLSLcc prefix.</param>
/// <param name="Rows">The rows of one matrix: the size of one GLSL array element.</param>
/// <param name="ColumnsPerMatrix">The GLSL array elements (columns) per matrix.</param>
/// <param name="Count">The number of matrices, 1 for a single matrix.</param>
/// <param name="IsArray">Whether the HLSL declaration is an array of matrices.</param>
internal sealed partial record class GlslMatrixColumns(string HlslName, int Rows, int ColumnsPerMatrix, int Count, bool IsArray)
{
	/// <summary>
	/// The HLSL declaration type, such as float4x4.
	/// </summary>
	public string HlslType => string.Create(CultureInfo.InvariantCulture, $"float{Rows}x{ColumnsPerMatrix}");

	/// <summary>
	/// The HLSL declaration, such as <c>float4x4 unity_ObjectToWorld</c> or <c>float4x4 _MainLightWorldToShadow[5]</c>.
	/// </summary>
	public string Declaration => IsArray
		? string.Create(CultureInfo.InvariantCulture, $"{HlslType} {HlslName}[{Count}]")
		: $"{HlslType} {HlslName}";

	/// <summary>
	/// Recognizes an HLSLcc matrix declaration.
	/// </summary>
	/// <param name="glslName">The GLSL variable name.</param>
	/// <param name="elementType">The array element type.</param>
	/// <param name="arrayLength">The GLSL array length.</param>
	/// <param name="columns">The matrix description.</param>
	/// <returns>True when the name has the HLSLcc matrix prefix and the shape is consistent.</returns>
	public static bool TryCreate(string glslName, GlslType elementType, int arrayLength, [NotNullWhen(true)] out GlslMatrixColumns? columns)
	{
		columns = null;
		Match match = Prefix().Match(glslName);
		if (!match.Success || !elementType.IsVector || elementType.Base != GlslBaseType.Float || arrayLength <= 0)
		{
			return false;
		}
		int first = match.Groups[1].Value[0] - '0';
		int second = match.Groups[2].Value[0] - '0';
		int rows = elementType.Rows;
		// One digit is the size of a column (the rows); the other is the number of columns per matrix.
		int perMatrix = first == rows ? second : second == rows ? first : 0;
		if (perMatrix <= 0 || arrayLength % perMatrix != 0)
		{
			return false;
		}
		int count = arrayLength / perMatrix;
		columns = new GlslMatrixColumns(glslName[match.Length..], rows, perMatrix, count, count > 1);
		return true;
	}

	/// <summary>
	/// The HLSL expression for GLSL array element <paramref name="index"/>, a constant.
	/// </summary>
	/// <param name="prefix">The access path before the matrix name, such as <c>unity_Builtins0Array[i].</c>, or empty.</param>
	/// <param name="index">The constant element index.</param>
	public string GetColumn(string prefix, long index)
	{
		long matrix = index / ColumnsPerMatrix;
		long column = index % ColumnsPerMatrix;
		StringBuilder builder = new();
		builder.Append(prefix).Append(HlslName);
		if (IsArray)
		{
			builder.Append('[').Append(matrix.ToString(CultureInfo.InvariantCulture)).Append(']');
		}
		builder.Append('.');
		for (int row = 0; row < Rows; row++)
		{
			builder.Append(CultureInfo.InvariantCulture, $"_m{row}{column}");
		}
		return builder.ToString();
	}

	/// <summary>
	/// The HLSL expression for GLSL array element <paramref name="index"/>, a run-time value.
	/// </summary>
	/// <param name="prefix">The access path before the matrix name, or empty.</param>
	/// <param name="index">The HLSL index expression.</param>
	public string GetDynamicColumn(string prefix, string index)
	{
		// Negative indices are undefined in GLSL; unsigned arithmetic keeps the division a shift.
		string perMatrix = ColumnsPerMatrix.ToString(CultureInfo.InvariantCulture);
		return IsArray
			? $"transpose({prefix}{HlslName}[uint({index}) / {perMatrix}u])[uint({index}) % {perMatrix}u]"
			: $"transpose({prefix}{HlslName})[{index}]";
	}

	[GeneratedRegex(@"^hlslcc_mtx([2-4])x([2-4])")]
	private static partial Regex Prefix();
}
