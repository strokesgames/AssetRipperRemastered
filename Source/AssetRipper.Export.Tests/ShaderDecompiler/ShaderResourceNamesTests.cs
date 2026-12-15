using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for naming sampler registers, which Unity only accepts under a texture's name or an inline sampler state name.
/// </summary>
internal class ShaderResourceNamesTests
{
	[Test]
	public async Task SamplerOfAGlobalTextureIsNamedAfterTheTextureItSamples()
	{
		// Global textures such as _CameraDepthTexture are not material properties, so Unity records no sampler index for them.
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_MainTex", 0, 1, false, 2));
		parameters.Textures.Add(new TextureParameter("_CameraDepthTexture", 1, -1, false, 2));
		UShaderProgram program = new();
		AddTexture(program, 0);
		AddTexture(program, 1);
		program.Samplers[0] = false;
		program.Samplers[1] = false;
		UsilInstruction depthSample = Sample(program, 1, 0);
		UsilInstruction mainSample = Sample(program, 0, 1);

		new UsilResourceMetadder().Run(program, parameters);
		HlslDeclarationBuilder builder = new([[new HlslDeclarationBuilder.Stage(program, parameters)]]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(SamplerOperand(depthSample).MetadataName).IsEqualTo("sampler_CameraDepthTexture");
			await Assert.That(SamplerOperand(mainSample).MetadataName).IsEqualTo("sampler_MainTex");
			await Assert.That(builder.GlobalDeclarations).Contains("SamplerState sampler_CameraDepthTexture;");
			await Assert.That(builder.GlobalDeclarations).Contains("SamplerState sampler_MainTex;");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("sampler_Register");
			await Assert.That(UnitySamplerNameValidator.FindRejectedSamplers(builder.GlobalDeclarations)).IsEmpty();
		}
	}

	[Test]
	public async Task SharedSamplerIsNamedAfterTheFirstTextureInInstructionOrder()
	{
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_B", 0, -1, false, 2));
		parameters.Textures.Add(new TextureParameter("_A", 1, -1, false, 2));
		UShaderProgram program = new();
		program.Samplers[0] = false;
		Sample(program, 1, 0);
		Sample(program, 0, 0);

		Dictionary<int, string> names = ShaderResourceNames.GetSamplerNames(program, parameters);

		await Assert.That(names[0]).IsEqualTo("sampler_A");
	}

	[Test]
	public async Task TextureWhoseSamplerIsAnotherRegisterDoesNotNameASecondOne()
	{
		// _A owns s1, so naming s0 after it as well would declare sampler_A for two registers.
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_A", 0, 1, false, 2));
		parameters.Textures.Add(new TextureParameter("_B", 1, -1, false, 2));
		UShaderProgram program = new();
		program.Samplers[0] = false;
		program.Samplers[1] = false;
		Sample(program, 0, 0);
		Sample(program, 1, 0);
		Sample(program, 0, 1);

		Dictionary<int, string> names = ShaderResourceNames.GetSamplerNames(program, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(names[0]).IsEqualTo("sampler_B");
			await Assert.That(names[1]).IsEqualTo("sampler_A");
		}
	}

	[Test]
	public async Task SamplerOfOnlyUnnamedTexturesGetsUniqueInlineSamplerNames()
	{
		// A texture without metadata has a placeholder name, which Unity would not accept after "sampler".
		UShaderProgram program = new();
		program.Samplers[0] = false;
		program.Samplers[1] = true;
		program.Samplers[2] = false;
		Sample(program, 0, 0);
		Sample(program, 1, 1);

		Dictionary<int, string> names = ShaderResourceNames.GetSamplerNames(program, new ShaderParameters());

		using (Assert.Multiple())
		{
			await Assert.That(names[0]).IsEqualTo("sampler_linear_clamp");
			await Assert.That(names[1]).IsEqualTo("sampler_linear_clamp_compare");
			await Assert.That(names[2]).IsEqualTo("sampler_linear_clamp_s2");
			await Assert.That(names.Values.All(UnitySamplerNameValidator.IsInlineSamplerName)).IsTrue();
		}
	}

	[Test]
	public async Task MetadataNamesAreKept()
	{
		ShaderParameters parameters = new();
		parameters.Textures.Add(new TextureParameter("_MainTex", 0, 1, false, 2));
		parameters.Samplers.Add(new SamplerParameter(0x55, 0));
		UShaderProgram program = new();
		program.Samplers[0] = false;
		program.Samplers[1] = false;
		Sample(program, 0, 0);

		Dictionary<int, string> names = ShaderResourceNames.GetSamplerNames(program, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(names[0]).IsEqualTo("sampler_LinearClamp");
			await Assert.That(names[1]).IsEqualTo("sampler_MainTex");
		}
	}

	private static void AddTexture(UShaderProgram program, int register)
	{
		program.Resources[register] = new UsilResource(register, UsilResourceType.Texture2D, "float4", UsilValueKind.Float, 0, 0, false);
	}

	/// <summary>
	/// Adds a sample of t<paramref name="resource"/> through s<paramref name="sampler"/> to the program.
	/// </summary>
	private static UsilInstruction Sample(UShaderProgram program, int resource, int sampler)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = UsilInstructionType.Sample;
		instruction.DestOperand = Register(UsilOperandType.TempRegister, 0);
		instruction.SrcOperands.Add(Register(UsilOperandType.TempRegister, 1));
		instruction.SrcOperands.Add(Register(UsilOperandType.ResourceRegister, resource));
		instruction.SrcOperands.Add(Register(UsilOperandType.SamplerRegister, sampler));
		program.Instructions.Add(instruction);
		return instruction;
	}

	private static UsilOperand Register(UsilOperandType type, int register)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = [0, 1, 2, 3];
		return operand;
	}

	private static UsilOperand SamplerOperand(UsilInstruction instruction)
	{
		return instruction.SrcOperands.Single(o => o.OperandType == UsilOperandType.SamplerRegister);
	}
}
