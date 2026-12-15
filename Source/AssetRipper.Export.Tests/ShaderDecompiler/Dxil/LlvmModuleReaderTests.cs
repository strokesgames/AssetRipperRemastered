using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for reading LLVM modules and DXIL containers built by <see cref="DxilModuleBuilder"/>.
/// </summary>
internal class LlvmModuleReaderTests
{
	[Test]
	public async Task FunctionsAreNamedFromTheSymbolTable()
	{
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		builder.Operation("loadInput.f32", builder.Float, builder.Int32, builder.Int32, builder.Int8, builder.Int32);
		builder.Return();

		LlvmModule module = LlvmModuleReader.Read(builder.Build());

		using (Assert.Multiple())
		{
			await Assert.That(module.Triple).IsEqualTo("dxil-ms-dx");
			await Assert.That(module.Version).IsEqualTo(1);
			await Assert.That(module.Functions.Select(f => f.Name)).IsEquivalentTo(new string[] { "main", "dx.op.loadInput.f32" });
			await Assert.That(module.Functions[0].IsDeclaration).IsFalse();
			await Assert.That(module.Functions[1].IsDeclaration).IsTrue();
		}
	}

	[Test]
	public async Task RelativeOperandsResolveToTheirValues()
	{
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		DxilModuleBuilder.Value three = builder.Constant(3f);
		DxilModuleBuilder.Value sum = builder.Binary(0, three, three);
		builder.Binary(2, sum, three);
		builder.Return();

		LlvmFunction main = LlvmModuleReader.Read(builder.Build()).Functions[0];
		LlvmInstruction add = main.Blocks[0].Instructions[0];
		LlvmInstruction multiply = main.Blocks[0].Instructions[1];

		using (Assert.Multiple())
		{
			await Assert.That(add.Operands[0] is LlvmConstant { FloatValue: 3.0 }).IsTrue();
			await Assert.That(multiply.Operands[0]).IsSameReferenceAs(add);
			await Assert.That(multiply.Type.Kind).IsEqualTo(LlvmTypeKind.Float);
			await Assert.That((LlvmBinaryOpcode)multiply.SubOpcode).IsEqualTo(LlvmBinaryOpcode.Mul);
		}
	}

	[Test]
	[Arguments(0L)]
	[Arguments(5L)]
	[Arguments(-5L)]
	[Arguments(2147483647L)]
	public async Task SignedIntegerConstantsAreDecoded(long value)
	{
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		DxilModuleBuilder.Value constant = builder.Int(value);
		builder.Binary(0, constant, constant);
		builder.Return();

		LlvmFunction main = LlvmModuleReader.Read(builder.Build()).Functions[0];

		await Assert.That(((LlvmConstant)main.Blocks[0].Instructions[0].Operands[0]).IntegerValue).IsEqualTo(value);
	}

	[Test]
	public async Task ArrayTypeOfItselfIsRejected()
	{
		DxilModuleBuilder builder = new();
		int next = builder.EntryType + 1;
		int array = builder.AddType(11, 4, (ulong)next);
		builder.DefineEntry("main");
		builder.Return();

		using (Assert.Multiple())
		{
			await Assert.That(array).IsEqualTo(next);
			await Assert.That(() => LlvmModuleReader.Read(builder.Build())).Throws<DxilException>().WithMessageContaining("referred to before it is defined", StringComparison.Ordinal);
		}
	}

	[Test]
	public async Task PointerToALaterArrayIsRejected()
	{
		DxilModuleBuilder builder = new();
		int pointer = builder.AddType(8, (ulong)(builder.EntryType + 2), 0);
		builder.ArrayType(4, pointer);
		builder.DefineEntry("main");
		builder.Return();

		await Assert.That(() => LlvmModuleReader.Read(builder.Build())).Throws<DxilException>().WithMessageContaining("referred to before it is defined", StringComparison.Ordinal);
	}

	[Test]
	public async Task NamedStructMayHoldAPointerToItself()
	{
		// LLVM writes the pointer before the struct it points to, so the pointer refers to a later entry.
		DxilModuleBuilder builder = new();
		int pointer = builder.AddType(8, (ulong)(builder.EntryType + 2), 0);
		int node = builder.AddNamedStruct("struct.Node", builder.Float, pointer);
		builder.DefineEntry("main");
		builder.Return();

		LlvmModule module = LlvmModuleReader.Read(builder.Build());

		using (Assert.Multiple())
		{
			await Assert.That(node).IsEqualTo(pointer + 1);
			await Assert.That(module.Functions[0].Name).IsEqualTo("main");
		}
	}

