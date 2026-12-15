using AssetRipper.ShaderDecompiler.Blobs;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Reads the GLSL text of an OpenGL (ES or core) sub-program.
/// </summary>
/// <remarks>
/// Unity stores GLSL programs as plain text without a header. Since Unity 2021.2 one vertex sub-program holds both stages; older
/// versions may also have a fragment sub-program, whose text is used for the fragment stage when it has one.
/// </remarks>
internal static class GlesProgramSource
{
	/// <summary>
	/// The GLSL text of a sub-program, or an empty string when it has none.
	/// </summary>
	public static string GetText(ShaderSubProgramData data)
	{
		string text = Encoding.UTF8.GetString(data.ProgramData);
		return text.Trim('\0', '\uFEFF');
	}

	/// <summary>
	/// Whether a program text contains the fragment stage.
	/// </summary>
	public static bool HasFragmentStage(string text)
	{
		return text.Contains("FRAGMENT", StringComparison.Ordinal);
	}
}
