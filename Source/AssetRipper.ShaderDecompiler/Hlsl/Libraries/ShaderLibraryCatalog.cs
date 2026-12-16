using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedTagMap;

namespace AssetRipper.ShaderDecompiler.Hlsl.Libraries;

/// <summary>
/// Chooses the Unity shader library a pass can include, from its render pipeline and the Unity version.
/// </summary>
/// <remarks>
/// The tables describe the libraries of Unity 6000.0: Core.hlsl of the Universal Render Pipeline 17.0 for passes of a
/// sub-shader tagged <c>"RenderPipeline"="UniversalPipeline"</c>, and the editor's <c>UnityShaderVariables.cginc</c> for
/// passes without a render pipeline tag. Other versions and pipelines (HDRP) have no table, so their passes declare
/// everything themselves.
/// </remarks>
internal static class ShaderLibraryCatalog
{
	private const string RenderPipelineTag = "RenderPipeline";

	/// <summary>
	/// Core.hlsl of the Universal Render Pipeline 17.0 (Unity 6000.0).
	/// </summary>
	public static ShaderLibrary UniversalCore17 => Universal.Value;

	/// <summary>
	/// UnityShaderVariables.cginc of Unity 6000.0.
	/// </summary>
	public static ShaderLibrary BuiltInVariables6000 => BuiltIn.Value;

	private static readonly Lazy<ShaderLibrary> Universal = new(() => new ShaderLibrary(
		"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl",
		ShaderLibraryTables.UniversalCore17Layout,
		ShaderLibraryTables.UniversalCore17Keywords,
		ShaderLibraryTables.UniversalCore17Identifiers));

	private static readonly Lazy<ShaderLibrary> BuiltIn = new(() => new ShaderLibrary(
		"UnityShaderVariables.cginc",
		ShaderLibraryTables.BuiltInVariables6000Layout,
		ShaderLibraryTables.BuiltInVariables6000Keywords,
		ShaderLibraryTables.BuiltInVariables6000Identifiers));

	/// <summary>
	/// Whether one of the libraries a pass can include defines <paramref name="name"/>: a variable, constant buffer or
	/// resource, a function, a type, a static constant or a macro.
	/// </summary>
	/// <remarks>
	/// A pass includes a library only when no name of its own is one of the library's (see
	/// <see cref="HlslDeclarationBuilder"/>), so the names the decompiler invents avoid them.
	/// </remarks>
	public static bool Defines(string name)
	{
		return Defines(UniversalCore17, name) || Defines(BuiltInVariables6000, name);
	}

	private static bool Defines(ShaderLibrary library, string name)
	{
		return library.Identifiers.Contains(name) || library.Names.Contains(name);
	}

	/// <summary>
	/// The library a pass of <paramref name="subShader"/> can include, or null.
	/// </summary>
	public static ShaderLibrary? Select(ISerializedSubShader subShader, ISerializedPass pass, UnityVersion version)
	{
		if (version.Major != 6000 || version.Minor != 0)
		{
			return null;
		}
		string pipeline = GetTag(pass.State.Tags, RenderPipelineTag) ?? GetTag(subShader.Tags, RenderPipelineTag) ?? string.Empty;
		return pipeline switch
		{
			"UniversalPipeline" => UniversalCore17,
			"" => BuiltInVariables6000,
			_ => null,
		};
	}

	/// <summary>
	/// Whether a pass with <paramref name="keywords"/> may include <paramref name="library"/>: none of them may change what
	/// the library declares, since one include serves every variant.
	/// </summary>
	public static bool AllowsKeywords(ShaderLibrary library, IEnumerable<string> keywords)
	{
		return !keywords.Any(library.Keywords.Contains);
	}

	private static string? GetTag(ISerializedTagMap tags, string name)
	{
		foreach ((Utf8String key, Utf8String value) in tags.Tags)
		{
			if (string.Equals(key.String, name, StringComparison.Ordinal))
			{
				return value.String;
			}
		}
		return null;
	}
}
