using AssetRipper.Import.Structure.Assembly.Managers;
using Cpp2IL.Core.ProcessingLayers;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

internal class AttributeReadingLayerTests
{
	[Test]
	public async Task DefaultLayersReadAttributesWithoutAnalyzingNativeCode()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IL2CppManager.DefaultProcessingLayers.OfType<AttributeReadingLayer>().Count()).IsEqualTo(1);
			await Assert.That(IL2CppManager.DefaultProcessingLayers.OfType<AttributeAnalysisProcessingLayer>()).IsEmpty();
		}
	}

	[Test]
	public async Task MemberWhoseAttributesCannotBeReadDoesNotStopTheOthers()
	{
		List<int> read = [];

		int failures = AttributeReadingLayer.ReadAll([1, 2, 3, 4], member =>
		{
			if (member % 2 == 0)
			{
				throw new InvalidOperationException("Simulated failure.");
			}
			read.Add(member);
		});

		using (Assert.Multiple())
		{
			await Assert.That(failures).IsEqualTo(2);
			await Assert.That(read).IsEquivalentTo([1, 3]);
		}
	}
}
