using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Usil;
using Value = AssetRipper.Export.Tests.ShaderDecompiler.Dxil.DxilModuleBuilder.Value;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// The mapping of single DXIL operations to HLSL function calls on synthetic programs: wave and quad operations, attribute
/// evaluation, sample positions, barriers and atomic operations.
/// </summary>
internal class DxilShaderModel6OperationTests
{
	[Test]
	[Arguments(119, 0, 0, "WaveActiveSum")]
	[Arguments(119, 1, 0, "WaveActiveProduct")]
	[Arguments(119, 2, 0, "WaveActiveMin")]
	[Arguments(119, 3, 0, "WaveActiveMax")]
	[Arguments(121, 0, 0, "WavePrefixSum")]
	[Arguments(121, 1, 0, "WavePrefixProduct")]
	public async Task WaveArithmeticCallsItsHlslFunction(int opcode, int operation, int sign, string name)
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value x = LoadInput(shader, 0);
		Value result = m.Call(m.Operation(opcode == 119 ? "waveActiveOp.f32" : "wavePrefixOp.f32", m.Float, m.Float, m.Int8, m.Int8), opcode, x, m.Int(operation, m.Int8), m.Int(sign, m.Int8))!;
		StoreOutputs(shader, result);

		UShaderProgram program = Convert(shader);
		UsilInstruction call = SingleIntrinsic(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(call.Intrinsic!.Name).IsEqualTo(name);
			await Assert.That(call.Intrinsic.ResultKind).IsEqualTo(UsilValueKind.Float);
			await Assert.That(program.RequiredFeatures).Contains("WaveMath");
			await Assert.That(WriteFragment(program)).Contains($"{name}(");
		}
	}

	[Test]
	[Arguments(0, UsilValueKind.Int)]
	[Arguments(1, UsilValueKind.UInt)]
	public async Task IntegerWaveMinimumKeepsItsSignedness(int sign, UsilValueKind kind)
	{
		// The signed and unsigned minimum of the same bits differ; HLSL picks them by the argument type.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value x = m.Cast(4, LoadInput(shader, 0), m.Int32);
		Value result = m.Call(m.Operation("waveActiveOp.i32", m.Int32, m.Int32, m.Int8, m.Int8), 119, x, m.Int(2, m.Int8), m.Int(sign, m.Int8))!;
		StoreOutputs(shader, m.Cast(6, result, m.Float));

		UsilInstruction call = SingleIntrinsic(Convert(shader));

		using (Assert.Multiple())
		{
			await Assert.That(call.Intrinsic!.Name).IsEqualTo("WaveActiveMin");
			await Assert.That(call.Intrinsic.ArgumentKinds[0]).IsEqualTo(kind);
			await Assert.That(call.Intrinsic.ResultKind).IsEqualTo(kind);
		}
	}

	[Test]
	[Arguments(0, "QuadReadAcrossX")]
	[Arguments(1, "QuadReadAcrossY")]
	[Arguments(2, "QuadReadAcrossDiagonal")]
	public async Task QuadOperationsReadAcrossTheQuad(int operation, string name)
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value result = m.Call(m.Operation("quadOp.f32", m.Float, m.Float, m.Int8), 123, LoadInput(shader, 0), m.Int(operation, m.Int8))!;
		StoreOutputs(shader, result);

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(SingleIntrinsic(program).Intrinsic!.Name).IsEqualTo(name);
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "QuadShuffle" });
		}
	}

	[Test]
	public async Task WaveVotesTestTheirConditionAndStoreAMask()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value condition = m.Compare(2, LoadInput(shader, 0), m.Constant(0.5f));
		Value any = m.Call(m.Operation("waveAnyTrue", m.Int1, m.Int1), 113, condition)!;
		StoreOutputs(shader, m.Select(any, m.Constant(1f), m.Constant(0f)));

		UShaderProgram program = Convert(shader);
		UsilInstruction call = SingleIntrinsic(program);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(call.Intrinsic!.Name).IsEqualTo("WaveActiveAnyTrue");
			await Assert.That(call.Intrinsic.ArgumentKinds[0]).IsEqualTo(UsilValueKind.Bool);
			await Assert.That(call.Intrinsic.ResultKind).IsEqualTo(UsilValueKind.Bool);
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "WaveVote" });
			await Assert.That(hlsl).Contains("(WaveActiveAnyTrue(");
			await Assert.That(hlsl).Contains("!= 0u)) ? 0xFFFFFFFFu : 0u");
		}
	}

	[Test]
	public async Task ABallotSelectsTheWordsTheProgramUses()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int fourWords = m.AddNamedStruct("dx.types.fouri32", m.Int32, m.Int32, m.Int32, m.Int32);
		Value condition = m.Compare(2, LoadInput(shader, 0), m.Constant(0.5f));
		Value ballot = m.Call(m.Operation("waveActiveBallot", fourWords, m.Int1), 116, condition)!;
		Value low = m.Extract(ballot, 0, m.Int32);
		Value third = m.Extract(ballot, 2, m.Int32);
		StoreOutputs(shader, m.Cast(5, m.Binary(12, low, third), m.Float));

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(SingleIntrinsic(program).DestOperand!.Mask).IsEquivalentTo(new int[] { 0, 2 });
			await Assert.That(WriteFragment(program)).Contains(").xz");
		}
	}

	[Test]
	[Arguments(110, "WaveIsFirstLane", "WaveBasic")]
	[Arguments(111, "WaveGetLaneIndex", "WaveBasic")]
	[Arguments(112, "WaveGetLaneCount", "WaveBasic")]
	public async Task WaveQueriesWithoutArgumentsCallTheirFunction(int opcode, string name, string feature)
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int type = opcode == 110 ? m.Int1 : m.Int32;
		Value result = m.Call(m.Operation(name, type), opcode)!;
		StoreOutputs(shader, m.Cast(5, result, m.Float));

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(SingleIntrinsic(program).Intrinsic!.Name).IsEqualTo(name);
			await Assert.That(program.RequiredFeatures).Contains(feature);
		}
	}

	[Test]
	public async Task CountsOfActiveAndPrefixLanesNeedBallots()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value condition = m.Compare(2, LoadInput(shader, 0), m.Constant(0.5f));
		Value all = m.Call(m.Operation("waveAllOp", m.Int32, m.Int1), 135, condition)!;
		Value prefix = m.Call(m.Operation("wavePrefixOp", m.Int32, m.Int1), 136, condition)!;
		StoreOutputs(shader, m.Cast(5, m.Binary(0, all, prefix), m.Float));

		UShaderProgram program = Convert(shader);
		List<string> names = program.Instructions.Where(i => i.InstructionType == UsilInstructionType.Intrinsic).Select(i => i.Intrinsic!.Name).ToList();

		using (Assert.Multiple())
		{
			await Assert.That(names).IsEquivalentTo(new string[] { "WaveActiveCountBits", "WavePrefixCountBits" });
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "WaveBallot" });
		}
	}

	[Test]
	[Arguments(89, "EvaluateAttributeCentroid")]
	[Arguments(88, "EvaluateAttributeAtSample")]
	[Arguments(87, "EvaluateAttributeSnapped")]
	public async Task AttributeEvaluationReadsTheInputAttributeItself(int opcode, string name)
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value result = opcode switch
		{
			89 => m.Call(m.Operation("evalCentroid.f32", m.Float, m.Int32, m.Int32, m.Int8), opcode, m.Int(0), m.Int(0), m.Int(1, m.Int8))!,
			88 => m.Call(m.Operation("evalSampleIndex.f32", m.Float, m.Int32, m.Int32, m.Int8, m.Int32), opcode, m.Int(0), m.Int(0), m.Int(1, m.Int8), m.Int(2))!,
			_ => m.Call(m.Operation("evalSnapped.f32", m.Float, m.Int32, m.Int32, m.Int8, m.Int32, m.Int32), opcode, m.Int(0), m.Int(0), m.Int(1, m.Int8), m.Int(1), m.Int(-1))!,
		};
		StoreOutputs(shader, result);

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).IsEmpty();
			await Assert.That(hlsl).Contains($"{name}(i.texcoord0.y");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task TheRenderTargetSamplePositionIsAFloat2()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int position = m.AddNamedStruct("dx.types.SamplePos", m.Float, m.Float);
		Value result = m.Call(m.Operation("renderTargetGetSamplePosition", position, m.Int32), 76, m.Int(1))!;
		Value count = m.Call(m.Operation("renderTargetGetSampleCount", m.Int32), 77)!;
		StoreOutputs(shader, m.Binary(0, m.Extract(result, 1, m.Float), m.Cast(5, count, m.Float)));

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(hlsl).Contains("GetRenderTargetSamplePosition(1).y");
			await Assert.That(hlsl).Contains("GetRenderTargetSampleCount()");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	[Arguments(2, "DeviceMemoryBarrier")]
	[Arguments(3, "DeviceMemoryBarrierWithGroupSync")]
	[Arguments(4, "DeviceMemoryBarrier")]
	[Arguments(8, "GroupMemoryBarrier")]
	[Arguments(9, "GroupMemoryBarrierWithGroupSync")]
	[Arguments(10, "AllMemoryBarrier")]
	[Arguments(11, "AllMemoryBarrierWithGroupSync")]
	public async Task BarrierModesBecomeTheirHlslBarrier(int mode, string name)
	{
		// The modes are DXC's: 1 syncs the group, 2 fences UAVs globally, 4 in the group, 8 fences group shared memory.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.Call(m.Operation("barrier", m.Void, m.Int32), 80, m.Int(mode));
		StoreOutputs(shader, LoadInput(shader, 0));

		UShaderProgram program = Convert(shader);
		UsilInstruction call = SingleIntrinsic(program);

		using (Assert.Multiple())
		{
			await Assert.That(call.Intrinsic!.Name).IsEqualTo(name);
			await Assert.That(call.DestOperand).IsNull();
			await Assert.That(WriteFragment(program)).Contains($"{name}();");
		}
	}

	[Test]
	public async Task AnAtomicAddOnAStructuredBufferReturnsTheOriginalValue()
	{
		DxilTestShader shader = PixelShader();
		shader.AddView(1, 12, stride: 8);
		DxilModuleBuilder m = shader.Module;
		Value view = CreateHandle(shader, 1, 0, 1);
		Value original = m.Call(m.Operation("atomicBinOp.i32", m.Int32, m.Handle, m.Int32, m.Int32, m.Int32, m.Int32, m.Int32), 78,
			view, m.Int(0), m.Int(3), m.Int(4), m.Undef(m.Int32), m.Int(1))!;
		StoreOutputs(shader, m.Cast(5, original, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(hlsl).Contains("InterlockedAdd(_Uav1[3u].data[1], 1u, atomic0);");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task AnUnusedAtomicOnARawBufferIsAMethodCallWithoutResult()
	{
		DxilTestShader shader = PixelShader();
		shader.AddView(1, 11);
		DxilModuleBuilder m = shader.Module;
		Value view = CreateHandle(shader, 1, 0, 1);
		m.Call(m.Operation("atomicBinOp.i32", m.Int32, m.Handle, m.Int32, m.Int32, m.Int32, m.Int32, m.Int32), 78,
			view, m.Int(2), m.Int(16), m.Undef(m.Int32), m.Undef(m.Int32), m.Int(8));
		StoreOutputs(shader, LoadInput(shader, 0));

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("_Uav1.InterlockedOr(16u, 8u);");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task AnAtomicOnATypedTextureDeclaresAScalarElement()
	{
		DxilTestShader shader = PixelShader();
		shader.AddView(1, 2, 4);
		DxilModuleBuilder m = shader.Module;
		Value view = CreateHandle(shader, 1, 0, 1);
		Value x = m.Cast(3, LoadInput(shader, 0), m.Int32);
		Value original = m.Call(m.Operation("atomicBinOp.i32", m.Int32, m.Handle, m.Int32, m.Int32, m.Int32, m.Int32, m.Int32), 78,
			view, m.Int(4), x, x, m.Undef(m.Int32), m.Int(-5))!;
		StoreOutputs(shader, m.Cast(6, original, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Uavs[1].ElementType).IsEqualTo("int");
			await Assert.That(hlsl).Contains("RWTexture2D<int>");
			await Assert.That(hlsl).Contains("InterlockedMin(_Uav1[");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ACompareExchangeWithoutUsesIsACompareStore()
	{
		DxilTestShader shader = PixelShader();
		shader.AddView(1, 12);
		DxilModuleBuilder m = shader.Module;
		Value view = CreateHandle(shader, 1, 0, 1);
		m.Call(m.Operation("atomicCompareExchange.i32", m.Int32, m.Handle, m.Int32, m.Int32, m.Int32, m.Int32, m.Int32), 79,
			view, m.Int(0), m.Int(0), m.Undef(m.Int32), m.Int(5), m.Int(6));
		StoreOutputs(shader, LoadInput(shader, 0));

		string hlsl = WriteFragment(Convert(shader));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("InterlockedCompareStore(_Uav1[0u].data[0], 5u, 6u);");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ASignedMinimumOnAStructuredBufferIsACompareExchangeLoop()
	{
		// The elements are declared as uint, so InterlockedMin would compare them unsigned.
		DxilTestShader shader = PixelShader();
		shader.AddView(1, 12);
		DxilModuleBuilder m = shader.Module;
		Value view = CreateHandle(shader, 1, 0, 1);
		Value x = m.Cast(4, LoadInput(shader, 0), m.Int32);
		Value original = m.Call(m.Operation("atomicBinOp.i32", m.Int32, m.Handle, m.Int32, m.Int32, m.Int32, m.Int32, m.Int32), 78,
			view, m.Int(4), m.Int(0), m.Int(0), m.Undef(m.Int32), x)!;
		StoreOutputs(shader, m.Cast(6, original, m.Float));

		string hlsl = WriteFragment(Convert(shader));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("InterlockedCompareExchange(_Uav1[0u].data[0], atomic0, asuint(min(asint(atomic0), ");
			await Assert.That(hlsl).DoesNotContain("InterlockedMin");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ShaderModel6FeaturesMakeThePassUseDxc()
	{
		UShaderProgram vertex = new();
		UShaderProgram fragment = new();
		fragment.RequiredFeatures.Add("WaveMath");
		fragment.RequiredFeatures.Add("QuadShuffle");

		using (Assert.Multiple())
		{
			await Assert.That(ShaderModel6Pragmas.Build([vertex, null])).IsEmpty();
			await Assert.That(ShaderModel6Pragmas.Build([vertex, fragment])).IsEquivalentTo(new string[]
			{
				"#pragma use_dxc", "#pragma require QuadShuffle WaveMath", "#pragma exclude_renderers gles3 glcore",
			});
		}
	}

	[Test]
	public async Task AProgramWithWaveOperationsIsDescribedAsShaderModel6()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		StoreOutputs(shader, m.Call(m.Operation("quadOp.f32", m.Float, m.Float, m.Int8), 123, LoadInput(shader, 0), m.Int(0, m.Int8))!);

		Dx11ConvertedProgram converted = DxilProgramConverter.Convert(shader.Build(), new ShaderParameters());

		await Assert.That(PassProgramWriter.GetProfile(converted.Container!.Program)).IsEqualTo("ps_6_0");
	}

	private static UsilInstruction SingleIntrinsic(UShaderProgram program)
	{
		return program.Instructions.Single(i => i.InstructionType == UsilInstructionType.Intrinsic);
	}

	private static DxilTestShader PixelShader()
	{
		DxilTestShader shader = new(0);
		shader.AddInput("TEXCOORD", 0, 0, 0, 2, 0);
		shader.AddOutput("SV_Target", 0, 16, 64, 4, 0);
		return shader;
	}

	private static Value CreateHandle(DxilTestShader shader, int resourceClass, int rangeId, int register)
	{
		DxilModuleBuilder m = shader.Module;
		return m.Call(m.Operation("createHandle", m.Handle, m.Int8, m.Int32, m.Int32, m.Int1), 57, m.Int(resourceClass, m.Int8), m.Int(rangeId), m.Int(register), m.Int(0, m.Int1))!;
	}

	private static Value LoadInput(DxilTestShader shader, int column)
	{
		DxilModuleBuilder m = shader.Module;
		return m.Call(m.Operation("loadInput.f32", m.Float, m.Int32, m.Int32, m.Int8, m.Int32), 4, m.Int(0), m.Int(0), m.Int(column, m.Int8), m.Undef(m.Int32))!;
	}

	private static void StoreOutputs(DxilTestShader shader, Value value)
	{
		DxilModuleBuilder m = shader.Module;
		for (int i = 0; i < 4; i++)
		{
			m.Call(m.Operation("storeOutput.f32", m.Void, m.Int32, m.Int32, m.Int8, m.Float), 5, m.Int(0), m.Int(0), m.Int(i, m.Int8), value);
		}
		m.Return();
	}

	private static UShaderProgram Convert(DxilTestShader shader)
	{
		return DxilProgramConverter.Convert(shader.Build(), new ShaderParameters()).Program;
	}

	private static string WriteFragment(UShaderProgram program)
	{
		return DxilRoundTrip.WriteFragment(program);
	}
}