	[Test]
	public async Task StructWithoutANameThatHoldsAPointerToItselfIsWrittenWithAnEllipsis()
	{
		LlvmType node = new();
		node.Kind = LlvmTypeKind.Struct;
		LlvmType pointer = new();
		pointer.Kind = LlvmTypeKind.Pointer;
		pointer.ElementType = node;
		node.Members.Add(pointer);

		await Assert.That(node.ToString()).Contains("...");
	}

	[Test]
	public async Task StructWithoutANameWhoseMembersAllPointToItIsWrittenShort()
	{
		// Every struct level within the depth limit writes each member again: 4^8 innermost structs here, and with a few dozen
		// members a text too long to ever finish.
		LlvmType node = new();
		node.Kind = LlvmTypeKind.Struct;
		LlvmType pointer = new();
		pointer.Kind = LlvmTypeKind.Pointer;
		pointer.ElementType = node;
		for (int i = 0; i < 4; i++)
		{
			node.Members.Add(pointer);
		}

		string text = node.ToString();

		using (Assert.Multiple())
		{
			await Assert.That(text.Length).IsLessThan(2048);
			await Assert.That(text).StartsWith("{ { { ");
			await Assert.That(text).Contains("...");
		}
	}

	[Test]
	public async Task NestedStructsThatShareTheirMembersAreWrittenShort()
	{
		// Sixteen levels of structs that each hold the level below twice describe 2^16 floats.
		LlvmType level = new();
		level.Kind = LlvmTypeKind.Float;
		for (int i = 0; i < 16; i++)
		{
			LlvmType pair = new();
			pair.Kind = LlvmTypeKind.Struct;
			pair.Members.Add(level);
			pair.Members.Add(level);
			level = pair;
		}

		string text = level.ToString();

		await Assert.That(text.Length).IsLessThan(2048);
	}

	[Test]
	public async Task AggregateConstantThatContainsItselfIsRejected()
	{
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		int pair = builder.ArrayType(2, builder.Float);
		DxilModuleBuilder.Value self = builder.Forward(pair);
		DxilModuleBuilder.Value aggregate = builder.Aggregate(pair, builder.Constant(1f), self);
		DxilModuleBuilder.Bind(self, aggregate);
		builder.Return();

		await Assert.That(() => LlvmModuleReader.Read(builder.Build())).Throws<DxilException>().WithMessageContaining("part of itself", StringComparison.Ordinal);
	}

	[Test]
	public async Task AggregateConstantMayReferToALaterConstant()
	{
		// LLVM sorts constants by type, so an aggregate can come before its elements.
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		int pair = builder.ArrayType(2, builder.Float);
		DxilModuleBuilder.Value later = builder.Forward(builder.Float);
		DxilModuleBuilder.Value aggregate = builder.Aggregate(pair, later, later);
		DxilModuleBuilder.Bind(later, builder.Constant(2f));
		builder.Global(pair, aggregate);
		builder.Return();

		LlvmModule module = LlvmModuleReader.Read(builder.Build());
		LlvmConstant initializer = (LlvmConstant)module.Globals[0].Initializer!;

		await Assert.That(initializer.Elements[1] is LlvmConstant { FloatValue: 2.0 }).IsTrue();
	}

	[Test]
	public async Task PhiNodesMayReferToValuesDefinedLater()
	{
		DxilModuleBuilder builder = new();
		builder.DefineEntry("main");
		builder.SetBlockCount(3);
		DxilModuleBuilder.Value zero = builder.Constant(0f);
		DxilModuleBuilder.Value one = builder.Constant(1f);
		DxilModuleBuilder.Value condition = builder.Int(1, builder.Int1);
		builder.Branch(1);
		DxilModuleBuilder.Value next = builder.Forward(builder.Float);
		DxilModuleBuilder.Value phi = builder.Phi(builder.Float, (zero, 0), (next, 1));
		DxilModuleBuilder.Bind(next, builder.Binary(0, phi, one));
		builder.Branch(condition, 1, 2);
		builder.Return();

		LlvmFunction main = LlvmModuleReader.Read(builder.Build()).Functions[0];
		LlvmInstruction readPhi = main.Blocks[1].Instructions[0];
		LlvmInstruction add = main.Blocks[1].Instructions[1];

		using (Assert.Multiple())
		{
			await Assert.That(readPhi.Opcode).IsEqualTo(LlvmOpcode.Phi);
			await Assert.That(readPhi.Operands[1]).IsSameReferenceAs(add);
			await Assert.That(readPhi.Targets.Select(t => t.Index)).IsEquivalentTo(new int[] { 0, 1 });
			await Assert.That(main.Blocks[1].Successors.Select(s => s.Index)).IsEquivalentTo(new int[] { 1, 2 });
			await Assert.That(main.Blocks[1].Predecessors.Select(p => p.Index)).IsEquivalentTo(new int[] { 0, 1 });
		}
	}

