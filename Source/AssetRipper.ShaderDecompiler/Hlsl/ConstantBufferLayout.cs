using AssetRipper.ShaderDecompiler.Blobs;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The members of a constant buffer or struct at their byte offsets, written with padding so that HLSL packs them at the same offsets.
/// </summary>
/// <remarks>
/// <para>
/// Unity records only the members a program uses, but the compiler keeps the whole declared layout, including unused members.
/// The gaps are filled with padding members, so that every member Unity binds by offset ends up at its original offset
/// and the buffer keeps its original size. This matters most for UnityPerMaterial, which the SRP Batcher requires to have
/// the same layout in every pass.
/// </para>
/// <para>
/// HLSL packing rules: scalars and vectors may not cross a 16-byte boundary; arrays, matrices and structs start on one;
/// every array element except the last takes whole 16-byte registers. Matrices are column-major, one register per column.
/// </para>
/// </remarks>
internal sealed class ConstantBufferLayout
{
	private readonly Dictionary<string, Field> fields = new(StringComparer.Ordinal);

	/// <summary>
	/// One member.
	/// </summary>
	/// <param name="Name">The member name.</param>
	/// <param name="Offset">The byte offset.</param>
	/// <param name="Size">The bytes from the offset to the end of the last component.</param>
	/// <param name="Declaration">The HLSL declaration without the semicolon, such as <c>float4 _Color</c>.</param>
	public sealed record class Field(string Name, int Offset, int Size, string Declaration);

	/// <summary>
	/// The size of the buffer in bytes.
	/// </summary>
	public int Size { get; private set; }

	/// <summary>
	/// Whether two members could not be placed together: they overlap, or one name has two offsets or types.
	/// </summary>
	public bool HasConflict { get; private set; }

	/// <summary>
	/// The members in offset order.
	/// </summary>
	public IEnumerable<Field> Fields => fields.Values.OrderBy(f => f.Offset).ThenBy(f => f.Name, StringComparer.Ordinal);

	/// <summary>
	/// Adds the members of a Unity constant buffer.
	/// </summary>
	/// <param name="buffer">The buffer.</param>
	/// <param name="sizeMustMatch">Whether a different size than the members added so far is a conflict.</param>
	public void Add(ConstantBuffer buffer, bool sizeMustMatch)
	{
		if (sizeMustMatch && Size > 0 && RoundUp(Size) != RoundUp(buffer.Size))
		{
			HasConflict = true;
		}
		Size = Math.Max(Size, buffer.Size);
		foreach (ConstantBufferParameter parameter in buffer.Parameters)
		{
			if (!parameter.Name.Contains('.', StringComparison.Ordinal))
			{
				Add(CreateField(parameter, parameter.Name, parameter.Index));
			}
		}
		foreach (StructParameter structParameter in buffer.Structs)
		{
			int count = Math.Max(structParameter.ArraySize, 1);
			int size = (count - 1) * RoundUp(structParameter.Size) + structParameter.Size;
			string array = structParameter.ArraySize > 0 ? $"[{structParameter.ArraySize.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
			Add(new Field(structParameter.Name, structParameter.Index, size, $"{GetStructTypeName(structParameter)} {structParameter.Name}{array}"));
		}
	}

	/// <summary>
	/// Adds the members of a struct, with offsets relative to the struct.
	/// </summary>
	public void Add(StructParameter structParameter)
	{
		Size = Math.Max(Size, structParameter.Size);
		string prefix = structParameter.Name + ".";
		foreach (ConstantBufferParameter member in structParameter.Parameters)
		{
			string name = member.Name.StartsWith(prefix, StringComparison.Ordinal) ? member.Name[prefix.Length..] : member.Name;
			// Members normally store offsets relative to the struct; convert absolute offsets just in case.
			int offset = member.Index >= structParameter.Size && structParameter.Index > 0 ? member.Index - structParameter.Index : member.Index;
			Add(CreateField(member, name, offset));
		}
	}

	/// <summary>
	/// Adds every member of <paramref name="other"/>.
	/// </summary>
	public void Add(ConstantBufferLayout other)
	{
		Size = Math.Max(Size, other.Size);
		HasConflict |= other.HasConflict;
		foreach (Field field in other.fields.Values)
		{
			Add(field);
		}
	}

	/// <summary>
	/// A copy of this layout without the members named in <paramref name="names"/>, whose bytes become padding.
	/// </summary>
	public ConstantBufferLayout Without(IReadOnlySet<string> names)
	{
		ConstantBufferLayout result = new();
		result.Size = Size;
		result.HasConflict = HasConflict;
		foreach (Field field in fields.Values)
		{
			if (!names.Contains(field.Name))
			{
				result.fields.Add(field.Name, field);
			}
		}
		return result;
	}

