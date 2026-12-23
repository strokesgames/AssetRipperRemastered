using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Primitives;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The structure in which the runtime keeps the classes that it needs itself, such as that of <see cref="object"/>. Since Unity 6,
/// generated code takes them from there, too.
/// </summary>
/// <remarks>
/// It starts with the image of the class library, which an exported function returns. The first classes behind it have been the same since
/// Unity 2021.1. The runtime fills the structure before the first method runs and never changes it.
/// </remarks>
internal sealed class DefaultClasses
{
	private const string ImageExport = "il2cpp_get_corlib";
	private const int PointerSize = 8;

	/// <summary>
	/// The position of the first class behind the images.
	/// </summary>
	private const int FirstClass = 2;

	/// <summary>
	/// The classes in their order, all in the namespace <c>System</c>.
	/// </summary>
	private static readonly ImmutableArray<string> Names =
	[
		"Object", "Byte", "Void", "Boolean", "SByte", "Int16", "UInt16", "Int32", "UInt32", "IntPtr", "UIntPtr", "Int64", "UInt64",
		"Single", "Double", "Char", "String", "Enum", "Array", "Delegate", "MulticastDelegate",
	];

	private readonly FrozenDictionary<ulong, ManagedType> classes;

	private DefaultClasses(FrozenDictionary<ulong, ManagedType> classes)
	{
		this.classes = classes;
	}

	/// <summary>
	/// Finds the structure. If there is none, no address is known.
	/// </summary>
	/// <param name="version">The version of Unity.</param>
	/// <param name="symbols">The exported functions.</param>
	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="model">The types of the game.</param>
	public static DefaultClasses Find(UnityVersion version, IImageSymbols symbols, NativeTracer tracer, ManagedModel model)
	{
		Dictionary<ulong, ManagedType> result = [];
		if (version.GreaterThanOrEquals(2021) && symbols.FindExport(ImageExport) is { } export
			&& tracer.Trace(export, _ => false).Paths is [{ End: NativePathEnd.Returns, Events: [], Value.Tag: LoadedValue { Size: PointerSize, Address: { IsConstant: true } address } }])
		{
			Dictionary<string, ManagedType> types = model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes
				.Where(t => t.Namespace?.Value == nameof(System) && Names.Contains(t.Name?.Value ?? ""))
				.ToDictionary(t => t.Name!.Value, t => model.GetManagedType(t.ToTypeSignature()), StringComparer.Ordinal);
			for (int i = 0; i < Names.Length; i++)
			{
				if (types.TryGetValue(Names[i], out ManagedType? type))
				{
					result.Add((ulong)address.Value + (ulong)((FirstClass + i) * PointerSize), type);
				}
			}
		}
		return new DefaultClasses(result.ToFrozenDictionary());
	}

	/// <summary>
	/// The type whose class a global variable holds, or null.
	/// </summary>
	public ManagedType? Find(ulong address)
	{
		return classes.GetValueOrDefault(address);
	}
}