	[Test]
	public async Task NamedMetadataResolvesNodesStringsAndValues()
	{
		DxilModuleBuilder builder = new();
		DxilModuleBuilder.Value main = builder.DefineEntry("main");
		builder.Return();
		int node = builder.MetadataNode(builder.MetadataValue(main), builder.MetadataString("main"), null, builder.MetadataInt(42));
		builder.NamedMetadata("dx.entryPoints", node);

		LlvmModule module = LlvmModuleReader.Read(builder.Build());
		LlvmMetadataNode entry = (LlvmMetadataNode)module.GetNamedMetadata("dx.entryPoints").Single()!;

		using (Assert.Multiple())
		{
			await Assert.That(entry.Get(0) is LlvmMetadataValue { Value: LlvmFunction { Name: "main" } }).IsTrue();
			await Assert.That(entry.GetString(1)).IsEqualTo("main");
			await Assert.That(entry.Get(2)).IsNull();
			await Assert.That(entry.GetInteger(3)).IsEqualTo(42L);
		}
	}

	[Test]
	public async Task AnUnknownInstructionRecordIsRejected()
	{
		// The reader cannot know whether an unknown record has a value, so it must not skip it and misnumber the rest.
		await Assert.That(() => LlvmModuleReader.Read(BuildWithRecord(99))).Throws<DxilException>().WithMessageContaining("99", StringComparison.Ordinal);
	}

	[Test]
	public async Task DxilContainersAreRecognizedAndTheirBitcodeExtracted()
	{
		DxilTestShader shader = new(0);
		shader.Module.Return();
		byte[] bytes = shader.Build();

		DxilContainer container = DxilContainer.Parse(bytes);

		using (Assert.Multiple())
		{
			await Assert.That(DxilContainer.IsDxil(bytes)).IsTrue();
			await Assert.That(DxilContainer.IsDxil(DxilTestShader.Parts(("SHEX", new byte[8]), ("DXIL", new byte[8])))).IsFalse();
			await Assert.That(container.ShaderKind).IsEqualTo(DxilShaderKind.Pixel);
			await Assert.That(container.MajorVersion).IsEqualTo(6);
			await Assert.That(container.Bitcode[0]).IsEqualTo((byte)'B');
		}
	}

	[Test]
	public async Task EntrySignaturesAndResourcesAreReadFromMetadata()
	{
		DxilTestShader shader = new(0);
		shader.AddInput("TEXCOORD", 3, 0, 0, 2, 1, 2);
		shader.AddOutput("SV_Target", 0, 16, 64, 4, 0);
		shader.AddTexture(2, 7);
		shader.AddConstantBuffer(1, 48);
		shader.AddSampler(4, true);
		shader.Module.Return();
		DxilContainer container = DxilContainer.Parse(shader.Build());

		DxilModuleInfo info = DxilModuleInfo.Read(LlvmModuleReader.Read(container.Bitcode));
		DxilSignatureElement input = info.Inputs.Single();

		using (Assert.Multiple())
		{
			await Assert.That(info.EntryFunction.Name).IsEqualTo("main");
			await Assert.That(info.ShaderModelKind).IsEqualTo("ps");
			await Assert.That(input.SemanticName).IsEqualTo("TEXCOORD");
			await Assert.That(input.SemanticIndices).IsEquivalentTo(new int[] { 3 });
			await Assert.That(input.StartRow).IsEqualTo(1);
			await Assert.That(input.StartColumn).IsEqualTo(2);
			await Assert.That(input.Columns).IsEqualTo(2);
			await Assert.That(info.Outputs.Single().SemanticKind).IsEqualTo(DxilSemanticKind.Target);
			await Assert.That(info.FindResource(DxilResourceClass.ShaderResource, 0)!.Kind).IsEqualTo(DxilResourceKind.Texture2DArray);
			await Assert.That(info.FindResource(DxilResourceClass.ShaderResource, 0)!.LowerBound).IsEqualTo(2);
			await Assert.That(info.FindResource(DxilResourceClass.ConstantBuffer, 0)!.SizeInBytes).IsEqualTo(48);
			await Assert.That(info.FindResource(DxilResourceClass.Sampler, 0)!.IsComparisonSampler).IsTrue();
		}
	}

	private static byte[] BuildWithRecord(uint code)
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(8, 3);
		writer.Record(1, 1);
		writer.EnterBlock(17, 4);
		writer.Record(1, 2);
		writer.Record(2);
		writer.Record(21, 0, 0);
		writer.ExitBlock();
		writer.Record(8, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
		writer.EnterBlock(12, 4);
		writer.Record(1, 1);
		writer.Record(code, 0);
		writer.ExitBlock();
		writer.ExitBlock();
		return writer.ToArray();
	}
}