	/// <summary>
	/// The name of the struct type declared for a struct parameter.
	/// </summary>
	public static string GetStructTypeName(StructParameter structParameter)
	{
		return $"{structParameter.Name}_Type";
	}

	private void Add(Field field)
	{
		if (fields.TryGetValue(field.Name, out Field? existing))
		{
			if (existing.Offset != field.Offset || !string.Equals(existing.Declaration, field.Declaration, StringComparison.Ordinal))
			{
				HasConflict = true;
			}
			return;
		}
		foreach (Field other in fields.Values)
		{
			if (field.Offset < other.Offset + other.Size && other.Offset < field.Offset + field.Size)
			{
				HasConflict = true;
			}
		}
		fields.Add(field.Name, field);
	}

	private static Field CreateField(ConstantBufferParameter parameter, string name, int offset)
	{
		string array = parameter.ArraySize > 0 ? $"[{parameter.ArraySize.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
		return new Field(name, offset, GetSize(parameter), $"{HlslNamingUtils.GetConstantBufferParamTypeName(parameter)} {name}{array}");
	}

	/// <summary>
	/// The bytes a parameter covers, from its first to its last component.
	/// </summary>
	public static int GetSize(ConstantBufferParameter parameter)
	{
		int elementSize;
		int stride;
		if (parameter.IsMatrix)
		{
			int rows = Math.Max(parameter.Rows, 1);
			int columns = Math.Max(parameter.Columns, 1);
			elementSize = (columns - 1) * 16 + rows * 4;
			stride = columns * 16;
		}
		else
		{
			int components = parameter.Columns == 1 ? parameter.Rows : parameter.Rows == 1 ? parameter.Columns : parameter.Rows * parameter.Columns;
			elementSize = Math.Clamp(components, 1, 4) * 4;
			stride = 16;
		}
		return parameter.ArraySize > 0 ? (parameter.ArraySize - 1) * stride + elementSize : elementSize;
	}

	/// <summary>
	/// Writes the member declarations with padding, one per line.
	/// </summary>
	/// <param name="paddingPrefix">The name prefix of padding members; the byte offset is appended.</param>
	/// <param name="padToSize">Whether to pad the end up to <see cref="Size"/>.</param>
	public List<string> WriteMembers(string paddingPrefix, bool padToSize)
	{
		return WriteMembers(paddingPrefix, padToSize, 0);
	}

	/// <summary>
	/// Writes the member declarations with padding from byte <paramref name="start"/>, where declarations before them end.
	/// </summary>
	/// <param name="paddingPrefix">The name prefix of padding members; the byte offset is appended.</param>
	/// <param name="padToSize">Whether to pad the end up to <see cref="Size"/>.</param>
	/// <param name="start">The offset the first member or padding starts at; no member may start before it.</param>
	public List<string> WriteMembers(string paddingPrefix, bool padToSize, int start)
	{
		List<string> lines = [];
		int position = start;
		foreach (Field field in Fields)
		{
			AddPadding(lines, ref position, field.Offset, paddingPrefix);
			lines.Add($"{field.Declaration};");
			position = Math.Max(position, field.Offset + field.Size);
		}
		if (padToSize && RoundUp(position) < RoundUp(Size))
		{
			AddPadding(lines, ref position, RoundUp(Size), paddingPrefix);
		}
		return lines;
	}

	private static void AddPadding(List<string> lines, ref int position, int target, string prefix)
	{
		while (position < target)
		{
			int inRegister = position % 16;
			if (inRegister != 0 || target - position < 16)
			{
				int components = Math.Min(16 - inRegister, target - position) / 4;
				if (components <= 0)
				{
					return;
				}
				string type = components == 1 ? "float" : $"float{components.ToString(CultureInfo.InvariantCulture)}";
				lines.Add($"{type} {prefix}{position.ToString(CultureInfo.InvariantCulture)};");
				position += components * 4;
			}
			else
			{
				int registers = (target - position) / 16;
				string array = registers == 1 ? string.Empty : $"[{registers.ToString(CultureInfo.InvariantCulture)}]";
				lines.Add($"float4 {prefix}{position.ToString(CultureInfo.InvariantCulture)}{array};");
				position += registers * 16;
			}
		}
	}

	/// <summary>
	/// A stable text of the layout, used to tell whether two layouts are the same.
	/// </summary>
	public string GetKey()
	{
		StringBuilder builder = new();
		builder.Append(Size.ToString(CultureInfo.InvariantCulture));
		foreach (Field field in Fields)
		{
			builder.Append('|').Append(field.Offset.ToString(CultureInfo.InvariantCulture)).Append(':').Append(field.Declaration);
		}
		return builder.ToString();
	}

	private static int RoundUp(int value)
	{
		return (value + 15) & ~15;
	}
}
