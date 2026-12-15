using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for the limits on DXIL array types and global initializers, whose sizes come from the module.
/// </summary>
internal class DxilArrayLimitTests
{
	[Test]
	public async Task ArrayCountsFromTheModuleCannotOverflow()
	{
		// [2^40 x [2^40 x float]] would overflow a 64-bit count if multiplied out.
		LlvmType huge = Array(Array(Float(), 1L << 40), 1L << 40);
		LlvmType small = Array(Array(Float(), 4), 3);

		using (Assert.Multiple())
		{
			await Assert.That(DxilToUsil.GetScalarCount(huge)).IsEqualTo(DxilToUsil.MaxArrayScalars + 1);
			await Assert.That(DxilToUsil.GetScalarCount(small)).IsEqualTo(12);
			await Assert.That(DxilToUsil.GetScalarCount(Array(Float(), -1))).IsEqualTo(-1);
		}
	}

	[Test]
	public async Task InitializerThatSharesItsElementsStopsWithAReportedError()
	{
		// Each level uses the level below twice and the leaf has no scalars, so a full walk would take 2^60 visits.
		LlvmConstant constant = new(Array(Float(), 0), LlvmConstantKind.Aggregate);
		for (int level = 0; level < 60; level++)
		{
			LlvmConstant parent = new(Array(Float(), 0), LlvmConstantKind.Aggregate);
			parent.Elements = [constant, constant];
			constant = parent;
		}
		List<LlvmConstant> scalars = [];
		int visits = 1000;

		await Assert.That(() => DxilToUsil.Flatten(constant, scalars, 16, ref visits)).Throws<DxilException>();
	}

	[Test]
	public async Task InitializerStopsAtTheArrayLength()
	{
		LlvmConstant data = new(Array(Float(), 8), LlvmConstantKind.Data);
		data.Data = [1, 2, 3, 4, 5, 6, 7, 8];
		LlvmConstant constant = new(Array(Float(), 16), LlvmConstantKind.Aggregate);
		constant.Elements = [data, data];
		List<LlvmConstant> scalars = [];
		int visits = 1000;

		DxilToUsil.Flatten(constant, scalars, 10, ref visits);

		await Assert.That(scalars.Count).IsEqualTo(10);
	}

	private static LlvmType Float()
	{
		LlvmType type = new();
		type.Kind = LlvmTypeKind.Float;
		return type;
	}

	private static LlvmType Array(LlvmType element, long count)
	{
		LlvmType type = new();
		type.Kind = LlvmTypeKind.Array;
		type.ElementType = element;
		type.Count = count;
		return type;
	}
}
