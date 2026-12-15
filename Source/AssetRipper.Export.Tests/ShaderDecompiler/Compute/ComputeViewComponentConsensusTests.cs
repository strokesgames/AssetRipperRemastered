using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Tests for <see cref="ComputeViewComponentConsensus"/>: which kernels take the component count of a view from the others.
/// </summary>
internal class ComputeViewComponentConsensusTests
{
	private static readonly UsilViewComponents Clear = new(UsilViewComponentEvidence.EqualConstants, 1);

	[Test]
	public async Task LoadingKernelTakesTheCountThatAStoringKernelShows()
	{
		(UShaderProgram load, ShaderParameters loadParameters) = Kernel("_Velocity", "float4", new(UsilViewComponentEvidence.Loads, 1));
		(UShaderProgram store, ShaderParameters storeParameters) = Kernel("_Velocity", "float2", new(UsilViewComponentEvidence.Stores, 2));
		(UShaderProgram alone, ShaderParameters aloneParameters) = Kernel("_Depth", "float4", new(UsilViewComponentEvidence.Loads, 1));
		(UShaderProgram other, ShaderParameters otherParameters) = Kernel("_Colors", "float4", new(UsilViewComponentEvidence.Loads, 2));

		ComputeViewComponentConsensus.Apply([(load, loadParameters), (store, storeParameters), (alone, aloneParameters), (other, otherParameters)]);

		using (Assert.Multiple())
		{
			await Assert.That(load.Uavs[0].ElementType).IsEqualTo("float2");
			await Assert.That(load.Instructions.Single().SrcOperands[2].ImmFloat).IsEquivalentTo([0f, 0f]);
			await Assert.That(alone.Uavs[0].ElementType).IsEqualTo("float");
			await Assert.That(other.Uavs[0].ElementType).IsEqualTo("float4").Because("a load of another lane shows more than one component, but not how many");
		}
	}

	[Test]
	[Arguments(new[] { 0, 0, 0, 0 }, 1)]
	[Arguments(new[] { 2, 3, 2, 2 }, 2)]
	[Arguments(new[] { 0, 1, 2, 0 }, 3)]
	[Arguments(new[] { 2, 1, 0, 3 }, 4)]
	[Arguments(new[] { 0, 1, 1, 1 }, 4)]
	public async Task StoredLanesPaddedWithTheFirstGiveTheComponentCount(int[] lanes, int expected)
	{
		await Assert.That(UsilTypedViews.GetStoredComponentCount(lanes)).IsEqualTo(expected);
	}

	[Test]
	public async Task ClearedViewTakesOneComponentFromAnotherKernel()
	{
		(UShaderProgram clear, ShaderParameters clearParameters) = Kernel("_Mask", "float4", Clear);
		(UShaderProgram write, ShaderParameters writeParameters) = Kernel("_Mask", "float", new(UsilViewComponentEvidence.Stores, 1));

		ComputeViewComponentConsensus.Apply([(clear, clearParameters), (write, writeParameters)]);
		UsilOperand stored = clear.Instructions.Single().SrcOperands[2];

		using (Assert.Multiple())
		{
			await Assert.That(clear.Uavs[0].ElementType).IsEqualTo("float");
			await Assert.That(stored.ImmFloat).IsEquivalentTo([0f]);
			await Assert.That(stored.Mask).IsEquivalentTo([0]);
			await Assert.That(write.Uavs[0].ElementType).IsEqualTo("float");
		}
	}

	[Test]
	public async Task ClearedViewKeepsFourComponentsWhenAnotherKernelShowsSeveral()
	{
		(UShaderProgram clear, ShaderParameters clearParameters) = Kernel("_Color", "float4", Clear);
		(UShaderProgram write, ShaderParameters writeParameters) = Kernel("_Color", "float4", new(UsilViewComponentEvidence.Stores, 4));

		ComputeViewComponentConsensus.Apply([(clear, clearParameters), (write, writeParameters)]);

		using (Assert.Multiple())
		{
			await Assert.That(clear.Uavs[0].ElementType).IsEqualTo("float4");
			await Assert.That(clear.Instructions.Single().SrcOperands[2].ImmFloat).IsEquivalentTo([0f, 0f, 0f, 0f]);
		}
	}

	[Test]
	public async Task ViewThatEveryKernelOnlyClearsGetsOneComponent()
	{
		(UShaderProgram first, ShaderParameters firstParameters) = Kernel("_Target", "uint4", Clear);
		(UShaderProgram unnamed, ShaderParameters unnamedParameters) = Kernel(null, "uint4", Clear);

		ComputeViewComponentConsensus.Apply([(first, firstParameters), (unnamed, unnamedParameters)]);

		using (Assert.Multiple())
		{
			await Assert.That(first.Uavs[0].ElementType).IsEqualTo("uint");
			await Assert.That(unnamed.Uavs[0].ElementType).IsEqualTo("uint");
		}
	}

	[Test]
	public async Task KernelsKeepTheCountTheirOwnUsesShow()
	{
		(UShaderProgram scalar, ShaderParameters scalarParameters) = Kernel("_Data", "float", new(UsilViewComponentEvidence.Stores, 1));
		(UShaderProgram vector, ShaderParameters vectorParameters) = Kernel("_Data", "float4", new(UsilViewComponentEvidence.Stores, 4));
		(UShaderProgram unused, ShaderParameters unusedParameters) = Kernel("_Other", "float4", default);

		ComputeViewComponentConsensus.Apply([(scalar, scalarParameters), (vector, vectorParameters), (unused, unusedParameters)]);

		using (Assert.Multiple())
		{
			await Assert.That(scalar.Uavs[0].ElementType).IsEqualTo("float");
			await Assert.That(vector.Uavs[0].ElementType).IsEqualTo("float4");
			await Assert.That(unused.Uavs[0].ElementType).IsEqualTo("float4");
		}
	}

	/// <summary>
	/// A kernel with a 2D view in u0 that it clears to zero, named <paramref name="name"/> in its metadata (or unnamed).
	/// </summary>
	private static (UShaderProgram Program, ShaderParameters Parameters) Kernel(string? name, string elementType, UsilViewComponents evidence)
	{
		UShaderProgram program = new();
		program.ShaderFunctionType = UShaderFunctionType.Compute;
		bool isFloat = elementType.StartsWith("float", StringComparison.Ordinal);
		UsilResource view = new(0, UsilResourceType.Texture2D, elementType, isFloat ? UsilValueKind.Float : UsilValueKind.UInt, 0, 0, true);
		program.Uavs[0] = view with { ComponentEvidence = evidence };

		UsilOperand target = new();
		target.OperandType = UsilOperandType.UavRegister;
		target.RegisterIndex = 0;
		target.Mask = [0, 1, 2, 3];
		UsilOperand address = new();
		address.OperandType = UsilOperandType.ImmediateInt;
		address.ImmInt = [0, 0];
		address.Mask = [0, 1];
		UsilOperand value = new();
		value.OperandType = UsilOperandType.ImmediateFloat;
		value.ImmFloat = [0f, 0f, 0f, 0f];
		value.Mask = [0, 1, 2, 3];
		UsilInstruction store = new();
		store.InstructionType = UsilInstructionType.StoreUavTyped;
		store.SrcOperands.Add(target);
		store.SrcOperands.Add(address);
		store.SrcOperands.Add(value);
		program.Instructions.Add(store);

		ShaderParameters parameters = new();
		if (name is not null)
		{
			parameters.Uavs.Add(new UavParameter(name, 0, 0));
		}
		return (program, parameters);
	}
}
