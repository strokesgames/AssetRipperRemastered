using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// The component type of an MSL scalar, vector or matrix.
/// </summary>
internal enum MslScalarType
{
	/// <summary>
	/// Not known.
	/// </summary>
	Unknown,
	/// <summary>
	/// bool.
	/// </summary>
	Bool,
	/// <summary>
	/// 16-bit float.
	/// </summary>
	Half,
	/// <summary>
	/// 32-bit float.
	/// </summary>
	Float,
	/// <summary>
	/// Signed integer of any width.
	/// </summary>
	Int,
	/// <summary>
	/// Unsigned integer of any width.
	/// </summary>
	UInt,
}

/// <summary>
/// The kind of an <see cref="MslType"/>.
/// </summary>
internal enum MslTypeKind
{
	/// <summary>
	/// Not known; expressions of unknown type are written without type-dependent rewrites.
	/// </summary>
	Unknown,
	/// <summary>
	/// void.
	/// </summary>
	Void,
	/// <summary>
	/// A scalar.
	/// </summary>
	Scalar,
	/// <summary>
	/// A vector of 2 to 4 components.
	/// </summary>
	Vector,
	/// <summary>
	/// A matrix.
	/// </summary>
	Matrix,
	/// <summary>
	/// A struct.
	/// </summary>
	Struct,
	/// <summary>
	/// An array.
	/// </summary>
	Array,
	/// <summary>
	/// A texture or depth texture.
	/// </summary>
	Texture,
	/// <summary>
	/// A sampler.
	/// </summary>
	Sampler,
}

/// <summary>
/// The type of an MSL value, as far as the translation to HLSL needs it.
/// </summary>
/// <remarks>
/// A matrix keeps MSL's shape: <see cref="Columns"/> column vectors of <see cref="Rows"/> components. MSL and Unity's constant
/// buffer data both store matrices by column, so an MSL matrix is the same mathematical matrix as the column-major HLSL matrix
/// with <see cref="Rows"/> rows and <see cref="Columns"/> columns, whose HLSL name is therefore <c>floatRxC</c>.
/// </remarks>
/// <param name="Kind">The kind.</param>
/// <param name="Scalar">The component type of scalars, vectors, matrices and textures.</param>
/// <param name="Columns">The component count of a vector, or the column count of a matrix; 1 for scalars.</param>
/// <param name="Rows">The row count of a matrix; 1 otherwise.</param>
/// <param name="Name">The struct name, or the texture type name such as <c>texture2d</c> or <c>depth2d</c>.</param>
/// <param name="Element">The element type of an array.</param>
/// <param name="ArrayLength">The array length, 0 when unknown.</param>
/// <param name="Access">The access qualifier of a texture, such as <c>sample</c>, <c>read</c> or <c>write</c>.</param>
internal sealed record class MslType(MslTypeKind Kind, MslScalarType Scalar, int Columns, int Rows, string Name, MslType? Element, int ArrayLength, string Access)
{
	/// <summary>
	/// The unknown type.
	/// </summary>
	public static MslType Unknown { get; } = new(MslTypeKind.Unknown, MslScalarType.Unknown, 0, 0, string.Empty, null, 0, string.Empty);

	/// <summary>
	/// void.
	/// </summary>
	public static MslType Void { get; } = new(MslTypeKind.Void, MslScalarType.Unknown, 0, 0, "void", null, 0, string.Empty);

	/// <summary>
	/// A sampler.
	/// </summary>
	public static MslType Sampler { get; } = new(MslTypeKind.Sampler, MslScalarType.Unknown, 0, 0, "sampler", null, 0, string.Empty);

	/// <summary>
	/// float.
	/// </summary>
	public static MslType Float { get; } = CreateScalar(MslScalarType.Float);

	/// <summary>
	/// int.
	/// </summary>
	public static MslType Int { get; } = CreateScalar(MslScalarType.Int);

	/// <summary>
	/// uint.
	/// </summary>
	public static MslType UInt { get; } = CreateScalar(MslScalarType.UInt);

	/// <summary>
	/// bool.
	/// </summary>
	public static MslType Bool { get; } = CreateScalar(MslScalarType.Bool);

	/// <summary>
	/// Creates a scalar type.
	/// </summary>
	public static MslType CreateScalar(MslScalarType scalar)
	{
		return new(MslTypeKind.Scalar, scalar, 1, 1, string.Empty, null, 0, string.Empty);
	}

