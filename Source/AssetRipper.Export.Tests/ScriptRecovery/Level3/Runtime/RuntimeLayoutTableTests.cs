using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class RuntimeLayoutTableTests
{
	/// <summary>
	/// Where the bit is that says whether a class has a static constructor. It was removed in 2021.
	/// </summary>
	[Test]
	[Arguments("2018.4.36f1", 295, 1)]
	[Arguments("2019.4.26f1", 303, 1)]
	[Arguments("2020.3.48f1", 307, 2)]
	public async Task OldVersionsHaveABitForStaticConstructors(string version, int offset, int bit)
	{
		using (Assert.Multiple())
		{
			await Assert.That(RuntimeLayoutTable.Get(UnityVersion.Parse(version))[RuntimeOffset.ClassHasConstructor]).IsEqualTo((offset * 8) + bit);
			await Assert.That(RuntimeLayoutTable.Get(UnityVersion.Parse("2021.3.58f1")).ContainsKey(RuntimeOffset.ClassHasConstructor)).IsFalse();
		}
	}

	/// <summary>
	/// The offsets of the headers that come with each version's editor. -1 stands for a field that is not there.
	/// </summary>
	[Test]
	[Arguments("2018.4.36f1", 296, 184, 192, 200, 288, 176, 216, 24, 48, 72)]
	[Arguments("2019.4.26f1", 304, 184, 192, 200, 296, 176, 224, 24, 48, 72)]
	[Arguments("2020.3.48f1", 312, 184, 192, 200, 300, 176, 224, 24, 48, 72)]
	[Arguments("2021.3.58f1", 312, 184, 192, 200, 300, 176, 224, 32, 56, 80)]
	[Arguments("2022.3.62f3", 312, 184, 192, 200, 304, 176, 224, 32, 56, 80)]
	[Arguments("6000.0.79f1", 312, 184, 192, 200, 304, 176, 228, 32, 56, 80)]
	[Arguments("6000.3.30f1", 312, 184, 192, 200, 304, 176, 228, 32, 56, 80)]
	[Arguments("6000.5.1f1", 312, 160, 168, 176, 304, 152, 228, 32, 56, 80)]
	[Arguments("7000.0.0a23", 312, 152, 160, 168, 304, -1, 228, 32, 56, 80)]
	public async Task TheTableHasTheOffsetsOfTheHeaders(string version, int table, int statics, int classContext, int hierarchy, int depth, int interfaces, int finished, int methodClass, int methodContext, int slot)
	{
		IReadOnlyDictionary<RuntimeOffset, int> offsets = RuntimeLayoutTable.Get(UnityVersion.Parse(version));

		using (Assert.Multiple())
		{
			await Assert.That(offsets[RuntimeOffset.ClassVirtualTable]).IsEqualTo(table);
			await Assert.That(offsets[RuntimeOffset.ClassStaticFields]).IsEqualTo(statics);
			await Assert.That(offsets[RuntimeOffset.ClassRuntimeGenericContext]).IsEqualTo(classContext);
			await Assert.That(offsets[RuntimeOffset.ClassTypeHierarchy]).IsEqualTo(hierarchy);
			await Assert.That(offsets[RuntimeOffset.ClassTypeHierarchyDepth]).IsEqualTo(depth);
			await Assert.That(offsets.TryGetValue(RuntimeOffset.ClassInterfaceOffsets, out int found) ? found : -1).IsEqualTo(interfaces);
			await Assert.That(offsets[RuntimeOffset.ClassConstructorFinished]).IsEqualTo(finished);
			await Assert.That(offsets[RuntimeOffset.MethodClass]).IsEqualTo(methodClass);
			await Assert.That(offsets[RuntimeOffset.MethodRuntimeGenericContext]).IsEqualTo(methodContext);
			await Assert.That(offsets[RuntimeOffset.MethodSlot]).IsEqualTo(slot);
			await Assert.That(offsets[RuntimeOffset.ClassType]).IsEqualTo(32);
			await Assert.That(offsets[RuntimeOffset.ClassElementClass]).IsEqualTo(64);
			await Assert.That(offsets[RuntimeOffset.VirtualEntrySize]).IsEqualTo(16);
			await Assert.That(offsets[RuntimeOffset.ArrayLength]).IsEqualTo(24);
			await Assert.That(offsets[RuntimeOffset.ArrayFirstElement]).IsEqualTo(32);
			await Assert.That(offsets[RuntimeOffset.StringLength]).IsEqualTo(16);
			await Assert.That(offsets[RuntimeOffset.StringFirstCharacter]).IsEqualTo(20);
		}
	}
}
