using System.Globalization;
using System.Text;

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
	/// The deepest nesting <see cref="ToString"/> writes out.
	/// </summary>
	private const int MaxFormatDepth = 16;

	/// <summary>
	/// The length after which <see cref="ToString"/> writes the remaining parts as an ellipsis.
	/// </summary>
	private const int MaxFormatLength = 1024;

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
		StringBuilder builder = new();
		Append(builder, 0);
		return builder.ToString();
	}

	/// <summary>
	/// Appends the text of the type, with the parts nested deeper than <see cref="MaxFormatDepth"/> or written after
	/// <see cref="MaxFormatLength"/> characters as an ellipsis.
	/// </summary>
	/// <remarks>
	/// A struct without a name is written with its members, and an identified struct may hold a pointer to itself, so
	/// without the depth limit such a type would be written forever. Within the depth limit, structs whose members share
	/// parts can still describe a text that grows exponentially with the depth, which the length limit cuts short.
	/// </remarks>
	private void Append(StringBuilder builder, int depth)
	{
		if (depth > MaxFormatDepth || builder.Length >= MaxFormatLength)
		{
			builder.Append("...");
			return;
		}
		int inner = depth + 1;
		switch (Kind)
		{
			case LlvmTypeKind.Void:
				builder.Append("void");
				break;
			case LlvmTypeKind.Half:
				builder.Append("half");
				break;
			case LlvmTypeKind.Float:
				builder.Append("float");
				break;
			case LlvmTypeKind.Double:
				builder.Append("double");
				break;
			case LlvmTypeKind.Label:
				builder.Append("label");
				break;
			case LlvmTypeKind.Metadata:
				builder.Append("metadata");
				break;
			case LlvmTypeKind.Integer:
				builder.Append(CultureInfo.InvariantCulture, $"i{Width}");
				break;
			case LlvmTypeKind.Pointer:
				ElementType?.Append(builder, inner);
				builder.Append('*');
				break;
			case LlvmTypeKind.Array:
				builder.Append(CultureInfo.InvariantCulture, $"[{Count} x ");
				ElementType?.Append(builder, inner);
				builder.Append(']');
				break;
			case LlvmTypeKind.Vector:
				builder.Append(CultureInfo.InvariantCulture, $"<{Count} x ");
				ElementType?.Append(builder, inner);
				builder.Append('>');
				break;
			case LlvmTypeKind.Struct when Name.Length == 0:
				builder.Append("{ ");
				AppendList(builder, Members, inner);
				builder.Append(" }");
				break;
			case LlvmTypeKind.Function:
				ElementType?.Append(builder, inner);
				builder.Append(" (");
				AppendList(builder, Members, inner);
				builder.Append(')');
				break;
			default:
				builder.Append(Name.Length > 0 ? $"%{Name}" : "opaque");
				break;
		}
	}

	/// <summary>
	/// Appends <paramref name="types"/> separated by commas, ending the list with an ellipsis once the text is longer than
	/// <see cref="MaxFormatLength"/>.
	/// </summary>
	private static void AppendList(StringBuilder builder, List<LlvmType> types, int depth)
	{
		for (int i = 0; i < types.Count; i++)
		{
			if (i > 0)
			{
				builder.Append(", ");
			}
			if (builder.Length >= MaxFormatLength)
			{
				builder.Append("...");
				return;
			}
			types[i].Append(builder, depth);
		}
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
