using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL type: a scalar, vector, matrix, sampler or struct, optionally an array.
/// </summary>
/// <remarks>
/// Matrices keep GLSL's shape: <see cref="Columns"/> columns of <see cref="Rows"/> components. The HLSL translation stores every
/// GLSL matrix transposed (a GLSL matCxR is an HLSL floatCxR whose rows are the GLSL columns), so that GLSL column indexing is
/// HLSL row indexing and column constructors keep their argument order.
/// </remarks>
/// <param name="Base">The component type.</param>
/// <param name="Rows">The vector size, or the number of rows of a matrix. 1 for scalars.</param>
/// <param name="Columns">The number of matrix columns. 1 for scalars and vectors.</param>
/// <param name="ArrayLength">The array length, 0 when the type is not an array and -1 for an unsized array.</param>
/// <param name="Name">The struct name, or the GLSL sampler type name.</param>
/// <param name="Sampler">The sampler description, for sampler types.</param>
/// <param name="Image">The image description, for image types.</param>
internal sealed record class GlslType(GlslBaseType Base, int Rows, int Columns, int ArrayLength, string? Name, GlslSamplerInfo? Sampler, GlslImageInfo? Image = null)
{
	/// <summary>
	/// void.
	/// </summary>
	public static GlslType Void { get; } = new(GlslBaseType.Void, 1, 1, 0, null, null);

	/// <summary>
	/// float.
	/// </summary>
	public static GlslType Float { get; } = Scalar(GlslBaseType.Float);

	/// <summary>
	/// int.
	/// </summary>
	public static GlslType Int { get; } = Scalar(GlslBaseType.Int);

	/// <summary>
	/// uint.
	/// </summary>
	public static GlslType UInt { get; } = Scalar(GlslBaseType.UInt);

	/// <summary>
	/// bool.
	/// </summary>
	public static GlslType Bool { get; } = Scalar(GlslBaseType.Bool);

	/// <summary>
	/// Whether the type is an array.
	/// </summary>
	public bool IsArray => ArrayLength != 0;

	/// <summary>
	/// Whether the type is a numeric or boolean scalar.
	/// </summary>
	public bool IsScalar => !IsArray && IsNumeric && Rows == 1 && Columns == 1;

	/// <summary>
	/// Whether the type is a numeric or boolean vector of two or more components.
	/// </summary>
	public bool IsVector => !IsArray && IsNumeric && Rows > 1 && Columns == 1;

	/// <summary>
	/// Whether the type is a matrix.
	/// </summary>
	public bool IsMatrix => !IsArray && IsNumeric && Columns > 1;

	/// <summary>
	/// Whether the component type is bool, int, uint or float.
	/// </summary>
	public bool IsNumeric => Base is GlslBaseType.Bool or GlslBaseType.Int or GlslBaseType.UInt or GlslBaseType.Float;

	/// <summary>
	/// Whether the component type is int or uint.
	/// </summary>
	public bool IsInteger => Base is GlslBaseType.Int or GlslBaseType.UInt;

	/// <summary>
	/// The number of components of a scalar, vector or matrix.
	/// </summary>
	public int ComponentCount => Rows * Columns;

	/// <summary>
	/// The type of one array element.
	/// </summary>
	public GlslType Element => IsArray ? this with { ArrayLength = 0 } : this;

	/// <summary>
	/// A scalar of <paramref name="baseType"/>.
	/// </summary>
	public static GlslType Scalar(GlslBaseType baseType)
	{
		return new(baseType, 1, 1, 0, null, null);
	}

	/// <summary>
	/// A vector (or scalar when <paramref name="size"/> is 1) of <paramref name="baseType"/>.
	/// </summary>
	public static GlslType Vector(GlslBaseType baseType, int size)
	{
		return new(baseType, size, 1, 0, null, null);
	}

	/// <summary>
	/// A float matrix with <paramref name="columns"/> columns of <paramref name="rows"/> components.
	/// </summary>
	public static GlslType Matrix(int columns, int rows)
	{
		return new(GlslBaseType.Float, rows, columns, 0, null, null);
	}

	/// <summary>
	/// A struct type.
	/// </summary>
	public static GlslType Struct(string name)
	{
		return new(GlslBaseType.Struct, 1, 1, 0, name, null);
	}

	/// <summary>
	/// The same shape with another component type.
	/// </summary>
	public GlslType WithBase(GlslBaseType baseType)
	{
		return this with { Base = baseType };
	}

	/// <summary>
	/// An array of this type.
	/// </summary>
	public GlslType WithArray(int length)
	{
		return this with { ArrayLength = length };
	}

