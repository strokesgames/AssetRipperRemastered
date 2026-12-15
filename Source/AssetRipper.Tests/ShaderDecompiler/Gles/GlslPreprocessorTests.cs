using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the GLSL preprocessor.
/// </summary>
internal class GlslPreprocessorTests
{
	[Test]
	public async Task StageMacroSelectsItsSection()
	{
		string source = "#ifdef VERTEX\nvertex code\n#endif\n#ifdef FRAGMENT\nfragment code\n#endif\n";

		GlslPreprocessorResult vertex = GlslPreprocessor.Process(source, ["VERTEX"]);
		GlslPreprocessorResult fragment = GlslPreprocessor.Process(source, ["FRAGMENT"]);

		using (Assert.Multiple())
		{
			await Assert.That(vertex.Text).Contains("vertex code");
			await Assert.That(vertex.Text).DoesNotContain("fragment code");
			await Assert.That(fragment.Text).Contains("fragment code");
			await Assert.That(fragment.Text).DoesNotContain("vertex code");
		}
	}

	[Test]
	public async Task UnityLocationMacrosExpandWithTheirArgument()
	{
		string source = """
			#define UNITY_SUPPORTS_UNIFORM_LOCATION 1
			#if UNITY_SUPPORTS_UNIFORM_LOCATION
			#define UNITY_LOCATION(x) layout(location = x)
			#else
			#define UNITY_LOCATION(x)
			#endif
			UNITY_LOCATION(3) uniform mediump sampler2D _MainTex;
			""";

		GlslPreprocessorResult result = GlslPreprocessor.Process(source, []);

		await Assert.That(result.Text).Contains("layout(location = 3) uniform mediump sampler2D _MainTex;");
	}

	[Test]
	public async Task IfExpressionsEvaluateDefinedAndArithmetic()
	{
		string source = """
			#define LEVEL 2
			#if defined(LEVEL) && (LEVEL + 1) > 2 && !defined MISSING
			taken
			#elif 1
			not taken
			#endif
			#if UNKNOWN_IDENTIFIER
			unknown is zero
			#else
			else branch
			#endif
			""";

		GlslPreprocessorResult result = GlslPreprocessor.Process(source, []);

		using (Assert.Multiple())
		{
			await Assert.That(result.Text).Contains("taken");
			await Assert.That(result.Text).DoesNotContain("not taken");
			await Assert.That(result.Text).DoesNotContain("unknown is zero");
			await Assert.That(result.Text).Contains("else branch");
		}
	}

	[Test]
	public async Task VersionExtensionsAndCommentsAreHandled()
	{
		string source = "#version 300 es\n#extension GL_EXT_shader_texture_lod : enable\n/* block\ncomment */ int a; // line comment\n";

		GlslPreprocessorResult result = GlslPreprocessor.Process(source, []);

		using (Assert.Multiple())
		{
			await Assert.That(result.Version).IsEqualTo(300);
			await Assert.That(result.IsEs).IsTrue();
			await Assert.That(result.Extensions).Contains("GL_EXT_shader_texture_lod");
			await Assert.That(result.Text).Contains("int a;");
			await Assert.That(result.Text).DoesNotContain("comment");
		}
	}

	[Test]
	public async Task UnterminatedIfIsAnError()
	{
		await Assert.That(() => GlslPreprocessor.Process("#ifdef VERTEX\nint a;\n", ["VERTEX"])).Throws<GlslTranslationException>();
	}
}
