using AssetRipper.Tools.ShaderDecompilerTester;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the profile the tester compiles stages without a profile of their own with, such as stubs.
/// </summary>
internal class ShaderTestRunnerProfileTests
{
	[Test]
	[Arguments("2.0", "4_0")]
	[Arguments("2.5", "4_0")]
	[Arguments("3.0", "4_0")]
	[Arguments("3.5", "4_0")]
	[Arguments("4.0", "4_0")]
	[Arguments("4.5", "5_0")]
	[Arguments("4.6", "5_0")]
	[Arguments("5.0", "5_0")]
	public async Task UnityTargetLevelsMapToDirect3DProfiles(string target, string expected)
	{
		await Assert.That(ShaderTestRunner.GetFallbackProfileVersion(target)).IsEqualTo(expected);
	}
}
