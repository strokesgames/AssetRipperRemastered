using AssetRipper.Primitives;
using System.Collections.Frozen;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Where the fields of the runtime's structures are expected to be, by the version of Unity.
/// </summary>
/// <remarks>
/// The numbers are facts about the structures in the headers of Unity's editors, measured with a compiler for 2018.4, 2020.3, 2021.3,
/// 2022.3, 6000.0, 6000.3, 6000.5 and 7000.0. Those for 2019 are what a game made with 2019.4 shows. A version between them gets the
/// numbers of the last one before it. That can be wrong, and <see cref="RuntimeLayoutProbe"/> then says so.
/// </remarks>
internal static class RuntimeLayoutTable
{
	private static readonly (UnityVersion Since, RuntimeOffset Offset, int? Value)[] Changes =
	[
		(new UnityVersion(2019), RuntimeOffset.ClassVirtualTable, 304),
		(new UnityVersion(2019), RuntimeOffset.ClassTypeHierarchyDepth, 296),
		(new UnityVersion(2019), RuntimeOffset.ClassConstructorFinished, 224),
		(new UnityVersion(2019), RuntimeOffset.ClassHasConstructor, (303 * 8) + 1),
		(new UnityVersion(2020), RuntimeOffset.ClassVirtualTable, 312),
		(new UnityVersion(2020), RuntimeOffset.ClassTypeHierarchyDepth, 300),
		(new UnityVersion(2020), RuntimeOffset.ClassHasConstructor, (307 * 8) + 2),
		(new UnityVersion(2021), RuntimeOffset.ClassHasConstructor, null),
		(new UnityVersion(2021), RuntimeOffset.MethodVirtualPointer, 8),
		(new UnityVersion(2021), RuntimeOffset.MethodClass, 32),
		(new UnityVersion(2021), RuntimeOffset.MethodRuntimeGenericContext, 56),
		(new UnityVersion(2021), RuntimeOffset.MethodSlot, 80),
		(new UnityVersion(2022), RuntimeOffset.ClassTypeHierarchyDepth, 304),
		(new UnityVersion(2023), RuntimeOffset.ClassConstructorFinished, 228),
		(new UnityVersion(6000, 5), RuntimeOffset.ClassInterfaceOffsets, 152),
		(new UnityVersion(6000, 5), RuntimeOffset.ClassStaticFields, 160),
		(new UnityVersion(6000, 5), RuntimeOffset.ClassRuntimeGenericContext, 168),
		(new UnityVersion(6000, 5), RuntimeOffset.ClassTypeHierarchy, 176),
		(new UnityVersion(7000), RuntimeOffset.ClassInterfaceOffsets, null),
		(new UnityVersion(7000), RuntimeOffset.ClassStaticFields, 152),
		(new UnityVersion(7000), RuntimeOffset.ClassRuntimeGenericContext, 160),
		(new UnityVersion(7000), RuntimeOffset.ClassTypeHierarchy, 168),
	];

	/// <summary>
	/// The expected offsets for a version. A field that the version does not have is missing.
	/// </summary>
	public static FrozenDictionary<RuntimeOffset, int> Get(UnityVersion version)
	{
		Dictionary<RuntimeOffset, int> result = new()
		{
			[RuntimeOffset.ObjectClass] = 0,
			[RuntimeOffset.ClassType] = 32,
			[RuntimeOffset.ClassElementClass] = 64,
			[RuntimeOffset.ClassInterfaceOffsets] = 176,
			[RuntimeOffset.ClassStaticFields] = 184,
			[RuntimeOffset.ClassRuntimeGenericContext] = 192,
			[RuntimeOffset.ClassTypeHierarchy] = 200,
			[RuntimeOffset.ClassTypeHierarchyDepth] = 288,
			[RuntimeOffset.ClassConstructorFinished] = 216,
			[RuntimeOffset.ClassHasConstructor] = (295 * 8) + 1,
			[RuntimeOffset.ClassVirtualTable] = 296,
			[RuntimeOffset.VirtualEntryPointer] = 0,
			[RuntimeOffset.VirtualEntryMethod] = 8,
			[RuntimeOffset.VirtualEntrySize] = 16,
			[RuntimeOffset.MethodPointer] = 0,
			[RuntimeOffset.MethodVirtualPointer] = 0,
			[RuntimeOffset.MethodClass] = 24,
			[RuntimeOffset.MethodRuntimeGenericContext] = 48,
			[RuntimeOffset.MethodSlot] = 72,
			[RuntimeOffset.ArrayLength] = 24,
			[RuntimeOffset.ArrayFirstElement] = 32,
			[RuntimeOffset.StringLength] = 16,
			[RuntimeOffset.StringFirstCharacter] = 20,
		};
		foreach ((UnityVersion since, RuntimeOffset offset, int? value) in Changes)
		{
			if (version < since)
			{
				continue;
			}
			if (value is { } known)
			{
				result[offset] = known;
			}
			else
			{
				result.Remove(offset);
			}
		}
		return result.ToFrozenDictionary();
	}
}
