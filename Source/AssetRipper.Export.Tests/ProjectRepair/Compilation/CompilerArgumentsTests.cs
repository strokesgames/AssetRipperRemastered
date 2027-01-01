using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests the arguments that <see cref="CompilerArguments"/> writes.
/// </summary>
internal class CompilerArgumentsTests
{
	[Test]
	[Arguments("2018.4.36f1", "2018.4.36f1", "7.3")]
	[Arguments("2020.1.17f1", "2020.1.17f1", "7.3")]
	[Arguments("2020.3.48f1", "2020.3.48f1", "8.0")]
	[Arguments("2021.1.28f1", "2021.1.28f1", "8.0")]
	[Arguments("2021.2.0f1", "2021.2.0f1", "9.0")]
	[Arguments("6000.5.3f1", "6000.5.3f1", "9.0")]
	[Arguments("7000.0.0a23", "7000.0.0a23", "latest")]
	[Arguments("2019.4.26f1", "2020.3.48f1", "7.3")]
	[Arguments("2022.3.62f3", "2020.3.48f1", "8.0")]
	[Arguments("6000.0.79f1", "7000.0.0a23", "9.0")]
	public async Task LanguageIsTheOneOfTheOlderVersion(string project, string editor, string expected)
	{
		await Assert.That(CompilerArguments.GetLanguageVersion(UnityVersion.Parse(project), UnityVersion.Parse(editor))).IsEqualTo(expected);
	}

	[Test]
	public async Task EveryPathIsQuoted()
	{
		CompilerArguments arguments = new("/work/1/Game.dll", ["/project/Assets/#A -b @c.cs"], ["/editor/a;b=c,d.dll"], ["/editor/Generator.dll"], "/work/ProjectPath.txt", ["DEBUG", "TRACE"], "9.0", true);

		string[] lines = [.. arguments.ToLines()];

		using (Assert.Multiple())
		{
			await Assert.That(lines).Contains("-out:\"/work/1/Game.dll\"");
			await Assert.That(lines).Contains("-reference:\"/editor/a;b=c,d.dll\"");
			await Assert.That(lines).Contains("-analyzer:\"/editor/Generator.dll\"");
			await Assert.That(lines).Contains("-additionalfile:\"/work/ProjectPath.txt\"");
			await Assert.That(lines[^1]).IsEqualTo("\"/project/Assets/#A -b @c.cs\"");
			await Assert.That(lines).Contains("-define:DEBUG;TRACE");
			await Assert.That(lines).Contains("-unsafe+");
			await Assert.That((arguments with { AllowsUnsafeCode = false }).ToLines()).Contains("-unsafe-");
			await Assert.That((arguments with { AdditionalFile = null }).ToLines().Any(line => line.StartsWith("-additionalfile", StringComparison.Ordinal))).IsFalse();
			await Assert.That(lines).DoesNotContain(CompilerArguments.NoDefaultResponseFile).Because("the compiler ignores it here");
		}
	}

	[Test]
	[Arguments("/a b/c.cs", true)]
	[Arguments("/a\"\n-analyzer:\"b.dll", false)]
	[Arguments("/a\u2028b.cs", false)]
	[Arguments("/a*.cs", false)]
	public async Task PathsThatWouldBecomeArgumentsAreNotHeld(string path, bool expected)
	{
		await Assert.That(CompilerArguments.CanHold(path)).IsEqualTo(expected);
	}
}