	/// <summary>
	/// Looks up a built-in GLSL type name: scalars, vectors, matrices and samplers.
	/// </summary>
	public static bool TryParseBuiltin(string name, [NotNullWhen(true)] out GlslType? type)
	{
		type = name switch
		{
			"void" => Void,
			"float" => Float,
			"int" => Int,
			"uint" => UInt,
			"bool" => Bool,
			_ => null,
		};
		if (type is not null)
		{
			return true;
		}

		if (TryParseVector(name, "vec", GlslBaseType.Float, out type)
			|| TryParseVector(name, "ivec", GlslBaseType.Int, out type)
			|| TryParseVector(name, "uvec", GlslBaseType.UInt, out type)
			|| TryParseVector(name, "bvec", GlslBaseType.Bool, out type))
		{
			return true;
		}

		if (name.StartsWith("mat", StringComparison.Ordinal))
		{
			string shape = name[3..];
			if (shape.Length == 1 && TryParseSize(shape[0], out int size))
			{
				type = Matrix(size, size);
				return true;
			}
			if (shape.Length == 3 && shape[1] == 'x' && TryParseSize(shape[0], out int columns) && TryParseSize(shape[2], out int rows))
			{
				type = Matrix(columns, rows);
				return true;
			}
			return false;
		}

		if (GlslSamplerInfo.TryGet(name, out GlslSamplerInfo? sampler))
		{
			type = new GlslType(GlslBaseType.Sampler, 1, 1, 0, name, sampler);
			return true;
		}
		if (GlslImageInfo.TryGet(name, out GlslImageInfo? image))
		{
			type = new GlslType(GlslBaseType.Image, 1, 1, 0, name, null, image);
			return true;
		}
		return false;
	}

	/// <summary>
	/// Whether <paramref name="name"/> names a built-in type, including types HLSL cannot express such as samplerExternalOES or image2D.
	/// </summary>
	public static bool IsBuiltinTypeName(string name)
	{
		return TryParseBuiltin(name, out _)
			|| name.Contains("sampler", StringComparison.Ordinal)
			|| name.StartsWith("image", StringComparison.Ordinal)
			|| name.StartsWith("iimage", StringComparison.Ordinal)
			|| name.StartsWith("uimage", StringComparison.Ordinal)
			|| name is "double" or "atomic_uint" || name.StartsWith("dvec", StringComparison.Ordinal) || name.StartsWith("dmat", StringComparison.Ordinal);
	}

	/// <summary>
	/// The HLSL name of a scalar, vector, matrix or struct type, without the array suffix.
	/// </summary>
	public string ToHlsl()
	{
		if (Base == GlslBaseType.Struct)
		{
			return Name ?? "struct";
		}
		if (Base == GlslBaseType.Sampler)
		{
			return Sampler?.HlslType ?? "Texture2D";
		}
		if (Base == GlslBaseType.Image)
		{
			return Image?.HlslType ?? "RWTexture2D<float4>";
		}
		string component = Base switch
		{
			GlslBaseType.Void => "void",
			GlslBaseType.Bool => "bool",
			GlslBaseType.Int => "int",
			GlslBaseType.UInt => "uint",
			_ => "float",
		};
		if (Base == GlslBaseType.Void || (Rows == 1 && Columns == 1))
		{
			return component;
		}
		if (Columns == 1)
		{
			return string.Create(CultureInfo.InvariantCulture, $"{component}{Rows}");
		}
		return string.Create(CultureInfo.InvariantCulture, $"{component}{Columns}x{Rows}");
	}

	/// <summary>
	/// The GLSL spelling, for messages.
	/// </summary>
	public override string ToString()
	{
		string text = Base switch
		{
			GlslBaseType.Struct or GlslBaseType.Sampler or GlslBaseType.Image => Name ?? Base.ToString(),
			GlslBaseType.Void => "void",
			_ when Columns > 1 => string.Create(CultureInfo.InvariantCulture, $"mat{Columns}x{Rows}"),
			_ when Rows == 1 => Base.ToString().ToLowerInvariant(),
			GlslBaseType.Float => string.Create(CultureInfo.InvariantCulture, $"vec{Rows}"),
			GlslBaseType.Int => string.Create(CultureInfo.InvariantCulture, $"ivec{Rows}"),
			GlslBaseType.UInt => string.Create(CultureInfo.InvariantCulture, $"uvec{Rows}"),
			_ => string.Create(CultureInfo.InvariantCulture, $"bvec{Rows}"),
		};
		return IsArray ? string.Create(CultureInfo.InvariantCulture, $"{text}[{ArrayLength}]") : text;
	}

	private static bool TryParseVector(string name, string prefix, GlslBaseType baseType, [NotNullWhen(true)] out GlslType? type)
	{
		if (name.Length == prefix.Length + 1 && name.StartsWith(prefix, StringComparison.Ordinal) && TryParseSize(name[^1], out int size))
		{
			type = Vector(baseType, size);
			return true;
		}
		type = null;
		return false;
	}

	private static bool TryParseSize(char c, out int size)
	{
		size = c - '0';
		return size is >= 2 and <= 4;
	}
}
