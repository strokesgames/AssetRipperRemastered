using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Import.Structure.Assembly.Managers;
using Cpp2IL.Core.OutputFormats;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Tests the Level 3 output format that <see cref="ExportHandler"/> installs.
/// </summary>
internal class RecoveryOutputFormatTests
{
	[Test]
	public async Task EveryLoadGetsItsOwnLevel3Format()
	{
		_ = new ExportHandler(new FullConfiguration());

		AsmResolverDllOutputFormat? first = IL2CppManager.RecoveryOutputFormat?.Invoke();
		AsmResolverDllOutputFormat? second = IL2CppManager.RecoveryOutputFormat?.Invoke();

		using (Assert.Multiple())
		{
			await Assert.That(first).IsTypeOf<Level3OutputFormat>();
			await Assert.That(second).IsTypeOf<Level3OutputFormat>();
			await Assert.That(second).IsNotSameReferenceAs(first).Because("a format keeps the modules it built");
		}
	}
}
