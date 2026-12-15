namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// The kind of a <see cref="SpirvType"/>.
/// </summary>
internal enum SpirvTypeKind
{
	Unknown,
	Void,
	Bool,
	Int,
	Float,
	Vector,
	Matrix,
	Image,
	Sampler,
	SampledImage,
	Array,
	RuntimeArray,
	Struct,
	Pointer,
	Function,
}

/// <summary>
/// A SPIR-V type declaration.
/// </summary>
/// <remarks>
/// Composite types refer to their parts by id; <see cref="SpirvModule.GetType(uint)"/> resolves them.
/// </remarks>
internal sealed class SpirvType
{
	/// <summary>
	/// Creates a type.
	/// </summary>
	public SpirvType(uint id, SpirvTypeKind kind)
	{
		Id = id;
		Kind = kind;
	}

	/// <summary>
	/// The result id of the declaration.
	/// </summary>
	public uint Id { get; }

	/// <summary>
	/// The kind of type.
	/// </summary>
	public SpirvTypeKind Kind { get; }

	/// <summary>
	/// The bit width of an integer or float.
	/// </summary>
	public int Width { get; init; }

	/// <summary>
	/// Whether an integer is signed.
	/// </summary>
	public bool Signed { get; init; }

	/// <summary>
	/// The component type of a vector, the column type of a matrix, the element type of an array, the pointee of a pointer,
	/// the image type of a sampled image or the sampled type of an image.
	/// </summary>
	public uint ElementType { get; init; }

	/// <summary>
	/// The number of components of a vector or of columns of a matrix, or the length of an array.
	/// </summary>
	public int Count { get; init; }

	/// <summary>
	/// The member types of a struct, or the parameter types of a function.
	/// </summary>
	public uint[] Members { get; init; } = [];

	/// <summary>
	/// The storage class of a pointer.
	/// </summary>
	public SpirvStorageClass StorageClass { get; init; }

	/// <summary>
	/// The dimension of an image.
	/// </summary>
	public SpirvDim Dim { get; init; }

	/// <summary>
	/// The depth flag of an image: 0 not a depth image, 1 a depth image, 2 unknown.
	/// </summary>
	public uint Depth { get; init; }

	/// <summary>
	/// Whether an image is arrayed.
	/// </summary>
	public bool Arrayed { get; init; }

	/// <summary>
	/// Whether an image is multisampled.
	/// </summary>
	public bool Multisampled { get; init; }

	/// <summary>
	/// The sampled flag of an image: 1 used with a sampler, 2 used without one (storage image), 0 unknown.
	/// </summary>
	public uint Sampled { get; init; }

	/// <summary>
	/// Whether the type is a scalar number or bool.
	/// </summary>
	public bool IsScalar => Kind is SpirvTypeKind.Bool or SpirvTypeKind.Int or SpirvTypeKind.Float;

	/// <inheritdoc/>
	public override string ToString() => $"%{Id} {Kind}";
}
