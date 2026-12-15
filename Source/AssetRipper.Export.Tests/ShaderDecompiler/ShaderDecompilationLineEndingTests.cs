using AssetRipper.ShaderDecompiler;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests that decompiled shader text ends its lines the same way whatever line endings the source checkout had.
/// </summary>
internal class ShaderDecompilationLineEndingTests
{
	[Test]
	public async Task HelperTextFromACrlfCheckoutIsWrittenWithLineFeeds()
	{
		// A raw string literal compiled from a CRLF checkout, copied into otherwise line-feed text.
		string text = "Pass\n{\n\tfloat4 helper(float4 x)\r\n\t{\r\n\t\treturn x;\r\n\t}\n}\n";

		string normalized = ShaderDecompilation.NormalizeLineEndings(text);

		using (Assert.Multiple())
		{
			await Assert.That(normalized).DoesNotContain("\r");
			await Assert.That(normalized).IsEqualTo("Pass\n{\n\tfloat4 helper(float4 x)\n\t{\n\t\treturn x;\n\t}\n}\n");
		}
	}
}
