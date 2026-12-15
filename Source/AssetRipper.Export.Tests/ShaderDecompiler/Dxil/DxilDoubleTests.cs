using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;
using Value = AssetRipper.Export.Tests.ShaderDecompiler.Dxil.DxilModuleBuilder.Value;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// 64-bit values on synthetic programs: two uint words per double or 64-bit integer, computed with asdouble and asuint or
/// as uint64_t.
/// </summary>
internal class DxilDoubleTests
{
	[Test]
	public async Task DoubleArithmeticIsWrittenInDoublePrecision()
	{
		// return (float)((double)x * 2.0 + (double)x);
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int doubleType = m.AddType(4);
		Value x = m.Cast(8, LoadInput(shader, 0), doubleType);
		Value product = m.Binary(2, x, m.DoubleConstant(2.0, doubleType));
		Value sum = m.Binary(0, product, x);
		StoreOutputs(shader, m.Cast(7, sum, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(hlsl).Contains("(double)(i.texcoord0.x)");
			await Assert.That(hlsl).Contains("2.0L");
			await Assert.That(hlsl).Contains("(float)(asdouble(");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ADoubleCarriedAroundALoopKeepsBothWords()
	{
		// double d = 1; do { d *= 1.5; i++; } while (i < n); return (float)d;
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int doubleType = m.AddType(4);
		m.SetBlockCount(3);
		Value limit = m.Cast(3, LoadInput(shader, 0), m.Int32);
		m.Branch(1);
		Value nextIndex = m.Forward(m.Int32);
		Value nextValue = m.Forward(doubleType);
		Value index = m.Phi(m.Int32, (m.Int(0), 0), (nextIndex, 1));
		Value value = m.Phi(doubleType, (m.DoubleConstant(1.0, doubleType), 0), (nextValue, 1));
		DxilModuleBuilder.Bind(nextValue, m.Binary(2, value, m.DoubleConstant(1.5, doubleType)));
		DxilModuleBuilder.Bind(nextIndex, m.Binary(0, index, m.Int(1)));
		m.Branch(m.Compare(36, nextIndex, limit), 1, 2);
		StoreOutputs(shader, m.Cast(7, nextValue, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.Instructions.Where(i => i.InstructionType == UsilInstructionType.Move && i.DestOperand!.Mask.Length == 2)).IsNotEmpty();
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ADoubleRemainderIsReportedAsUnsupported()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int doubleType = m.AddType(4);
		Value x = m.Cast(8, LoadInput(shader, 0), doubleType);
		Value remainder = m.Binary(6, x, m.DoubleConstant(3.0, doubleType));
		StoreOutputs(shader, m.Cast(7, remainder, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions.Single()).Contains("64-bit");
			await Assert.That(hlsl).Contains("ERROR: unsupported DXIL instruction");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task SixtyFourBitIntegersAreComputedAsUInt64AndNeedDxc()
	{
		// uint64_t v = (uint64_t)(uint)x * 0x100000001; return (float)(uint)(v >> 32);
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int int64 = m.AddType(7, 64);
		Value x = m.Cast(1, m.Cast(3, LoadInput(shader, 0), m.Int32), int64);
		Value product = m.Binary(2, x, m.Int(0x100000001, int64));
		Value high = m.Cast(0, m.Binary(8, product, m.Int(32, int64)), m.Int32);
		StoreOutputs(shader, m.Cast(5, high, m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "Int64" });
			await Assert.That(hlsl).Contains("0x0000000100000001ull");
			await DxilRoundTrip.AssertCompilesWithDxc(hlsl);
		}
	}

	[Test]
	public async Task ABitCastBetweenADoubleAndA64BitIntegerKeepsTheWords()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int doubleType = m.AddType(4);
		int int64 = m.AddType(7, 64);
		Value bits = m.Cast(11, m.Cast(8, LoadInput(shader, 0), doubleType), int64);
		StoreOutputs(shader, m.Cast(5, m.Cast(0, bits, m.Int32), m.Float));

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await DxilRoundTrip.AssertCompilesWithDxc(DxilRoundTrip.WriteFragment(program));
		}
	}

	private static DxilTestShader PixelShader()
	{
		DxilTestShader shader = new(0);
		shader.AddInput("TEXCOORD", 0, 0, 0, 2, 0);
		shader.AddOutput("SV_Target", 0, 16, 64, 4, 0);
		return shader;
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
}
