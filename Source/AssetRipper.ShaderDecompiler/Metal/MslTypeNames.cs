using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Resolves MSL type names to <see cref="MslType"/>.
/// </summary>
internal static class MslTypeNames
{
	private static readonly (string Name, MslScalarType Scalar)[] Scalars =
	[
		("bool", MslScalarType.Bool),
		("half", MslScalarType.Half),
		("float", MslScalarType.Float),
		("uint", MslScalarType.UInt),
		("int", MslScalarType.Int),
		("ushort", MslScalarType.UInt),
		("short", MslScalarType.Int),
		("uchar", MslScalarType.UInt),
		("char", MslScalarType.Int),
		("ulong", MslScalarType.UInt),
		("long", MslScalarType.Int),
	];

	/// <summary>
	/// Parses a scalar, vector or matrix type name such as <c>float4</c>, <c>half3x3</c>, <c>packed_float3</c> or <c>uint32_t</c>.
	/// </summary>
	public static bool TryParseNumeric(string name, out MslType type)
	{
		type = MslType.Unknown;
		switch (name)
		{
			case "int8_t":
			case "int16_t":
			case "int32_t":
			case "int64_t":
			case "ptrdiff_t":
				type = MslType.Int;
				return true;
			case "uint8_t":
			case "uint16_t":
			case "uint32_t":
			case "uint64_t":
			case "size_t":
				type = MslType.UInt;
				return true;
		}

		string text = name.StartsWith("packed_", StringComparison.Ordinal) ? name["packed_".Length..] : name;
		foreach ((string scalarName, MslScalarType scalar) in Scalars)
		{
			if (!text.StartsWith(scalarName, StringComparison.Ordinal))
			{
				continue;
			}
			string suffix = text[scalarName.Length..];
			if (suffix.Length == 0)
			{
				type = MslType.CreateScalar(scalar);
				return true;
			}
			if (suffix.Length == 1 && suffix[0] is >= '2' and <= '4')
			{
				type = MslType.CreateVector(scalar, suffix[0] - '0');
				return true;
			}
			if (suffix.Length == 3 && suffix[1] == 'x' && suffix[0] is >= '2' and <= '4' && suffix[2] is >= '2' and <= '4' && scalar is MslScalarType.Float or MslScalarType.Half)
			{
				type = MslType.CreateMatrix(scalar, suffix[0] - '0', suffix[2] - '0');
				return true;
			}
			return false;
		}
		return false;
	}

	/// <summary>
	/// Resolves a written type, ignoring address spaces, references and pointers.
	/// </summary>
	/// <param name="reference">The type as written.</param>
	/// <param name="structs">The names of the structs the program declares.</param>
	/// <param name="aliases">The type aliases of the program, or template parameter bindings.</param>
	public static MslType Resolve(MslTypeReference reference, IReadOnlySet<string> structs, IReadOnlyDictionary<string, MslType> aliases)
	{
		string name = reference.Name;
		if (aliases.TryGetValue(name, out MslType? aliased))
		{
			return aliased;
		}
		if (TryParseNumeric(name, out MslType numeric))
		{
			return numeric;
		}
		if (structs.Contains(name))
		{
			return MslType.CreateStruct(name);
		}
		if (name == "void")
		{
			return MslType.Void;
		}
		if (name == "sampler")
		{
			return MslType.Sampler;
		}
		if (name.StartsWith("texture", StringComparison.Ordinal) || name.StartsWith("depth", StringComparison.Ordinal))
		{
			MslScalarType scalar = MslScalarType.Float;
			string access = "sample";
			if (reference.TemplateArguments.Count > 0 && TryParseNumeric(reference.TemplateArguments[0].Name, out MslType element))
			{
				scalar = element.Scalar;
			}
			if (reference.TemplateArguments.Count > 1)
			{
				string accessName = reference.TemplateArguments[1].Name;
				access = accessName.StartsWith("access::", StringComparison.Ordinal) ? accessName["access::".Length..] : accessName;
			}
			return MslType.CreateTexture(name, scalar, access);
		}
		if (name is "vec" && reference.TemplateArguments.Count == 2 && TryParseNumeric(reference.TemplateArguments[0].Name, out MslType vectorScalar)
			&& int.TryParse(reference.TemplateArguments[1].Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
		{
			return MslType.CreateVector(vectorScalar.Scalar, count);
		}
		if (name is "interpolant" && reference.TemplateArguments.Count > 0)
		{
			// SPIRV-Cross's interpolant<T, interpolation::...> holds a stage input that is read through its interpolate_at_* methods.
			return Resolve(reference.TemplateArguments[0], structs, aliases);
		}
		if (name is "array" or "spvUnsafeArray" && reference.TemplateArguments.Count == 2
			&& int.TryParse(reference.TemplateArguments[1].Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int length))
		{
			return MslType.CreateArray(Resolve(reference.TemplateArguments[0], structs, aliases), length);
		}
		return MslType.Unknown;
	}
}
