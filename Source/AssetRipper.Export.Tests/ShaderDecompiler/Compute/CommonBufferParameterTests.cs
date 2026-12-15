using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.SourceGenerated.Subclasses.BufferBindingParameter;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;
using AssetRipper.SourceGenerated.Subclasses.UAVParameter;
using ISamplerParameter = AssetRipper.SourceGenerated.Subclasses.SamplerParameter.ISamplerParameter;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// The buffers, views and inline samplers that Unity moves into a program's common parameters.
/// </summary>
internal class CommonBufferParameterTests
{
	[Test]
	public async Task CommonBuffersViewsAndSamplersAreNamed()
	{
		SerializedProgramParameters_2020_3_2 common = new();
		IBufferBindingParameter buffer = common.BufferParams.AddNew();
		buffer.NameIndex = 1;
		buffer.Index = 3;
		IUAVParameter view = common.UAVParams.AddNew();
		view.NameIndex = 2;
		view.Index = 1;
		view.OriginalIndex = 1;
		ISamplerParameter sampler = common.Samplers.AddNew();
		sampler.Sampler = 0x54;
		sampler.BindPoint = 2;
		Dictionary<int, string> names = [];
		names.Add(1, "vertices");
		names.Add(2, "_VoxelCounts");
		ShaderParameters own = new();
		own.Buffers.Add(new BufferBinding("coordFlip", 0, 0));

		ShaderParameters merged = CommonParameterMerger.Merge(own, common, names);

		using (Assert.Multiple())
		{
			await Assert.That(ShaderResourceNames.GetResourceName(merged, 3)).IsEqualTo("vertices");
			await Assert.That(ShaderResourceNames.GetResourceName(merged, 0)).IsEqualTo("coordFlip");
			await Assert.That(ShaderResourceNames.GetUavName(merged, 1)).IsEqualTo("_VoxelCounts");
			await Assert.That(merged.Samplers.Single().BindPoint).IsEqualTo(2);
			await Assert.That(merged.Samplers.Single().Sampler).IsEqualTo(0x54u);
			await Assert.That(own.Uavs).IsEmpty();
		}
	}
}
