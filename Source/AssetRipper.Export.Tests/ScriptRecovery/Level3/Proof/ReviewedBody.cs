namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// A recovered body that the comparison with the original one cannot decide and that somebody has read instead.
/// </summary>
/// <param name="Method">The full name of the method.</param>
/// <param name="Reason">What the comparison does not know, and why the body is right.</param>
/// <param name="Builds">The versions of the builds in which this happens. A build for Windows or ARM64 has the word behind it.</param>
internal sealed record ReviewedBody(string Method, string Reason, params string[] Builds)
{
	/// <summary>
	/// The name of a build in <see cref="Builds"/>.
	/// </summary>
	public static string GetBuildName(string version, bool isWindows, bool isArm64)
	{
		return isWindows ? $"{version} Windows" : isArm64 ? $"{version} ARM64" : version;
	}
}
