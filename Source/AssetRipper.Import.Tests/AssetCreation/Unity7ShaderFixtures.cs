using System.IO.Compression;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Serialized shaders from a Unity 7000.0.0a23 Windows player, exactly as Unity wrote them and then compressed with gzip.
/// </summary>
/// <remarks>
/// They were written for this test. The shader reads two textures, one of them with a sampler, and has two sub-shaders with the
/// LOD values 123 and 45. The compute shader has a constant buffer, a texture, a buffer and two views.
/// </remarks>
internal static class Unity7ShaderFixtures
{
	/// <summary>
	/// The shader <c>U66/Tiny</c> (8888 bytes).
	/// </summary>
	public static byte[] Shader => Decompress(ShaderBase64);

	/// <summary>
	/// The compute shader <c>Tiny</c> (1676 bytes).
	/// </summary>
	public static byte[] ComputeShader => Decompress(ComputeShaderBase64);

	private const string ShaderBase64 = """
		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
		""";

	private const string ComputeShaderBase64 = """
		H4sIAAAAAAAC/2NhYGAIycyrZALSMMwIxCxA7JuYmccI5TNAaTYgDkgsSswthgoqwGTBYMJ/IAAxQDRIhh2I44PzS4uSU2HqDeCqFRgDYEwmNDviPfMKSkvg
		6gQYcdjBBFPvlllUDFfPLIDLTWD3+JeWwA0HqsVl9haghEuEk/PBGPaifxLebVITdzULJO/YCVIPkmMG0jpAbAPEPkDsGezuxwE1CET7o/GDPVwjEoD6AhhY
		GSKA/CwOBsZIYFC79SnA/R4FMjYB4vwICWA0FEDYoaEMDIsYIHyQOpDoPBD/gSBYHpkPk48HBqsRMGQzgDQonGYD5Vmg9oBwGJBfxAAxn42RiWEF0JmfoOZx
		AfUxOkDczgZV48HA0HuIgaHBOVSU4RNUbBorhHargwY51O0wvcsZGLqYmhkammdKgvUwopkN0gcSMwIKw8x044OIwcIFJgYCMDdimAOVtwNazQxNvzB/Oh5B
		pC1sAD1dCyCnw+DkxJxUTPUw84VG88xonhnNMyTlmV/bXD8Xv/zg2WHFlXilSOUhw91csCIAe7NuJYwGAAA=
		""";

	private static byte[] Decompress(string base64)
	{
		using GZipStream stream = new(new MemoryStream(Convert.FromBase64String(base64)), CompressionMode.Decompress);
		using MemoryStream result = new();
		stream.CopyTo(result);
		return result.ToArray();
	}
}
