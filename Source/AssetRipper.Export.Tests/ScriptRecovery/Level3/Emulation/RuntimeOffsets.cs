namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Where the runtime keeps things in its structures. The numbers follow from the headers that come with each version of Unity.
/// </summary>
internal sealed record RuntimeOffsets
{
	/// <summary>
	/// The size of the description of a class without its table of virtual methods.
	/// </summary>
	public required int ClassSize { get; init; }

	/// <summary>
	/// The size of an object of the class in it. The numbers behind it are in the same order in all versions.
	/// </summary>
	public required int InstanceSize { get; init; }

	/// <summary>
	/// The largest size of an object, which some versions have one place later.
	/// </summary>
	public required int ActualSize { get; init; }

	/// <summary>
	/// The number of methods, the first of the numbers with 2 bytes.
	/// </summary>
	public required int MethodCount { get; init; }

	/// <summary>
	/// The number of the class in the line of its base types.
	/// </summary>
	public required int Depth { get; init; }

	/// <summary>
	/// The first byte with flags.
	/// </summary>
	public required int Flags { get; init; }

	/// <summary>
	/// The flags of a class that has done everything, without the ones that depend on the class.
	/// </summary>
	public required int ReadyFlags { get; init; }

	/// <summary>
	/// The flag for an enumeration.
	/// </summary>
	public required int EnumFlag { get; init; }

	/// <summary>
	/// The flag for a <see cref="Nullable{T}"/>, or 0 if this version has none.
	/// </summary>
	public required int NullableFlag { get; init; }

	/// <summary>
	/// The flag for a structure, or 0 if this version has it in another place.
	/// </summary>
	public required int ValueFlag { get; init; }

	/// <summary>
	/// The flag for a type with a finalizer.
	/// </summary>
	public required int FinalizerFlag { get; init; }

	/// <summary>
	/// The flag for a type with a static constructor.
	/// </summary>
	public required int ConstructorFlag { get; init; }

	/// <summary>
	/// Whether the mark of a finished static constructor is also set for types without one.
	/// </summary>
	public required bool MarksMissingConstructor { get; init; }

	/// <summary>
	/// The class in the description of a method. The addresses behind it are in the same order in all versions.
	/// </summary>
	public required int MethodClass { get; init; }

	/// <summary>
	/// The size of the description of a method.
	/// </summary>
	public int MethodSize => MethodClass + 0x38;

	/// <summary>
	/// Whether the description of a method has a second address of code, for virtual calls.
	/// </summary>
	public bool HasVirtualAddress => MethodClass > 0x18;

	/// <summary>
	/// Finds the numbers for a version of the metadata.
	/// </summary>
	public static RuntimeOffsets Get(float version)
	{
		return version switch
		{
			>= 24.2f and < 27 => new RuntimeOffsets
			{
				ClassSize = 0x130,
				InstanceSize = 0xF4,
				ActualSize = 0xF8,
				MethodCount = 0x118,
				Depth = 0x128,
				Flags = 0x12E,
				ReadyFlags = 0x1085,
				ValueFlag = 0x2,
				EnumFlag = 0x8,
				NullableFlag = 0,
				FinalizerFlag = 0x100,
				ConstructorFlag = 0x200,
				MarksMissingConstructor = false,
				MethodClass = 0x18,
			},
			>= 31 and < 32 => new RuntimeOffsets
			{
				ClassSize = 0x138,
				InstanceSize = 0xF8,
				ActualSize = 0x100,
				MethodCount = 0x120,
				Depth = 0x130,
				Flags = 0x135,
				ReadyFlags = 0x2103,
				ValueFlag = 0,
				EnumFlag = 0x4,
				NullableFlag = 0x8,
				FinalizerFlag = 0x200,
				ConstructorFlag = 0x400,
				MarksMissingConstructor = true,
				MethodClass = 0x20,
			},
			_ => throw new NotPossibleException($"version {version} of the metadata"),
		};
	}
}
