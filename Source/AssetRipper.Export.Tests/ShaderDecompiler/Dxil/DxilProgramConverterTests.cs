using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;
using TUnit.Assertions.Enums;
using Value = AssetRipper.Export.Tests.ShaderDecompiler.Dxil.DxilModuleBuilder.Value;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// End-to-end tests of the DXIL path on synthetic DXIL programs: conversion to USIL, HLSL output and, on Windows, a
/// compile with FXC whose result is compared with FXC's program for the equivalent source.
/// </summary>
internal class DxilProgramConverterTests
{
	[Test]
	public async Task ASampledTextureTimesAConstantCompilesToTheProgramOfTheEquivalentSource()
	{
		DxilTestShader shader = PixelShader();
		shader.AddTexture(0);
		shader.AddConstantBuffer(0, 16);
		shader.AddSampler(0);
		DxilModuleBuilder m = shader.Module;
		Value texture = CreateHandle(shader, 0, 0, 0);
		Value sampler = CreateHandle(shader, 3, 0, 0);
		Value buffer = CreateHandle(shader, 2, 0, 0);
		Value u = LoadInput(shader, 0, 0);
		Value v = LoadInput(shader, 0, 1);
		Value sample = m.Call(m.Operation("sample.f32", m.ResourceResult, m.Handle, m.Handle, m.Float, m.Float, m.Float, m.Float, m.Int32, m.Int32, m.Int32, m.Float),
			60, texture, sampler, u, v, m.Undef(m.Float), m.Undef(m.Float), m.Int(0), m.Int(0), m.Undef(m.Int32), m.Undef(m.Float))!;
		Value row = m.Call(m.Operation("cbufferLoadLegacy.f32", m.ConstantBufferRow, m.Handle, m.Int32), 59, buffer, m.Int(0))!;
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, m.Binary(2, m.Extract(sample, i, m.Float), m.Extract(row, i, m.Float)));
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.Sample)).IsEqualTo(1);
			await AssertSameProgram(hlsl, """
				Texture2D t0 : register(t0);
				SamplerState s0 : register(s0);
				cbuffer CB0 : register(b0) { float4 c; };
				float4 frag(float2 uv : TEXCOORD0) : SV_Target { return t0.Sample(s0, uv) * c; }
				""");
		}
	}

	[Test]
	public async Task ShaderModel66HandlesAreResolvedFromTheirBinding()
	{
		// createHandleFromBinding + annotateHandle instead of createHandle; the texture is bound at t3.
		DxilTestShader shader = PixelShader();
		shader.AddTexture(3);
		shader.AddSampler(1);
		DxilModuleBuilder m = shader.Module;
		int binding = m.AddNamedStruct("dx.types.ResBind", m.Int32, m.Int32, m.Int32, m.Int8);
		int properties = m.AddNamedStruct("dx.types.ResourceProperties", m.Int32, m.Int32);
		Value fromBinding = m.Operation("createHandleFromBinding", m.Handle, binding, m.Int32, m.Int1);
		Value annotate = m.Operation("annotateHandle", m.Handle, m.Handle, properties);
		Value texture = m.Call(fromBinding, 217, m.Aggregate(binding, m.Int(3), m.Int(3), m.Int(0), m.Int(0, m.Int8)), m.Int(3), m.Int(0, m.Int1))!;
		texture = m.Call(annotate, 216, texture, m.Aggregate(properties, m.Int(2), m.Int(0)))!;
		Value sampler = m.Call(fromBinding, 217, m.Aggregate(binding, m.Int(1), m.Int(1), m.Int(0), m.Int(3, m.Int8)), m.Int(1), m.Int(0, m.Int1))!;
		sampler = m.Call(annotate, 216, sampler, m.Aggregate(properties, m.Int(14), m.Int(0)))!;
		Value sample = m.Call(m.Operation("sample.f32", m.ResourceResult, m.Handle, m.Handle, m.Float, m.Float, m.Float, m.Float, m.Int32, m.Int32, m.Int32, m.Float),
			60, texture, sampler, LoadInput(shader, 0, 0), LoadInput(shader, 0, 1), m.Undef(m.Float), m.Undef(m.Float), m.Int(0), m.Int(0), m.Undef(m.Int32), m.Undef(m.Float))!;
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, m.Extract(sample, i, m.Float));
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		UsilInstruction instruction = program.Instructions.Single(i => i.InstructionType == UsilInstructionType.Sample);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(instruction.SrcOperands[1].RegisterIndex).IsEqualTo(3);
			await Assert.That(instruction.SrcOperands[2].RegisterIndex).IsEqualTo(1);
			await AssertCompiles(WriteFragment(program));
		}
	}

	[Test]
	public async Task ABranchWithAPhiBecomesIfElse()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.SetBlockCount(4);
		Value x = LoadInput(shader, 0, 0);
		m.Branch(m.Compare(2, x, m.Constant(0.5f)), 1, 2);
		Value doubled = m.Binary(2, x, m.Constant(2f));
		m.Branch(3);
		Value incremented = m.Binary(0, x, m.Constant(1f));
		m.Branch(3);
		Value result = m.Phi(m.Float, (doubled, 1), (incremented, 2));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		List<UsilInstructionType> control = Control(program);

		using (Assert.Multiple())
		{
			await Assert.That(control).IsEquivalentTo(new UsilInstructionType[] { UsilInstructionType.IfTrue, UsilInstructionType.Else, UsilInstructionType.EndIf, UsilInstructionType.Return });
			await AssertCompiles(WriteFragment(program));
		}
	}

	[Test]
	public async Task ALoopWithLoopCarriedPhisBreaksWhenItsConditionFails()
	{
		// for (uint i = 0; i < n; i++) sum += i;
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.SetBlockCount(3);
		Value count = m.Cast(3, LoadInput(shader, 0, 0), m.Int32);
		m.Branch(1);
		Value nextIndex = m.Forward(m.Int32);
		Value nextSum = m.Forward(m.Float);
		Value index = m.Phi(m.Int32, (m.Int(0), 0), (nextIndex, 1));
		Value sum = m.Phi(m.Float, (m.Constant(0f), 0), (nextSum, 1));
		DxilModuleBuilder.Bind(nextSum, m.Binary(0, sum, m.Cast(5, index, m.Float)));
		DxilModuleBuilder.Bind(nextIndex, m.Binary(0, index, m.Int(1)));
		m.Branch(m.Compare(36, nextIndex, count), 1, 2);
		Value result = m.Phi(m.Float, (nextSum, 1));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(Control(program)).IsEquivalentTo(new UsilInstructionType[]
			{
				UsilInstructionType.Loop, UsilInstructionType.IfFalse, UsilInstructionType.Break, UsilInstructionType.EndIf, UsilInstructionType.EndLoop, UsilInstructionType.Return,
			});
			await AssertCompiles(WriteFragment(program));
		}
	}

	[Test]
	public async Task ALoopBreakFromInsideASwitchSetsAndTestsTheJumpFlag()
	{
		// uint i = 0; while (true) { switch (i & 3) { case 2: exit with i; default: i++; if (i >= x) exit with i; } }
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.SetBlockCount(4);
		Value limit = m.Cast(3, LoadInput(shader, 0, 0), m.Int32);
		m.Branch(1);
		Value next = m.Forward(m.Int32);
		Value index = m.Phi(m.Int32, (m.Int(0), 0), (next, 2));
		m.Switch(m.Binary(10, index, m.Int(3)), 2, (m.Int(2), 3));
		DxilModuleBuilder.Bind(next, m.Binary(0, index, m.Int(1)));
		m.Branch(m.Compare(36, next, limit), 1, 3);
		Value result = m.Phi(m.Int32, (index, 1), (next, 2));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, m.Cast(5, result, m.Float));
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(Control(program)).IsEquivalentTo(new UsilInstructionType[]
			{
				UsilInstructionType.Loop, UsilInstructionType.Break, UsilInstructionType.IfTrue, UsilInstructionType.Break, UsilInstructionType.EndIf,
				UsilInstructionType.Break, UsilInstructionType.IfTrue, UsilInstructionType.Break, UsilInstructionType.EndIf, UsilInstructionType.EndLoop,
				UsilInstructionType.Return,
			});
			await AssertCompiles(hlsl);
		}
	}

	[Test]
	public async Task PhisThatSwapValuesAreCopiedThroughScratchComponents()
	{
		// a and b trade places on every iteration; copying a then b in place would lose the old a.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.SetBlockCount(3);
		Value x = LoadInput(shader, 0, 0);
		m.Branch(1);
		Value nextA = m.Forward(m.Float);
		Value nextB = m.Forward(m.Float);
		Value a = m.Phi(m.Float, (m.Constant(1f), 0), (nextA, 1));
		Value b = m.Phi(m.Float, (m.Constant(2f), 0), (nextB, 1));
		DxilModuleBuilder.Bind(nextA, b);
		DxilModuleBuilder.Bind(nextB, a);
		m.Branch(m.Compare(4, a, x), 1, 2);
		StoreOutput(shader, 0, a);
		StoreOutput(shader, 1, b);
		StoreOutput(shader, 2, a);
		StoreOutput(shader, 3, b);
		m.Return();

		UShaderProgram program = Convert(shader);

		// Run the copies on the back edge symbolically: the phis were given the first two components, tmp0.x and tmp0.y.
		Dictionary<(int Register, int Component), string> state = [];
		state[(0, 0)] = "a";
		state[(0, 1)] = "b";
		int start = program.Instructions.FindIndex(i => i.InstructionType == UsilInstructionType.EndIf) + 1;
		foreach (UsilInstruction copy in program.Instructions.Skip(start).TakeWhile(i => i.InstructionType == UsilInstructionType.Move))
		{
			UsilOperand source = copy.SrcOperands[0];
			string[] values = source.Mask.Select(c => state.GetValueOrDefault((source.RegisterIndex, c), "?")).ToArray();
			for (int i = 0; i < values.Length; i++)
			{
				state[(copy.DestOperand!.RegisterIndex, copy.DestOperand.Mask[i])] = values[i];
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(state[(0, 0)]).IsEqualTo("b");
			await Assert.That(state[(0, 1)]).IsEqualTo("a");
		}
	}

	[Test]
	public async Task APhiWithAnUndefinedIncomingValueStartsAtZero()
	{
		// float last; for (uint i = 0; i < n; i++) { previous = last; last = i; } return previous; the first previous is undef.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		m.SetBlockCount(3);
		Value count = m.Cast(3, LoadInput(shader, 0, 0), m.Int32);
		m.Branch(1);
		Value nextIndex = m.Forward(m.Int32);
		Value nextLast = m.Forward(m.Float);
		Value index = m.Phi(m.Int32, (m.Int(0), 0), (nextIndex, 1));
		Value previous = m.Phi(m.Float, (m.Undef(m.Float), 0), (nextLast, 1));
		DxilModuleBuilder.Bind(nextLast, m.Cast(5, index, m.Float));
		DxilModuleBuilder.Bind(nextIndex, m.Binary(0, index, m.Int(1)));
		m.Branch(m.Compare(36, nextIndex, count), 1, 2);
		Value result = m.Phi(m.Float, (previous, 1));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		int loop = program.Instructions.FindIndex(i => i.InstructionType == UsilInstructionType.Loop);
		// The phis were given the first components in block order: index tmp0.x, previous tmp0.y. The component of previous
		// is written before the loop, so FXC never sees a read of a register no path wrote.
		bool cleared = program.Instructions.Take(loop).Any(i => i.InstructionType == UsilInstructionType.Move
			&& i.DestOperand is { OperandType: UsilOperandType.TempRegister, RegisterIndex: 0 } destination && destination.Mask.Contains(1)
			&& i.SrcOperands[0].IsImmediate);

		using (Assert.Multiple())
		{
			await Assert.That(loop).IsGreaterThan(0);
			await Assert.That(cleared).IsTrue().Because(string.Join("\n", program.Instructions));
			await AssertCompiles(WriteFragment(program));
		}
	}

	[Test]
	public async Task ALocalArrayBecomesAnIndexableTemporary()
	{
		// float a[4]; a[i] = x; return a[j];
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int arrayType = m.ArrayType(4, m.Float);
		Value one = m.Int(1);
		Value array = m.Alloca(arrayType, m.PointerType(arrayType), one);
		Value x = LoadInput(shader, 0, 0);
		Value i = m.Cast(3, x, m.Int32);
		Value j = m.Binary(0, i, one);
		m.Store(m.ElementPointer(arrayType, m.PointerType(m.Float), array, m.Int(0), m.Int(2)), x);
		m.Store(m.ElementPointer(arrayType, m.PointerType(m.Float), array, m.Int(0), i), x);
		Value loaded = m.Load(m.ElementPointer(arrayType, m.PointerType(m.Float), array, m.Int(0), j), m.Float);
		for (int c = 0; c < 4; c++)
		{
			StoreOutput(shader, c, loaded);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Locals.Any(l => l.IsArray && l.ArrayLength == 4)).IsTrue();
			await Assert.That(hlsl).Contains("xtmp0[2].x");
			await AssertCompiles(hlsl);
		}
	}

	[Test]
	public async Task AConstantGlobalArrayIsCopiedIntoAnIndexableTemporary()
	{
		// static const float table[4] = { 1, 2, 3, 4 }; return table[(uint)x];
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int arrayType = m.ArrayType(4, m.Float);
		Value table = m.Global(arrayType, m.Data(arrayType, Bits(1f), Bits(2f), Bits(3f), Bits(4f)));
		Value index = m.Cast(3, LoadInput(shader, 0, 0), m.Int32);
		Value element = m.Load(m.ElementPointer(arrayType, m.PointerType(m.Float), table, m.Int(0), index), m.Float);
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, element);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("xtmp0[0].x = 1.0;");
			await Assert.That(hlsl).Contains("xtmp0[3].x = 4.0;");
			await AssertCompiles(hlsl);
		}
	}

	[Test]
	[Arguments(14, "tan")]
	[Arguments(15, "acos")]
	[Arguments(16, "asin")]
	[Arguments(17, "atan")]
	[Arguments(18, "cosh")]
	[Arguments(19, "sinh")]
	[Arguments(20, "tanh")]
	public async Task TrigonometricIntrinsicsCompileToWhatFxcEmitsForThem(int opcode, string function)
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value result = m.Call(m.Operation("unary.f32", m.Float, m.Float), opcode, LoadInput(shader, 0, 0))!;
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await AssertSameProgram(WriteFragment(program), $"float4 frag(float2 uv : TEXCOORD0) : SV_Target {{ return {function}(uv.x); }}");
		}
	}

	[Test]
	public async Task FloatRemainderCompilesToWhatFxcEmitsForFmod()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value result = m.Binary(6, LoadInput(shader, 0, 0), LoadInput(shader, 0, 1));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		await AssertSameProgram(WriteFragment(Convert(shader)), "float4 frag(float2 uv : TEXCOORD0) : SV_Target { return fmod(uv.x, uv.y); }");
	}

	[Test]
	public async Task SignedRemainderCompilesToWhatFxcEmitsForTheModulusOperator()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value x = m.Cast(4, LoadInput(shader, 0, 0), m.Int32);
		Value y = m.Cast(4, LoadInput(shader, 0, 1), m.Int32);
		Value result = m.Cast(6, m.Binary(6, x, y), m.Float);
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		await AssertSameProgram(WriteFragment(Convert(shader)), "float4 frag(float2 uv : TEXCOORD0) : SV_Target { return (float)((int)uv.x % (int)uv.y); }");
	}

	[Test]
	[Arguments(33, 65536, 16)]
	[Arguments(33, 1, 0)]
	[Arguments(33, 0, -1)]
	[Arguments(34, -65536, 15)]
	[Arguments(34, 65536, 16)]
	public async Task FirstBitHighCountsFromTheMostSignificantBitLikeTheDxilOperation(int opcode, int bits, int expected)
	{
		// DXC lowers firstbithigh(x) to "r = FirstbitHi(x); r == -1 ? -1 : 31 - r". With a constant operand the compiler folds
		// the decompiled code, which shows the value it computes.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value raw = m.Call(m.Operation("unaryBits.i32", m.Int32, m.Int32), opcode, m.Int(bits))!;
		Value missing = m.Compare(32, raw, m.Int(-1));
		Value fromBottom = m.Select(missing, m.Int(-1), m.Binary(1, m.Int(31), raw));
		Value result = m.Cast(6, fromBottom, m.Float);
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, result);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);
		float[] output = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0"));

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(output).IsEquivalentTo(new float[] { expected, expected, expected, expected }, CollectionOrdering.Matching).Because(hlsl);
		}
	}

	[Test]
	public async Task AnUnsupportedOperationIsReportedAndTheOutputStillCompiles()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value lanes = m.Call(m.Operation("viewID.i32", m.Int32), 138)!;
		Value value = m.Cast(5, lanes, m.Float);
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, value);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions.Single()).Contains("ViewID");
			await Assert.That(hlsl).Contains("ERROR: unsupported DXIL instruction");
			await AssertCompiles(hlsl);
		}
	}

	[Test]
	public async Task AHandleThatAnnotatesItselfIsReportedAsUnsupported()
	{
		// Only malformed data wraps a handle in itself; the resource kind lookup must not follow the wrapper forever.
		DxilTestShader shader = PixelShader();
		shader.AddTexture(0);
		shader.AddSampler(0);
		DxilModuleBuilder m = shader.Module;
		int properties = m.AddNamedStruct("dx.types.ResourceProperties", m.Int32, m.Int32);
		Value annotate = m.Operation("annotateHandle", m.Handle, m.Handle, properties);
		Value self = m.Forward(m.Handle);
		Value texture = m.Call(annotate, 216, self, m.Aggregate(properties, m.Int(2), m.Int(0)))!;
		DxilModuleBuilder.Bind(self, texture);
		Value sampler = CreateHandle(shader, 3, 0, 0);
		Value sample = m.Call(m.Operation("sample.f32", m.ResourceResult, m.Handle, m.Handle, m.Float, m.Float, m.Float, m.Float, m.Int32, m.Int32, m.Int32, m.Float),
			60, texture, sampler, LoadInput(shader, 0, 0), LoadInput(shader, 0, 1), m.Undef(m.Float), m.Undef(m.Float), m.Int(0), m.Int(0), m.Undef(m.Int32), m.Undef(m.Float))!;
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, m.Extract(sample, i, m.Float));
		}
		m.Return();

		UShaderProgram program = Convert(shader);

		await Assert.That(program.UnsupportedInstructions).Contains(u => u.Contains("annotateHandle", StringComparison.Ordinal));
	}

	[Test]
	public async Task ADiscardTestsItsCondition()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		Value x = LoadInput(shader, 0, 0);
		m.Call(m.Operation("discard", m.Void, m.Int1), 82, m.Compare(4, x, m.Constant(0f)));
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, x);
		}
		m.Return();

		UShaderProgram program = Convert(shader);
		string hlsl = WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(Control(program)).IsEquivalentTo(new UsilInstructionType[] { UsilInstructionType.IfTrue, UsilInstructionType.Discard, UsilInstructionType.EndIf, UsilInstructionType.Return });
			await AssertCompiles(hlsl);
		}
	}

	[Test]
	public async Task AVertexPassThroughWritesWholeRegisters()
	{
		DxilTestShader shader = new(1);
		shader.AddInput("POSITION", 0, 0, 0, 4, 0);
		shader.AddOutput("SV_Position", 0, 3, 1, 4, 0);
		for (int i = 0; i < 4; i++)
		{
			StoreOutput(shader, i, LoadInput(shader, 0, i));
		}
		shader.Module.Return();

		UShaderProgram program = Convert(shader);
		UsilInstruction move = program.Instructions.First();

		using (Assert.Multiple())
		{
			await Assert.That(program.ShaderFunctionType).IsEqualTo(UShaderFunctionType.Vertex);
			await Assert.That(move.DestOperand!.OperandType).IsEqualTo(UsilOperandType.OutputRegister);
			await Assert.That(move.DestOperand.Mask).IsEquivalentTo(new int[] { 0, 1, 2, 3 });
			await Assert.That(move.SrcOperands[0].Mask).IsEquivalentTo(new int[] { 0, 1, 2, 3 });
		}
	}

	[Test]
	public async Task TheStandInContainerDescribesAShaderModel5ProgramWithTheOriginalSignatures()
	{
		DxilTestShader shader = PixelShader();
		StoreOutput(shader, 0, LoadInput(shader, 0, 0));
		shader.Module.Return();

		Dx11ConvertedProgram converted = DxilProgramConverter.Convert(shader.Build(), new ShaderParameters());
		DxbcContainer? container = converted.Container;
		await Assert.That(container).IsNotNull();

		using (Assert.Multiple())
		{
			await Assert.That(PassProgramWriter.GetProfile(container!.Program)).IsEqualTo("ps_5_0");
			await Assert.That(container.InputSignature.Elements.Single().SemanticName).IsEqualTo("TEXCOORD");
			await Assert.That(container.OutputSignature.Elements.Single().SemanticName).IsEqualTo("SV_Target");
		}
	}

	[Test]
	public async Task MovesIntoOneRegisterFromOneRowAreMerged()
	{
		List<UsilInstruction> instructions = [Move(1, 0, 2, 1), Move(1, 1, 2, 3), Move(1, 2, 3, 0)];

		DxilToUsil.MergeMoves(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(instructions.Count).IsEqualTo(2);
			await Assert.That(instructions[0].DestOperand!.Mask).IsEquivalentTo(new int[] { 0, 1 });
			await Assert.That(instructions[0].SrcOperands[0].Mask).IsEquivalentTo(new int[] { 1, 3 });
		}
	}

	[Test]
	public async Task AMoveThatReadsAComponentWrittenBeforeItIsNotMerged()
	{
		// tmp1.x = tmp1.y; tmp1.y = tmp1.x must not become tmp1.xy = tmp1.yx, which would swap them.
		List<UsilInstruction> instructions = [Move(1, 0, 1, 1), Move(1, 1, 1, 0)];

		DxilToUsil.MergeMoves(instructions);

		await Assert.That(instructions.Count).IsEqualTo(2);
	}

	private static ulong Bits(float value)
	{
		return (uint)BitConverter.SingleToInt32Bits(value);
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

	private static Value LoadInput(DxilTestShader shader, int id, int column)
	{
		DxilModuleBuilder m = shader.Module;
		return m.Call(m.Operation("loadInput.f32", m.Float, m.Int32, m.Int32, m.Int8, m.Int32), 4, m.Int(id), m.Int(0), m.Int(column, m.Int8), m.Undef(m.Int32))!;
	}

	private static void StoreOutput(DxilTestShader shader, int column, Value value)
	{
		DxilModuleBuilder m = shader.Module;
		m.Call(m.Operation("storeOutput.f32", m.Void, m.Int32, m.Int32, m.Int8, m.Float), 5, m.Int(0), m.Int(0), m.Int(column, m.Int8), value);
	}

	private static UShaderProgram Convert(DxilTestShader shader)
	{
		return DxilProgramConverter.Convert(shader.Build(), new ShaderParameters()).Program;
	}

	private static List<UsilInstructionType> Control(UShaderProgram program)
	{
		return program.Instructions.Select(i => i.InstructionType).Where(t => t is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse
			or UsilInstructionType.Else or UsilInstructionType.EndIf or UsilInstructionType.Loop or UsilInstructionType.EndLoop
			or UsilInstructionType.Break or UsilInstructionType.Continue or UsilInstructionType.Return or UsilInstructionType.Discard).ToList();
	}

	private static string WriteFragment(UShaderProgram fragment)
	{
		ShaderParameters parameters = new();
		HlslDeclarationBuilder declarations = new([[new HlslDeclarationBuilder.Stage(fragment, parameters)]]);
		declarations.Build(0);
		StringBuilder builder = new();
		builder.Append(declarations.GlobalDeclarations);
		builder.Append(declarations.VariantDeclarations[0]);
		new HlslVariantWriter(null, fragment).Write(builder, 0);
		return builder.ToString();
	}

	private static async Task AssertCompiles(string hlsl)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		D3DCompileResult result = D3DShaderCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0", []);
		await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
	}

	private static async Task AssertSameProgram(string hlsl, string reference)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		DxbcContainer expected = ShaderRoundTrip.Compile(reference, "frag", "ps_5_0");
		DxbcContainer actual = ShaderRoundTrip.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0");
		ProgramMatch match = ProgramComparer.Compare(expected, actual, new ShaderParameters());
		using (Assert.Multiple())
		{
			await Assert.That(match.InputSignatureMatches && match.OutputSignatureMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
			await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because(hlsl);
			await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
		}
	}

	private static UsilInstruction Move(int destinationRegister, int destinationComponent, int sourceRegister, int sourceComponent)
	{
		UsilInstruction move = new();
		move.InstructionType = UsilInstructionType.Move;
		UsilOperand destination = new();
		destination.OperandType = UsilOperandType.TempRegister;
		destination.RegisterIndex = destinationRegister;
		destination.Mask = [destinationComponent];
		UsilOperand source = new();
		source.OperandType = UsilOperandType.TempRegister;
		source.RegisterIndex = sourceRegister;
		source.Mask = [sourceComponent];
		move.DestOperand = destination;
		move.SrcOperands.Add(source);
		return move;
	}
}
