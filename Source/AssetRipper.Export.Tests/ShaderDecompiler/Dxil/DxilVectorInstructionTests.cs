using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;
using Value = AssetRipper.Export.Tests.ShaderDecompiler.Dxil.DxilModuleBuilder.Value;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// The LLVM vector instructions insertelement, extractelement and shufflevector on synthetic programs.
/// </summary>
internal class DxilVectorInstructionTests
{
	[Test]
	public async Task ElementsInsertedAtConstantIndicesAreReadInPlace()
	{
		// v = <x, y, 0, 0>; return v.yx shuffled with <3, 4>.
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int float4 = m.VectorType(4, m.Float);
		Value x = LoadInput(shader, 0);
		Value y = LoadInput(shader, 1);
		Value vector = m.InsertElement(m.InsertElement(m.Undef(float4), x, m.Int(0)), y, m.Int(1));
		Value constants = m.Data(float4, Bits(3f), Bits(4f), Bits(5f), Bits(6f));
		Value shuffled = m.ShuffleVector(vector, constants, m.Data(m.VectorType(4, m.Int32), 1, 0, 4, 7), float4);
		StoreOutputs(shader, i => m.ExtractElement(shuffled, m.Int(i), m.Float));

		UShaderProgram program = Convert(shader);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(hlsl).Contains("o.color.xy = i.texcoord0.yx;");
			await Assert.That(hlsl).Contains("o.color.zw = float2(3.0, 6.0);");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ADynamicExtractSelectsItsElementWithConditionalMoves()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int float4 = m.VectorType(4, m.Float);
		Value index = m.Cast(3, LoadInput(shader, 1), m.Int32);
		Value constants = m.Data(float4, Bits(1f), Bits(2f), Bits(3f), Bits(4f));
		Value element = m.ExtractElement(constants, index, m.Float);
		StoreOutputs(shader, _ => element);

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.MoveConditional)).IsEqualTo(3);
			await DxilRoundTrip.AssertCompilesWithFxc(DxilRoundTrip.WriteFragment(program));
		}
	}

	[Test]
	public async Task ADynamicInsertReplacesTheElementItSelects()
	{
		DxilTestShader shader = PixelShader();
		DxilModuleBuilder m = shader.Module;
		int float2 = m.VectorType(2, m.Float);
		Value index = m.Cast(3, LoadInput(shader, 1), m.Int32);
		Value vector = m.InsertElement(m.Data(float2, Bits(1f), Bits(2f)), LoadInput(shader, 0), index);
		StoreOutputs(shader, i => m.ExtractElement(vector, m.Int(i & 1), m.Float));

		UShaderProgram program = Convert(shader);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.MoveConditional)).IsEqualTo(2);
			await DxilRoundTrip.AssertCompilesWithFxc(DxilRoundTrip.WriteFragment(program));
		}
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

	private static Value LoadInput(DxilTestShader shader, int column)
	{
		DxilModuleBuilder m = shader.Module;
		return m.Call(m.Operation("loadInput.f32", m.Float, m.Int32, m.Int32, m.Int8, m.Int32), 4, m.Int(0), m.Int(0), m.Int(column, m.Int8), m.Undef(m.Int32))!;
	}

	private static void StoreOutputs(DxilTestShader shader, Func<int, Value> value)
	{
		DxilModuleBuilder m = shader.Module;
		for (int i = 0; i < 4; i++)
		{
			m.Call(m.Operation("storeOutput.f32", m.Void, m.Int32, m.Int32, m.Int8, m.Float), 5, m.Int(0), m.Int(0), m.Int(i, m.Int8), value(i));
		}
		m.Return();
	}

	private static UShaderProgram Convert(DxilTestShader shader)
	{
		return DxilProgramConverter.Convert(shader.Build(), new ShaderParameters()).Program;
	}
}
