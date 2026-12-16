using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates framebuffer fetch: reads of the render target value the fragment is about to replace.
/// </summary>
/// <remarks>
/// <para>
/// Unity's GLSL reads the framebuffer through <c>inout</c> fragment outputs (EXT_shader_framebuffer_fetch on OpenGL ES 3),
/// <c>gl_LastFragData[n]</c> (the same extension on OpenGL ES 2) or <c>gl_LastFragColorARM</c> (ARM_shader_framebuffer_fetch).
/// Direct3D 11 has no framebuffer fetch. On such platforms Unity binds the render pass input <c>n</c> as the texture
/// <c>_UnityFBInput&lt;n&gt;</c> and its framebuffer input macros load the texel at the fragment's position (<c>Load(uint3(position.xy, 0))</c>), so the translation does
/// the same: an inout output starts with that texel, and a read becomes a load.
/// </para>
/// <para>
/// HLSLcc puts the fetch declarations under <c>#ifdef GL_EXT_shader_framebuffer_fetch</c>. The preprocessor defines the extension
/// macros a program names (<see cref="ExtensionMacros"/>), as a device with the extension does, so the fetch path is the one translated.
/// </para>
/// </remarks>
internal static class GlesFramebufferFetch
{
	/// <summary>
	/// The prefix of the textures Unity binds for render pass inputs on platforms without framebuffer fetch.
	/// </summary>
	public const string TexturePrefix = "_UnityFBInput";

	/// <summary>
	/// The framebuffer fetch extensions whose macros are defined when a program names them.
	/// </summary>
	public static IReadOnlyList<string> ExtensionMacros { get; } =
	[
		"GL_EXT_shader_framebuffer_fetch",
		"GL_EXT_shader_framebuffer_fetch_non_coherent",
		"GL_ARM_shader_framebuffer_fetch",
		"GL_NV_shader_framebuffer_fetch",
	];

	/// <summary>
	/// The texture that holds render pass input <paramref name="index"/>.
	/// </summary>
	public static string TextureName(int index)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{TexturePrefix}{index}");
	}

	/// <summary>
	/// The declaration of the texture for render pass input <paramref name="index"/>, written the way a GLSL sampler of that name would be.
	/// </summary>
	public static HlslDeclaration Declaration(int index, GlslBaseType component)
	{
		string name = TextureName(index);
		string type = component switch
		{
			GlslBaseType.Int => "Texture2D<int4>",
			GlslBaseType.UInt => "Texture2D<uint4>",
			_ => "Texture2D",
		};
		return new HlslDeclaration(HlslDeclarationKind.Texture, name, $"{type} {name};", [name]);
	}

	/// <summary>
	/// The texel of render pass input <paramref name="index"/> at the fragment's position, with the components of <paramref name="type"/>.
	/// Only valid in the fragment entry point, where the fragment input is in scope.
	/// </summary>
	public static string Load(int index, GlslType type)
	{
		string load = $"{TextureName(index)}.Load(uint3({GlesBuiltinVariables.FragmentInput}.{GlesBuiltinVariables.PositionMember}.xy, 0))";
		return type.Rows >= 4 ? load : $"{load}.{"xyzw"[..type.Rows]}";
	}
}
