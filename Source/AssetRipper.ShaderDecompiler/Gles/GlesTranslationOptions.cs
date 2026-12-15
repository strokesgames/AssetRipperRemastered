namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// What Unity's metadata tells the GLSL translation about a program.
/// </summary>
/// <param name="BufferNames">The constant buffer names Unity's parameter metadata records for the program.</param>
/// <param name="NormalMapTextures">The textures the shader's properties mark as normal maps ([Normal]).</param>
/// <param name="MobileNormalMaps">Whether the program was built for a mobile platform, whose programs read normal maps the way
/// <see cref="Hlsl.NormalMapSamples.Mobile"/> returns them.</param>
/// <param name="CullsNothing">Whether the pass culls no faces (<c>Cull Off</c>), so that a fullscreen triangle can be flipped without
/// being culled, see <see cref="GlesClipSpace"/>.</param>
internal sealed record class GlesTranslationOptions(IReadOnlyCollection<string> BufferNames, IReadOnlyCollection<string> NormalMapTextures, bool MobileNormalMaps = false, bool CullsNothing = false)
{
	/// <summary>
	/// No metadata.
	/// </summary>
	public static GlesTranslationOptions None { get; } = new([], []);
}
