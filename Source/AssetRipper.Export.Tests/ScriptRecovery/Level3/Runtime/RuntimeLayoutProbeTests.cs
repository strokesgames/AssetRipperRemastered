using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class RuntimeLayoutProbeTests
{
	/// <summary>
	/// Only generic code uses the first two, and no code that is understood without them shows where they are. The last one is not there
	/// since 2021.
	/// </summary>
	private static readonly RuntimeOffset[] NeverProven = [RuntimeOffset.ClassRuntimeGenericContext, RuntimeOffset.MethodRuntimeGenericContext, RuntimeOffset.MethodPointer, RuntimeOffset.MethodVirtualPointer, RuntimeOffset.ClassHasConstructor];

	private static RuntimeOffsetStatus GetExpectedStatus(RuntimeOffset offset)
	{
		return NeverProven.Contains(offset) ? RuntimeOffsetStatus.Unproven : RuntimeOffsetStatus.Proven;
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EveryOffsetIsProvenOnItsOwn(NativePlatform platform)
	{
		HandmadeRuntime runtime = new HandmadeLibrary(platform).Build();
		IReadOnlyDictionary<RuntimeOffset, int> expected = RuntimeLayoutTable.Get(new UnityVersion(2022, 3));

		using (Assert.Multiple())
		{
			foreach (RuntimeOffset offset in Enum.GetValues<RuntimeOffset>())
			{
				bool isAvailable = runtime.Layout.TryGet(offset, out int value);
				await Assert.That(runtime.Layout.GetStatus(offset)).IsEqualTo(GetExpectedStatus(offset)).Because(offset.ToString());
				await Assert.That(isAvailable).IsEqualTo(!NeverProven.Contains(offset));
				await Assert.That(value).IsEqualTo(isAvailable ? expected[offset] : 0).Because(offset.ToString());
			}
		}
	}

	[Test]
	[Arguments(RuntimeOffset.ClassType, 24)]
	[Arguments(RuntimeOffset.ClassElementClass, 72)]
	[Arguments(RuntimeOffset.ClassInterfaceOffsets, 152)]
	[Arguments(RuntimeOffset.ClassStaticFields, 160)]
	[Arguments(RuntimeOffset.ClassTypeHierarchy, 176)]
	[Arguments(RuntimeOffset.ClassTypeHierarchyDepth, 300)]
	[Arguments(RuntimeOffset.ClassConstructorFinished, 228)]
	[Arguments(RuntimeOffset.ClassVirtualTable, 296)]
	[Arguments(RuntimeOffset.MethodClass, 24)]
	[Arguments(RuntimeOffset.MethodSlot, 72)]
	[Arguments(RuntimeOffset.ArrayLength, 16)]
	[Arguments(RuntimeOffset.ArrayFirstElement, 24)]
	[Arguments(RuntimeOffset.StringLength, 12)]
	[Arguments(RuntimeOffset.StringFirstCharacter, 16)]
	public async Task AMovedFieldIsContradictedAndNoOtherOne(RuntimeOffset moved, int value)
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Move(moved, value).Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.FoundOffsets).Contains((moved, value));
			foreach (RuntimeOffset offset in Enum.GetValues<RuntimeOffset>())
			{
				RuntimeOffsetStatus expected = offset == moved ? RuntimeOffsetStatus.Contradicted : GetExpectedStatus(offset);
				await Assert.That(runtime.Layout.GetStatus(offset)).IsEqualTo(expected).Because(offset.ToString());
			}
			await Assert.That(runtime.Layout.TryGet(moved, out _)).IsFalse();
		}
	}

	[Test]
	public async Task WithoutCodeThatShowsItAnOffsetIsUnproven()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows)
			.RemoveExport("il2cpp_string_length")
			.RemoveExport("il2cpp_class_has_parent")
			.Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.StringLength)).IsEqualTo(RuntimeOffsetStatus.Unproven);
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.ClassTypeHierarchy)).IsEqualTo(RuntimeOffsetStatus.Unproven);
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.ClassTypeHierarchyDepth)).IsEqualTo(RuntimeOffsetStatus.Unproven);
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.StringFirstCharacter)).IsEqualTo(RuntimeOffsetStatus.Proven);
		}
	}

	[Test]
	public async Task GeneratedCodeAloneCanProveTheStaticFields()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).RemoveExport("il2cpp_class_get_static_field_data").Build();

		await Assert.That(runtime.FoundOffsets.Count(f => f.Offset is RuntimeOffset.ClassStaticFields)).IsEqualTo(1);
		await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.ClassStaticFields)).IsEqualTo(RuntimeOffsetStatus.Proven);
	}

	[Test]
	public async Task TwoPiecesOfCodeThatDisagreeProveNothing()
	{
		RuntimeLayout layout = new(
			new Dictionary<RuntimeOffset, int> { [RuntimeOffset.ArrayLength] = 24, [RuntimeOffset.MethodClass] = 32 },
			[(RuntimeOffset.ArrayLength, 24), (RuntimeOffset.ArrayLength, 16), (RuntimeOffset.MethodClass, 32), (RuntimeOffset.StringLength, 16)]);

		using (Assert.Multiple())
		{
			await Assert.That(layout.GetStatus(RuntimeOffset.ArrayLength)).IsEqualTo(RuntimeOffsetStatus.Contradicted);
			await Assert.That(layout.GetStatus(RuntimeOffset.MethodClass)).IsEqualTo(RuntimeOffsetStatus.Proven);
			await Assert.That(layout.GetStatus(RuntimeOffset.StringLength)).IsEqualTo(RuntimeOffsetStatus.Contradicted).Because("the version is not supposed to have the field");
			await Assert.That(layout.GetStatus(RuntimeOffset.ObjectClass)).IsEqualTo(RuntimeOffsetStatus.Unproven);
		}
	}
}
