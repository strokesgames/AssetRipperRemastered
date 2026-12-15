using AssetRipper.Tools.ShaderDecompilerTester;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the arguments of the tester's <c>--shadergraph</c> mode.
/// </summary>
internal class ShaderGraphCommandTests
{
	[Test]
	public async Task GamePathsOutputAndFilterAreRead()
	{
		ShaderGraphCommand.Arguments? arguments = ShaderGraphCommand.Parse(["GameA", "GameB", "--out", "Output", "--filter", "Water"], out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(error).IsNull();
			await Assert.That(arguments).IsNotNull();
			await Assert.That(arguments!.Inputs).IsEquivalentTo(["GameA", "GameB"]);
			await Assert.That(arguments.Output).IsEqualTo("Output");
			await Assert.That(arguments.Filter).IsEqualTo("Water");
		}
	}

	[Test]
	[Arguments("--outdir", "Unknown option '--outdir'.")]
	[Arguments("--filter", "Option '--filter' needs a value.")]
	public async Task UnknownOptionOrMissingValueIsAnErrorNotAGamePath(string last, string expected)
	{
		ShaderGraphCommand.Arguments? arguments = ShaderGraphCommand.Parse(["Game", "--out", "Output", last], out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(arguments).IsNull();
			await Assert.That(error).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task ArgumentsWithoutAnOutputFolderAreIncomplete()
	{
		ShaderGraphCommand.Arguments? arguments = ShaderGraphCommand.Parse(["Game"], out string? error);

		using (Assert.Multiple())
		{
			await Assert.That(arguments).IsNull();
			await Assert.That(error).IsNull().Because("the usage says what is missing");
		}
	}
}
