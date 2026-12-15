using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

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

		await Assert.That(() => SmolvDecoder.Decode(encoded)).Throws<SpirvException>().WithMessageContaining("version 2", StringComparison.Ordinal);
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
	public async Task TypeDeclarationsKeepTheirOperands()
	{
		SpirvBuilder b = new();
		uint boolean = b.Bool;
		uint float4 = b.Vector(b.Float, 4);
		uint matrix = b.Matrix(float4, 3);
		uint image = b.Image(b.Float, SpirvDim.Cube, depth: true, arrayed: true);
		uint array = b.Array(float4, 5, 16);
		uint block = b.Struct(b.Int, array);
		uint pointer = b.Pointer(SpirvStorageClass.Uniform, block);
		(uint function, _) = b.BeginFunction(b.Void, b.UInt);
		b.Do(SpirvOp.Return);
		b.EndFunction();

		SpirvModule module = SpirvModule.Parse(b.Build());
		SpirvType signed = module.GetType(b.Int);
		SpirvType unsigned = module.GetType(b.UInt);
		SpirvType vector = module.GetType(float4);
		SpirvType matrixType = module.GetType(matrix);
		SpirvType imageType = module.GetType(image);
		SpirvType arrayType = module.GetType(array);
		SpirvType blockType = module.GetType(block);
		SpirvType pointerType = module.GetType(pointer);
		SpirvType functionType = module.GetType(module.Functions[function].Declaration[3]);

		using (Assert.Multiple())
		{
			await Assert.That(signed.Kind).IsEqualTo(SpirvTypeKind.Int);
			await Assert.That(signed.Width).IsEqualTo(32);
			await Assert.That(signed.Signed).IsTrue();
			await Assert.That(unsigned.Signed).IsFalse();
			await Assert.That(module.GetType(boolean).Width).IsEqualTo(32);
			await Assert.That(vector.ElementType).IsEqualTo(b.Float);
			await Assert.That(vector.Count).IsEqualTo(4);
			await Assert.That(matrixType.Kind).IsEqualTo(SpirvTypeKind.Matrix);
			await Assert.That(matrixType.ElementType).IsEqualTo(float4);
			await Assert.That(matrixType.Count).IsEqualTo(3);
			await Assert.That(imageType.ElementType).IsEqualTo(b.Float);
			await Assert.That(imageType.Dim).IsEqualTo(SpirvDim.Cube);
			await Assert.That(imageType.Depth).IsEqualTo(1u);
			await Assert.That(imageType.Arrayed).IsTrue();
			await Assert.That(imageType.Multisampled).IsFalse();
			await Assert.That(imageType.Sampled).IsEqualTo(1u);
			await Assert.That(arrayType.ElementType).IsEqualTo(float4);
			await Assert.That(arrayType.Count).IsEqualTo(5);
			await Assert.That(blockType.Members).IsEquivalentTo(new uint[] { b.Int, array }, CollectionOrdering.Matching);
			await Assert.That(pointerType.StorageClass).IsEqualTo(SpirvStorageClass.Uniform);
			await Assert.That(pointerType.ElementType).IsEqualTo(block);
			await Assert.That(functionType.Kind).IsEqualTo(SpirvTypeKind.Function);
			await Assert.That(functionType.ElementType).IsEqualTo(b.Void);
			await Assert.That(functionType.Members).IsEquivalentTo(new uint[] { b.UInt }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task VectorTypeOfItselfIsRejected()
	{
		// A vector whose component type is itself would make the converter's walk down to the scalar type loop forever.
		SpirvBuilder b = new();
		uint vector = b.NewId();
		b.RawType(SpirvOp.TypeVector, vector, vector, 4);

		await Assert.That(() => SpirvModule.Parse(b.Build())).Throws<SpirvException>().WithMessageContaining("not a type declared before it", StringComparison.Ordinal);
	}

	[Test]
	public async Task StructThatContainsItselfIsRejected()
	{
		SpirvBuilder b = new();
		uint block = b.NewId();
		b.RawType(SpirvOp.TypeStruct, block, b.Float, block);

		await Assert.That(() => SpirvModule.Parse(b.Build())).Throws<SpirvException>().WithMessageContaining("not a type declared before it", StringComparison.Ordinal);
	}

	[Test]
	public async Task CompositeConstantThatContainsItselfIsRejected()
	{
		SpirvBuilder b = new();
		uint float2 = b.Vector(b.Float, 2);
		uint constant = b.NewId();
		// OpConstantComposite %float2 %constant %constant %constant
		b.RawType(SpirvOp.ConstantComposite, float2, constant, constant, constant);

		await Assert.That(() => SpirvModule.Parse(b.Build())).Throws<SpirvException>().WithMessageContaining("not defined before it", StringComparison.Ordinal);
	}

	[Test]
	public async Task IdDefinedTwiceIsRejected()
	{
		// A second definition would replace a type that earlier types already refer to.
		SpirvBuilder b = new();
		uint scalar = b.Float;
		b.Vector(scalar, 4);
		b.RawType(SpirvOp.TypeVector, scalar, scalar, 2);

		await Assert.That(() => SpirvModule.Parse(b.Build())).Throws<SpirvException>().WithMessageContaining("defined twice", StringComparison.Ordinal);
	}

	[Test]
	public async Task ForwardDeclaredPointerMayBeUsedBeforeItsDeclaration()
	{
		SpirvBuilder b = new();
		uint pointer = b.NewId();
		const uint PhysicalStorageBuffer = 5349;
		b.RawType(SpirvOp.TypeForwardPointer, pointer, PhysicalStorageBuffer);
		uint node = b.Struct(b.Float, pointer);
		b.RawType(SpirvOp.TypePointer, pointer, PhysicalStorageBuffer, node);

		SpirvModule module = SpirvModule.Parse(b.Build());

		using (Assert.Multiple())
		{
			await Assert.That(module.GetType(node).Members).IsEquivalentTo(new uint[] { b.Float, pointer }, CollectionOrdering.Matching);
			await Assert.That(module.GetType(pointer).ElementType).IsEqualTo(node);
		}
	}

	[Test]
	[Arguments(SpirvOp.TypeVector)]
	[Arguments(SpirvOp.TypeMatrix)]
	public async Task ForwardDeclaredIdThatIsNotAPointerIsRejected(SpirvOp op)
	{
		// Announced as a pointer, a vector or matrix of itself would pass the order check and make the converter's walk down
		// to the scalar type loop forever.
		SpirvBuilder b = new();
		uint self = b.NewId();
		const uint PhysicalStorageBuffer = 5349;
		b.RawType(SpirvOp.TypeForwardPointer, self, PhysicalStorageBuffer);
		b.RawType(op, self, self, 4);

		await Assert.That(() => SpirvModule.Parse(b.Build())).Throws<SpirvException>().WithMessageContaining("not a pointer", StringComparison.Ordinal);
	}

	[Test]
	[Arguments(31, "Opaque")]
	[Arguments(4472, null)]
	[Arguments(5341, null)]
	public async Task PointerToAnEarlierTypeTheReaderDoesNotModelIsAccepted(int opcode, string? name)
	{
		// OpTypeOpaque, OpTypeRayQueryKHR and OpTypeAccelerationStructureKHR: only a stage that uses the type fails.
		SpirvBuilder b = new();
		uint unmodeled = b.NewId();
		b.RawType((SpirvOp)opcode, unmodeled, name is null ? [] : SpirvBuilder.Text(name));
		uint pointer = b.Pointer(SpirvStorageClass.UniformConstant, unmodeled);

		SpirvModule module = SpirvModule.Parse(b.Build());

		using (Assert.Multiple())
		{
			await Assert.That(module.GetType(pointer).ElementType).IsEqualTo(unmodeled);
			await Assert.That(() => module.GetType(unmodeled)).Throws<SpirvException>().WithMessageContaining("is not a type", StringComparison.Ordinal);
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
