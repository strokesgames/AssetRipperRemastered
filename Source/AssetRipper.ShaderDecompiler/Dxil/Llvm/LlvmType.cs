using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// An LLVM type from the module's type table.
/// </summary>
/// <remarks>
/// Types are created as placeholders when a record refers to an entry that comes later in the table, and filled in when
/// that entry is read, so the properties are settable.
/// </remarks>
internal sealed class LlvmType
{
	/// <summary>
	/// What kind of type this is.
	/// </summary>
	public LlvmTypeKind Kind { get; set; } = LlvmTypeKind.Opaque;

	/// <summary>
	/// The bit width of an integer type.
	/// </summary>
	public int Width { get; set; }

	/// <summary>
	/// The element type of a pointer, array or vector, or the return type of a function.
	/// </summary>
	public LlvmType? ElementType { get; set; }

	/// <summary>
	/// The element count of an array or vector.
	/// </summary>
	public long Count { get; set; }

	/// <summary>
	/// The members of a struct, or the parameter types of a function.
	/// </summary>
	public List<LlvmType> Members { get; } = [];

	/// <summary>
	/// The name of a named struct, or empty.
	/// </summary>
	public string Name { get; set; } = string.Empty;

	/// <summary>
	/// The address space of a pointer.
	/// </summary>
	public int AddressSpace { get; set; }

	/// <summary>
	/// Whether a function type takes variable arguments.
	/// </summary>
	public bool IsVarArg { get; set; }

	/// <summary>
	/// Whether this is a half, float or double type.
	/// </summary>
	public bool IsFloatingPoint => Kind is LlvmTypeKind.Half or LlvmTypeKind.Float or LlvmTypeKind.Double;

	/// <summary>
	/// Whether this is an integer type.
	/// </summary>
	public bool IsInteger => Kind == LlvmTypeKind.Integer;

	/// <summary>
	/// Whether this is the one-bit integer type used for booleans.
	/// </summary>
	public bool IsBoolean => Kind == LlvmTypeKind.Integer && Width == 1;

	/// <summary>
	/// Whether values of this type are produced: everything but void, labels and metadata.
	/// </summary>
	public bool IsFirstClass => Kind is not (LlvmTypeKind.Void or LlvmTypeKind.Label or LlvmTypeKind.Metadata or LlvmTypeKind.Function);

	/// <summary>
	/// The type of member <paramref name="index"/> of a struct, array or vector.
	/// </summary>
	public LlvmType? GetMemberType(long index)
	{
		return Kind switch
		{
			LlvmTypeKind.Struct => index >= 0 && index < Members.Count ? Members[(int)index] : null,
			LlvmTypeKind.Array or LlvmTypeKind.Vector => ElementType,
			_ => null,
		};
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind switch
		{
			LlvmTypeKind.Void => "void",
			LlvmTypeKind.Half => "half",
			LlvmTypeKind.Float => "float",
			LlvmTypeKind.Double => "double",
			LlvmTypeKind.Label => "label",
			LlvmTypeKind.Metadata => "metadata",
			LlvmTypeKind.Integer => string.Create(CultureInfo.InvariantCulture, $"i{Width}"),
			LlvmTypeKind.Pointer => $"{ElementType}*",
			LlvmTypeKind.Array => string.Create(CultureInfo.InvariantCulture, $"[{Count} x {ElementType}]"),
			LlvmTypeKind.Vector => string.Create(CultureInfo.InvariantCulture, $"<{Count} x {ElementType}>"),
			LlvmTypeKind.Struct => Name.Length > 0 ? $"%{Name}" : $"{{ {string.Join(", ", Members)} }}",
			LlvmTypeKind.Function => $"{ElementType} ({string.Join(", ", Members)})",
			_ => Name.Length > 0 ? $"%{Name}" : "opaque",
		};
	}
}

/// <summary>
/// The kinds of <see cref="LlvmType"/>.
/// </summary>
internal enum LlvmTypeKind
{
	/// <summary>
	/// An opaque struct, or a type table entry that was not read yet.
	/// </summary>
	Opaque,
	Void,
	Half,
	Float,
	Double,
	Label,
	Metadata,
	Integer,
	Pointer,
	Function,
	Array,
	Vector,
	Struct,

	/// <summary>
	/// A type the decompiler does not use, such as x86_fp80.
	/// </summary>
	Other,
}
