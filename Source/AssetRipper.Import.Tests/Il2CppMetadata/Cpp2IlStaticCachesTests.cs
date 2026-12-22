using AssetRipper.Import.Structure.Assembly.Managers;
using Cpp2IL.Core.Model.Contexts;
using System.Runtime.CompilerServices;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// Tests that nothing keeps an IL2CPP game in memory after another one was loaded.
/// </summary>
internal class Cpp2IlStaticCachesTests
{
	[Test]
	public async Task WriteBarrierCacheOfCpp2IlIsFound()
	{
		await Assert.That(Cpp2IlStaticCaches.WriteBarrierFlagAddresses).IsNotNull()
			.Because("loading tolerates a missing field, so only this test shows that Cpp2IL renamed or retyped it and every Level 3 game stays in memory");
	}

	[Test]
	public async Task OnlyTheForgottenGameLeavesTheCache()
	{
		ApplicationAnalysisContext forgotten = CreateContext();
		ApplicationAnalysisContext kept = CreateContext();
		Cpp2IlStaticCaches.WriteBarrierFlagAddresses!.TryAdd(forgotten, 1);
		Cpp2IlStaticCaches.WriteBarrierFlagAddresses.TryAdd(kept, 2);
		try
		{
			Cpp2IlStaticCaches.Forget(forgotten);

			using (Assert.Multiple())
			{
				await Assert.That(Cpp2IlStaticCaches.WriteBarrierFlagAddresses.ContainsKey(forgotten)).IsFalse();
				await Assert.That(Cpp2IlStaticCaches.WriteBarrierFlagAddresses.ContainsKey(kept)).IsTrue();
			}
		}
		finally
		{
			Cpp2IlStaticCaches.WriteBarrierFlagAddresses.TryRemove(kept, out _);
		}
	}

	[Test]
	public async Task GameThatIsNotInTheCacheCanBeForgotten()
	{
		await Assert.That(() => Cpp2IlStaticCaches.Forget(CreateContext())).ThrowsNothing().Because("Level 2 does not analyze native code");
	}

	[Test]
	public async Task EveryLoadGetsItsOwnDefaultOutputFormat()
	{
		await Assert.That(IL2CppManager.DefaultOutputFormat).IsNotSameReferenceAs(IL2CppManager.DefaultOutputFormat).Because("a format keeps the modules it built");
	}

	/// <summary>
	/// A context that was never initialized. The cache only uses it as a key.
	/// </summary>
	private static ApplicationAnalysisContext CreateContext()
	{
		return (ApplicationAnalysisContext)RuntimeHelpers.GetUninitializedObject(typeof(ApplicationAnalysisContext));
	}
}
