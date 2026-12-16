using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// The Unity shader library sources the library tests compile against, from environment variables.
/// </summary>
/// <remarks>
/// <c>ASSETRIPPER_UNITY_PACKAGE_CACHE</c> is a folder with the render pipeline packages of Unity 6000.0 (a project's
/// <c>Library/PackageCache</c>, with URP 17.0), and <c>ASSETRIPPER_UNITY_CGINCLUDES</c> the <c>Editor/Data/CGIncludes</c>
/// folder of a Unity 6000.0 editor. Tests that need them skip when they are not set, since Unity's sources are not part of
/// the repository.
/// </remarks>
internal static class UnityLibrarySources
{
	public const string PackageCacheVariable = "ASSETRIPPER_UNITY_PACKAGE_CACHE";
	public const string CgIncludesVariable = "ASSETRIPPER_UNITY_CGINCLUDES";

	/// <summary>
	/// The defines Unity sets when it compiles a fragment program for Direct3D 11 with FXC.
	/// </summary>
	public static IReadOnlyList<KeyValuePair<string, string>> Direct3D11Defines { get; } =
	[
		new("SHADER_API_D3D11", "1"),
		new("SHADER_API_DESKTOP", "1"),
		new("SHADER_STAGE_FRAGMENT", "1"),
		new("SHADER_TARGET", "45"),
		new("UNITY_VERSION", "600000"),
	];

	/// <summary>
	/// The resolver for the package cache and the CGIncludes folder; the test is skipped when either is not set.
	/// </summary>
	public static UnityIncludeResolver CreateResolver()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string? packages = Environment.GetEnvironmentVariable(PackageCacheVariable);
		string? cgIncludes = Environment.GetEnvironmentVariable(CgIncludesVariable);
		Skip.When(string.IsNullOrEmpty(packages) || !Directory.Exists(packages), $"Set {PackageCacheVariable} to a Unity 6000.0 package cache with URP 17.0.");
		Skip.When(string.IsNullOrEmpty(cgIncludes) || !Directory.Exists(cgIncludes), $"Set {CgIncludesVariable} to the CGIncludes folder of a Unity 6000.0 editor.");
		UnityIncludeResolver resolver = new([packages!], cgIncludes);
		Skip.When(resolver.FindPackage("com.unity.render-pipelines.universal") is null, $"{PackageCacheVariable} has no com.unity.render-pipelines.universal package.");
		return resolver;
	}
}
