namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// What Unity's metadata tells the GLSL translation about a program.
/// </summary>
/// <param name="BufferNames">The constant buffer names Unity's parameter metadata records for the program.</param>
/// <param name="NormalMapTextures">The textures the shader's properties mark as normal maps ([Normal]).</param>
/// <param name="MobileNormalMaps">Whether the program was built for a mobile platform, whose programs read normal maps the way
/// <see cref="Hlsl.NormalMapSamples.Mobile"/> returns them.</param>
internal sealed record class GlesTranslationOptions(IReadOnlyCollection<string> BufferNames, IReadOnlyCollection<string> NormalMapTextures, bool MobileNormalMaps = false)
{
	/// <summary>
	/// No metadata.
	/// </summary>
	public static GlesTranslationOptions None { get; } = new([], []);
}
