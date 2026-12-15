using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Tests for reading Unity Vulkan programs: the stage table, SMOL-V decoding and the SPIR-V module reader.
/// </summary>
internal class SpirvReadingTests
{
	/// <summary>
	/// A module with the instruction forms SMOL-V encodes specially: decorations, runs of member offsets, loads, access chains
	/// and short and long vector shuffles.
	/// </summary>
	private static uint[] EncodingSample()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint float2 = b.Vector(b.Float, 2);
		(uint block, _) = b.UniformBlock(1, 3, (float4, 0), (float4, 16), (b.Float, 32), (float2, 40));
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "in_POSITION0");
		uint output = b.Location(SpirvStorageClass.Output, float4, 0);
		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint row = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, block, b.IntConstant(1)));
		uint swizzled = b.Op(SpirvOp.VectorShuffle, float4, value, row, 3, 2, 1, 0);
		uint mixed = b.Op(SpirvOp.VectorShuffle, float4, swizzled, row, 0, 5, 6, 0xFFFFFFFF);
		b.Store(output, b.Op(SpirvOp.FMul, float4, mixed, swizzled));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Vertex, main, input, output);
		return b.Build();
	}

	[Test]
	public async Task SmolvDecodesBackToTheOriginalModule()
	{
		uint[] original = EncodingSample();
		byte[] encoded = SmolvEncoder.Encode(original);

		uint[] decoded = SmolvDecoder.Decode(encoded);

		using (Assert.Multiple())
		{
			await Assert.That(SmolvDecoder.IsSmolv(encoded)).IsTrue();
			await Assert.That(encoded.Length).IsLessThan(original.Length * 4).Because("SMOL-V is a compression");
			await Assert.That(decoded).IsEquivalentTo(original, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task TruncatedSmolvThrows()
	{
		byte[] encoded = SmolvEncoder.Encode(EncodingSample());

		await Assert.That(() => SmolvDecoder.Decode(encoded.AsSpan(0, encoded.Length - 7))).Throws<SpirvException>();
	}

	[Test]
	public async Task NewerSmolvVersionsAreRejected()
	{
		byte[] encoded = SmolvEncoder.Encode(EncodingSample());
		encoded[7] = 2;

		await Assert.That(() => SmolvDecoder.Decode(encoded)).Throws<SpirvException>().WithMessageContaining("version 2");
	}

	[Test]
	public async Task StagesAreFoundThroughTheTableAlthoughTheFragmentDataComesFirst()
	{
		// Unity stores the fragment stage before the vertex stage; the word at offset 12 is the fragment offset, not a header size.
		uint[] vertex = EncodingSample();
		byte[] fragment = VulkanTestPrograms.PassThroughVertex();
		byte[] data = VulkanTestPrograms.ProgramData(SmolvEncoder.Encode(vertex), fragment);

		UnityVulkanProgram program = UnityVulkanProgram.Read(data, VulkanTestPrograms.Unity6);

		using (Assert.Multiple())
		{
			await Assert.That(program.GetStages()).IsEquivalentTo(new ShaderType[] { ShaderType.Vertex, ShaderType.Fragment }, CollectionOrdering.Matching);
			await Assert.That(program.GetSpirv(ShaderType.Vertex)).IsEquivalentTo(vertex, CollectionOrdering.Matching);
			await Assert.That(program.GetSpirv(ShaderType.Fragment).Length).IsEqualTo(fragment.Length / 4);
			await Assert.That(program.HasStage(ShaderType.Geometry)).IsFalse();
		}
	}

	[Test]
	public async Task ProgramsBefore2019_3HaveFiveStageSlots()
	{
		byte[] data = VulkanTestPrograms.ProgramData(SmolvEncoder.Encode(EncodingSample()), null, 5);

		UnityVulkanProgram program = UnityVulkanProgram.Read(data, new UnityVersion(2019, 2, 0));

		using (Assert.Multiple())
		{
			await Assert.That(program.SlotCount).IsEqualTo(5);
			await Assert.That(program.GetStages()).IsEquivalentTo(new ShaderType[] { ShaderType.Vertex }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task StageSlotOutsideTheDataThrows()
	{
		byte[] data = VulkanTestPrograms.ProgramData(SmolvEncoder.Encode(EncodingSample()), null);
		data[8] = 0xFF;
		data[9] = 0xFF;

		await Assert.That(() => UnityVulkanProgram.Read(data, VulkanTestPrograms.Unity6)).Throws<SpirvException>();
	}

	[Test]
	public async Task ModuleReaderIndexesNamesDecorationsAndBlocks()
	{
		SpirvModule module = SpirvModule.Parse(EncodingSample());
		SpirvEntryPoint entryPoint = module.EntryPoints[0];
		uint input = entryPoint.Interface[0];
		SpirvInstruction block = module.GlobalVariables.First(v => (SpirvStorageClass)v[2] == SpirvStorageClass.Uniform);
		SpirvType blockType = module.GetType(module.GetType(block[0]).ElementType);

		using (Assert.Multiple())
		{
			await Assert.That(entryPoint.Model).IsEqualTo(SpirvExecutionModel.Vertex);
			await Assert.That(module.GetName(input)).IsEqualTo("in_POSITION0");
			await Assert.That(module.GetDecorationValue(input, SpirvDecoration.Location)).IsEqualTo(0u);
			await Assert.That(module.GetDecorationValue(block[1], SpirvDecoration.Binding)).IsEqualTo(3u);
			await Assert.That(module.GetMemberDecorationValue(blockType.Id, 3, SpirvDecoration.Offset)).IsEqualTo(40u);
			await Assert.That(module.Functions[entryPoint.Function].Blocks.Count).IsEqualTo(1);
			await Assert.That(module.Functions[entryPoint.Function].Blocks[0].Terminator.Op).IsEqualTo(SpirvOp.Return);
		}
	}

	[Test]
	public async Task InvalidInstructionLengthThrows()
	{
		uint[] words = EncodingSample();
		words[5] &= 0xFFFF;

		await Assert.That(() => SpirvModule.Parse(words)).Throws<SpirvException>();
	}
}
