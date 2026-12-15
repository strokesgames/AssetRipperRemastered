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
	/// Creates a type that has no operands, such as void or a sampler.
	/// </summary>
	public SpirvType(uint id, SpirvTypeKind kind)
	{
		Id = id;
		Kind = kind;
	}

	/// <summary>
	/// Creates a bool, integer or float type.
	/// </summary>
	public static SpirvType Scalar(uint id, SpirvTypeKind kind, int width, bool signed)
	{
		SpirvType type = new(id, kind);
		type.Width = width;
		type.Signed = signed;
		return type;
	}

	/// <summary>
	/// Creates a vector, matrix, array, runtime array or sampled image type of <paramref name="count"/> elements of type
	/// <paramref name="elementType"/>.
	/// </summary>
	public static SpirvType Composite(uint id, SpirvTypeKind kind, uint elementType, int count)
	{
		SpirvType type = new(id, kind);
		type.ElementType = elementType;
		type.Count = count;
		return type;
	}

	/// <summary>
	/// Creates an image type.
	/// </summary>
	public static SpirvType Image(uint id, uint sampledType, SpirvDim dim, uint depth, bool arrayed, bool multisampled, uint sampled)
	{
		SpirvType type = new(id, SpirvTypeKind.Image);
		type.ElementType = sampledType;
		type.Dim = dim;
		type.Depth = depth;
		type.Arrayed = arrayed;
		type.Multisampled = multisampled;
		type.Sampled = sampled;
		return type;
	}

	/// <summary>
	/// Creates a struct type with the member types <paramref name="members"/>.
	/// </summary>
	public static SpirvType Struct(uint id, uint[] members)
	{
		SpirvType type = new(id, SpirvTypeKind.Struct);
		type.Members = members;
		return type;
	}

	/// <summary>
	/// Creates a pointer type to <paramref name="pointee"/> in <paramref name="storageClass"/>.
	/// </summary>
	public static SpirvType Pointer(uint id, SpirvStorageClass storageClass, uint pointee)
	{
		SpirvType type = new(id, SpirvTypeKind.Pointer);
		type.StorageClass = storageClass;
		type.ElementType = pointee;
		return type;
	}

	/// <summary>
	/// Creates a function type.
	/// </summary>
	public static SpirvType Function(uint id, uint returnType, uint[] parameters)
	{
		SpirvType type = new(id, SpirvTypeKind.Function);
		type.ElementType = returnType;
		type.Members = parameters;
		return type;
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
	public int Width { get; private set; }

	/// <summary>
	/// Whether an integer is signed.
	/// </summary>
	public bool Signed { get; private set; }

	/// <summary>
	/// The component type of a vector, the column type of a matrix, the element type of an array, the pointee of a pointer,
	/// the image type of a sampled image or the sampled type of an image.
	/// </summary>
	public uint ElementType { get; private set; }

	/// <summary>
	/// The number of components of a vector or of columns of a matrix, or the length of an array.
	/// </summary>
	public int Count { get; private set; }

	/// <summary>
	/// The member types of a struct, or the parameter types of a function.
	/// </summary>
	public uint[] Members { get; private set; } = [];

	/// <summary>
	/// The storage class of a pointer.
	/// </summary>
	public SpirvStorageClass StorageClass { get; private set; }

	/// <summary>
	/// The dimension of an image.
	/// </summary>
	public SpirvDim Dim { get; private set; }

	/// <summary>
	/// The depth flag of an image: 0 not a depth image, 1 a depth image, 2 unknown.
	/// </summary>
	public uint Depth { get; private set; }

	/// <summary>
	/// Whether an image is arrayed.
	/// </summary>
	public bool Arrayed { get; private set; }

	/// <summary>
	/// Whether an image is multisampled.
	/// </summary>
	public bool Multisampled { get; private set; }

	/// <summary>
	/// The sampled flag of an image: 1 used with a sampler, 2 used without one (storage image), 0 unknown.
	/// </summary>
	public uint Sampled { get; private set; }

	/// <summary>
	/// Whether the type is a scalar number or bool.
	/// </summary>
	public bool IsScalar => Kind is SpirvTypeKind.Bool or SpirvTypeKind.Int or SpirvTypeKind.Float;

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"%{Id} {Kind}";
	}
}
