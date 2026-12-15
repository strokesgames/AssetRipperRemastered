namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// Names and component tables shared by the USIL passes and the HLSL writer.
/// </summary>
internal static class UsilConstants
{
	/// <summary>
	/// The identity mask of a four-component register.
	/// </summary>
	public static readonly int[] XyzwMask = [0, 1, 2, 3];

	/// <summary>
	/// The component letters.
	/// </summary>
	public static readonly char[] MaskChars = ['x', 'y', 'z', 'w'];

	/// <summary>
	/// Matrix element accessors in row-major order.
	/// </summary>
	public static readonly string[] MatrixMaskChars =
	[
		"_m00", "_m01", "_m02", "_m03",
		"_m10", "_m11", "_m12", "_m13",
		"_m20", "_m21", "_m22", "_m23",
		"_m30", "_m31", "_m32", "_m33",
	];

	/// <summary>
	/// Matrix element accessors in column-major order, for constant buffer rows of a transposed matrix.
	/// </summary>
	public static readonly string[] TransposedMatrixMaskChars =
	[
		"_m00", "_m10", "_m20", "_m30",
		"_m01", "_m11", "_m21", "_m31",
		"_m02", "_m12", "_m22", "_m32",
		"_m03", "_m13", "_m23", "_m33",
	];

	/// <summary>
	/// Loop iterator names by nesting depth.
	/// </summary>
	public static readonly char[] IterationChars = ['i', 'j', 'k', 'l', 'm', 'n', 'o', 'p', 'q', 'r', 's', 't', 'u'];

	/// <summary>
	/// The vertex function's input parameter.
	/// </summary>
	public const string VertexInputName = "v";

	/// <summary>
	/// The vertex function's output local.
	/// </summary>
	public const string VertexOutputLocalName = "o";

	/// <summary>
	/// The struct passed from the vertex to the fragment function.
	/// </summary>
	public const string VertexToFragmentStructName = "v2f";

	/// <summary>
	/// The fragment function's input parameter.
	/// </summary>
	public const string FragmentInputName = "inp";

	/// <summary>
	/// The fragment function's output local.
	/// </summary>
	public const string FragmentOutputLocalName = "o";

	/// <summary>
	/// The fragment function's output struct.
	/// </summary>
	public const string FragmentOutputStructName = "fout";
}