	/// <summary>
	/// Creates a vector type, or a scalar type when <paramref name="components"/> is 1.
	/// </summary>
	public static MslType CreateVector(MslScalarType scalar, int components)
	{
		return components == 1 ? CreateScalar(scalar) : new(MslTypeKind.Vector, scalar, components, 1, string.Empty, null, 0, string.Empty);
	}

	/// <summary>
	/// Creates a matrix type of <paramref name="columns"/> column vectors with <paramref name="rows"/> components each.
	/// </summary>
	public static MslType CreateMatrix(MslScalarType scalar, int columns, int rows)
	{
		return new(MslTypeKind.Matrix, scalar, columns, rows, string.Empty, null, 0, string.Empty);
	}

	/// <summary>
	/// Creates a struct type.
	/// </summary>
	public static MslType CreateStruct(string name)
	{
		return new(MslTypeKind.Struct, MslScalarType.Unknown, 0, 0, name, null, 0, string.Empty);
	}

	/// <summary>
	/// Creates an array type.
	/// </summary>
	public static MslType CreateArray(MslType element, int length)
	{
		return new(MslTypeKind.Array, element.Scalar, 0, 0, string.Empty, element, length, string.Empty);
	}

	/// <summary>
	/// Creates a texture type.
	/// </summary>
	public static MslType CreateTexture(string name, MslScalarType scalar, string access)
	{
		return new(MslTypeKind.Texture, scalar, 4, 1, name, null, 0, access);
	}

	/// <summary>
	/// Whether this is a scalar, vector or matrix.
	/// </summary>
	public bool IsNumeric => Kind is MslTypeKind.Scalar or MslTypeKind.Vector or MslTypeKind.Matrix;

	/// <summary>
	/// The number of components of a scalar or vector, 0 otherwise.
	/// </summary>
	public int ComponentCount => Kind switch
	{
		MslTypeKind.Scalar => 1,
		MslTypeKind.Vector => Columns,
		_ => 0,
	};

	/// <summary>
	/// Whether this is a depth texture, whose reads return a scalar.
	/// </summary>
	public bool IsDepthTexture => Kind == MslTypeKind.Texture && Name.StartsWith("depth", StringComparison.Ordinal);

	/// <summary>
	/// Whether this is a texture written through access::write or access::read_write.
	/// </summary>
	public bool IsWritableTexture => Kind == MslTypeKind.Texture && Access is "write" or "read_write";

	/// <summary>
	/// The same shape with another component type.
	/// </summary>
	public MslType WithScalar(MslScalarType scalar)
	{
		return this with { Scalar = scalar };
	}

	/// <summary>
	/// The HLSL name of a scalar component type.
	/// </summary>
	public static string GetHlslScalarName(MslScalarType scalar)
	{
		return scalar switch
		{
			MslScalarType.Bool => "bool",
			MslScalarType.Half => "half",
			MslScalarType.Int => "int",
			MslScalarType.UInt => "uint",
			_ => "float",
		};
	}

	/// <summary>
	/// The HLSL name of a scalar, vector or matrix type, or the struct name.
	/// </summary>
	/// <exception cref="MetalProgramException">The type has no HLSL name.</exception>
	public string GetHlslName()
	{
		string scalar = GetHlslScalarName(Scalar);
		return Kind switch
		{
			MslTypeKind.Scalar => scalar,
			MslTypeKind.Vector => scalar + Columns.ToString(CultureInfo.InvariantCulture),
			MslTypeKind.Matrix => $"{scalar}{Rows.ToString(CultureInfo.InvariantCulture)}x{Columns.ToString(CultureInfo.InvariantCulture)}",
			MslTypeKind.Struct => Name,
			MslTypeKind.Void => "void",
			_ => throw new MetalProgramException($"The type {this} has no HLSL name."),
		};
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind switch
		{
			MslTypeKind.Scalar or MslTypeKind.Vector => GetHlslName(),
			MslTypeKind.Matrix => $"{GetHlslScalarName(Scalar)}{Columns}x{Rows} (MSL)",
			MslTypeKind.Array => $"{Element}[{ArrayLength}]",
			MslTypeKind.Texture => $"{Name}<{GetHlslScalarName(Scalar)}, {Access}>",
			_ => Name.Length > 0 ? Name : Kind.ToString(),
		};
	}
}
