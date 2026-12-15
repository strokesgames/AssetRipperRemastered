using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// ShaderLab that Unity 6000.0's parser rejected when decompiled shaders were imported, and how it is written now.
/// </summary>
internal class ShaderLabCompatibilityTests
{
	[Test]
	public async Task PropertyNumbersHaveNoExponent()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		AddProperty(shader, "_Small", SerializedPropertyType.Float, 1E-05f);
		AddProperty(shader, "_Large", SerializedPropertyType.Float, -1E+20f);
		AddProperty(shader, "_Range", SerializedPropertyType.Range, 0.5f, 1E-06f, 2f);
		AddProperty(shader, "_Vector", SerializedPropertyType.Vector, 2.5E-07f, 1f, 0f, 3E+21f);

		string text = ShaderDecompilation.Decompile(shader).Text;

		using (Assert.Multiple())
		{
			await Assert.That(text).Contains("_Small (\"_Small\", Float) = 0.00001");
			await Assert.That(text).Contains("_Large (\"_Large\", Float) = -100000002004087734272");
			await Assert.That(text).Contains("_Range (\"_Range\", Range(0.000001, 2)) = 0.5");
			await Assert.That(text).Contains("_Vector (\"_Vector\", Vector) = (0.00000025, 1, 0, 2999999989753887850496)");
			await Assert.That(text).DoesNotContain("E-").And.DoesNotContain("E+");
		}
	}

	[Test]
	[Arguments(6)]
	[Arguments(33)]
	[Arguments(0)]
	[Arguments(-1)]
	[Arguments(-70000)]
	public async Task IntegerPropertyDefaultsAreReadFromTheirBits(int value)
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		AddProperty(shader, "_Count", SerializedPropertyType.Int, BitConverter.Int32BitsToSingle(value));

		string text = ShaderDecompilation.Decompile(shader).Text;

		await Assert.That(text).Contains($"_Count (\"_Count\", Integer) = {value}");
	}

	[Test]
	public async Task IntegerPropertyStoredAsAFloatValueKeepsItsValue()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		AddProperty(shader, "_Count", SerializedPropertyType.Int, 12f);

		await Assert.That(ShaderDecompilation.Decompile(shader).Text).Contains("_Count (\"_Count\", Integer) = 12");
	}

	[Test]
	public async Task SubShaderWithoutPassesIsLeftOut()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		ISerializedSubShader subShader = shader.ParsedForm!.SubShaders.AddNew();
		subShader.Tags.Tags.Add("RenderType", "Opaque");
		subShader.LOD = 100;

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Text).DoesNotContain("SubShader {");
			await Assert.That(result.Text).Contains("// SubShader 0 has no passes in the build, so it is left out.");
			await Assert.That(result.Passes.Count).IsEqualTo(0);
		}
	}

	private static void AddProperty(IShader shader, string name, SerializedPropertyType type, float value0, float value1 = 0, float value2 = 0, float value3 = 0)
	{
		ISerializedProperty property = shader.ParsedForm!.PropInfo.Props.AddNew();
		property.Name = name;
		property.Description = name;
		property.Type = (int)type;
		property.DefValue_0_ = value0;
		property.DefValue_1_ = value1;
		property.DefValue_2_ = value2;
		property.DefValue_3_ = value3;
	}
}
