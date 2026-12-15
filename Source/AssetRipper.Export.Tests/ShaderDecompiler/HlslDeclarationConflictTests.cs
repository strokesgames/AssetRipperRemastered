using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for declarations that only some variants have and whose names other variants declare elsewhere.
/// </summary>
internal class HlslDeclarationConflictTests
{
	[Test]
	public async Task BufferIsNotSharedWhenAnotherVariantDeclaresItsMemberAsAGlobal()
	{
		// Single-pass stereo reads the stereo matrices from $Globals, the instanced and multiview variants from a cbuffer.
		HlslDeclarationBuilder.Stage globals = CreateStage("$Globals", 0);
		HlslDeclarationBuilder.Stage stereo = CreateStage("UnityStereoGlobals", 1);

		HlslDeclarationBuilder builder = new([[globals], [stereo], [stereo]]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("unity_StereoMatrixVP");
			await Assert.That(builder.VariantDeclarations[0]).Contains("float4x4 unity_StereoMatrixVP[2];");
			await Assert.That(builder.VariantDeclarations[0]).DoesNotContain("cbuffer UnityStereoGlobals");
			await Assert.That(builder.VariantDeclarations[1]).Contains("cbuffer UnityStereoGlobals");
			await Assert.That(builder.VariantDeclarations[2]).Contains("cbuffer UnityStereoGlobals");
		}
	}

	[Test]
	public async Task BufferIsSharedWhenNoNameIsDeclaredTwice()
	{
		HlslDeclarationBuilder.Stage stereo = CreateStage("UnityStereoGlobals", 1);
		HlslDeclarationBuilder.Stage plain = new(new UShaderProgram(), new ShaderParameters());

		HlslDeclarationBuilder builder = new([[stereo], [plain]]);
		builder.Build(0);

		await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityStereoGlobals");
	}

	[Test]
	public async Task ConflictInTheLastOfManyVariantsKeepsTheBufferPerVariant()
	{
		// Passes such as the Standard shader's have thousands of variants, so each variant's names are collected only once.
		// This checks that a conflict in the last variant is still found, not how often the names are collected.
		HlslDeclarationBuilder.Stage stereo = CreateStage("UnityStereoGlobals", 1);
		HlslDeclarationBuilder.Stage plain = new(new UShaderProgram(), new ShaderParameters());
		HlslDeclarationBuilder.Stage globals = CreateStage("$Globals", 0);
		List<IReadOnlyList<HlslDeclarationBuilder.Stage>> variants = [];
		for (int i = 0; i < 1000; i++)
		{
			variants.Add(i % 2 == 0 ? [stereo] : [plain]);
		}
		variants.Add([globals]);

		HlslDeclarationBuilder builder = new(variants);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("cbuffer UnityStereoGlobals");
			await Assert.That(builder.VariantDeclarations[0]).Contains("cbuffer UnityStereoGlobals");
			await Assert.That(builder.VariantDeclarations[1]).DoesNotContain("unity_StereoMatrixVP");
			await Assert.That(builder.VariantDeclarations[1000]).Contains("float4x4 unity_StereoMatrixVP[2];");
		}
	}

	private static HlslDeclarationBuilder.Stage CreateStage(string bufferName, int register)
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer(bufferName, 128, false,
			[new ConstantBufferParameter("unity_StereoMatrixVP", ShaderParamType.Float, 4, 4, true, 2, 0)], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding(bufferName, register, 0));
		UShaderProgram program = new();
		program.ConstantBufferSizes[register] = 8;
		return new HlslDeclarationBuilder.Stage(program, parameters);
	}
}
