using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the nesting limit of the GLSL parser, which keeps malformed programs from overflowing the stack.
/// </summary>
internal class GlslParserTests
{
	private const string TooDeep = "more than 128 levels deep";

	[Test]
	public async Task ExpressionsWithinTheLimitParse()
	{
		string parentheses = new string('(', 100) + "a" + new string(')', 100);
		string chain = string.Join(" + ", Enumerable.Repeat("a", 100));

		using (Assert.Multiple())
		{
			await Assert.That(GlslParser.ParseExpression(parentheses)).IsTypeOf<GlslIdentifierExpression>();
			await Assert.That(GlslParser.ParseExpression(chain)).IsTypeOf<GlslBinaryExpression>();
		}
	}

	[Test]
	[Arguments("parentheses")]
	[Arguments("calls")]
	[Arguments("indices")]
	[Arguments("negations")]
	[Arguments("assignments")]
	[Arguments("conditionals")]
	public async Task DeeplyNestedExpressionsAreAnError(string kind)
	{
		const int Count = 100_000;
		string expression = kind switch
		{
			"parentheses" => new string('(', Count) + "a" + new string(')', Count),
			"calls" => string.Concat(Enumerable.Repeat("abs(", Count)) + "a" + new string(')', Count),
			"indices" => "a" + string.Concat(Enumerable.Repeat("[b", Count)) + new string(']', Count),
			"negations" => string.Concat(Enumerable.Repeat("- ", Count)) + "a",
			"assignments" => string.Concat(Enumerable.Repeat("a = ", Count)) + "a",
			_ => string.Concat(Enumerable.Repeat("a ? b : ", Count)) + "c",
		};

		await Assert.That(() => GlslParser.ParseExpression(expression)).Throws<GlslTranslationException>().WithMessageContaining(TooDeep, StringComparison.Ordinal);
	}

	[Test]
	[Arguments(" + ")]
	[Arguments(" * ")]
	[Arguments(" && ")]
	public async Task LongOperatorChainsAreAnError(string separator)
	{
		// A chain is parsed in a loop, but the tree it builds is as deep as it is long, and the translation recurses over it.
		string expression = string.Join(separator, Enumerable.Repeat("a", 100_000));

		await Assert.That(() => GlslParser.ParseExpression(expression)).Throws<GlslTranslationException>().WithMessageContaining(TooDeep, StringComparison.Ordinal);
	}

	[Test]
	public async Task LongMemberChainsAreAnError()
	{
		string expression = "a" + string.Concat(Enumerable.Repeat(".x", 100_000));

		await Assert.That(() => GlslParser.ParseExpression(expression)).Throws<GlslTranslationException>().WithMessageContaining(TooDeep, StringComparison.Ordinal);
	}

	[Test]
	public async Task DeeplyNestedStatementsAreAnError()
	{
		const int Count = 100_000;
		string source = "void main()\n{\n" + string.Concat(Enumerable.Repeat("if (a) ", Count)) + "a = 1.0;\n}\n";

		await Assert.That(() => GlslParser.Parse(source)).Throws<GlslTranslationException>().WithMessageContaining(TooDeep, StringComparison.Ordinal);
	}
}
