using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// One member of a struct written from a signature.
/// </summary>
/// <param name="Type">The HLSL type, such as float3.</param>
/// <param name="Name">The member name.</param>
/// <param name="Semantic">The semantic with its index.</param>
/// <param name="Modifier">The interpolation modifier, or empty.</param>
/// <param name="Kind">The component type.</param>
/// <param name="Width">The number of components.</param>
/// <param name="Source">The signature element the member was made from, or null for a stub.</param>
internal sealed record class HlslStageMember(string Type, string Name, string Semantic, string Modifier, UsilValueKind Kind, int Width, UsilInputOutput? Source);

/// <summary>
/// A struct written from a signature, and the stages that use it.
/// </summary>
/// <param name="Name">The struct name.</param>
/// <param name="Members">The members in register order.</param>
internal sealed record class HlslStageStruct(string Name, IReadOnlyList<HlslStageMember> Members);

/// <summary>
/// Builds the structs of stage interfaces and the statements that move values between struct members and register variables.
/// </summary>
/// <remarks>
/// Structs follow their signatures member by member in register order, so that the compiler packs them into the same
/// registers. Register variables are float4: an input register is filled lane by lane from the members packed into it,
/// and an output register is copied back into each member, as <see cref="HlslVariantWriter"/> does for vertex and
/// fragment programs.
/// </remarks>
internal static class HlslStageStructs
{
	/// <summary>
	/// Creates the members of a struct for <paramref name="elements"/>.
	/// </summary>
	/// <param name="elements">The signature elements, in register order.</param>
	/// <param name="getModifier">The interpolation modifier of an element.</param>
	/// <param name="getName">The member name of an element, or null for the name of its semantic (see
	/// <see cref="Naming.HlslInterfaceNames.BySemantic(UsilInputOutput)"/>).</param>
	/// <remarks>
	/// The tessellation factors of a patch (SV_TessFactor, and SV_InsideTessFactor of a quad) become the elements of one
	/// array member, <c>float tessfactor[3] : SV_TessFactor</c>, as in the original source: DXC accepts tessellation
	/// factors only as an array of the size of the domain, and FXC packs the array into the same registers as separate
	/// members. Each element is a member of its own named <c>tessfactor[i]</c>, so that the statements that read and write
	/// members index the array, and <see cref="WriteStruct"/> declares the array once. DXC packs other patch constants of up
	/// to three components into the rows of the factors, so a DXIL signature can list them between the factors; the factors
	/// are grouped by semantic across the whole signature, and the other members keep their signature order.
	/// </remarks>
	public static List<HlslStageMember> CreateMembers(IEnumerable<UsilInputOutput> elements, Func<UsilInputOutput, string> getModifier, Func<UsilInputOutput, string>? getName = null)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		List<UsilInputOutput> list = [.. elements];
		Dictionary<string, string> arrays = new(StringComparer.OrdinalIgnoreCase);
		List<HlslStageMember> members = [];
		foreach (UsilInputOutput element in list)
		{
			if (IsTessellationFactorArray(element, list))
			{
				if (!arrays.TryGetValue(element.SemanticName, out string? arrayName))
				{
					arrayName = UniqueName(Naming.HlslInterfaceNames.BySemantic(element.SemanticName, 0), names);
					arrays.Add(element.SemanticName, arrayName);
				}
				string name = string.Create(CultureInfo.InvariantCulture, $"{arrayName}[{element.SemanticIndex}]");
				members.Add(new HlslStageMember("float", name, element.Type, getModifier(element), UsilValueKind.Float, 1, element));
				continue;
			}
			members.Add(CreateMember(element, names, getModifier(element), getName?.Invoke(element)));
		}
		return members;
	}

	/// <summary>
	/// Whether <paramref name="element"/> is one of several scalar tessellation factors of the same kind in
	/// <paramref name="elements"/>, whose semantic indices are 0 to n - 1, which are written as one array.
	/// </summary>
	/// <remarks>
	/// The factors need not follow each other: other patch constants can be listed between them (see <see cref="CreateMembers"/>).
	/// </remarks>
	private static bool IsTessellationFactorArray(UsilInputOutput element, List<UsilInputOutput> elements)
	{
		if (element.SemanticName.ToUpperInvariant() is not ("SV_TESSFACTOR" or "SV_INSIDETESSFACTOR"))
		{
			return false;
		}
		List<UsilInputOutput> factors = elements.FindAll(e => string.Equals(e.SemanticName, element.SemanticName, StringComparison.OrdinalIgnoreCase));
		if (factors.Count < 2)
		{
			return false;
		}
		HashSet<int> indices = [];
		foreach (UsilInputOutput factor in factors)
		{
			if (factor.SemanticIndex < 0 || factor.SemanticIndex >= factors.Count || !indices.Add(factor.SemanticIndex)
				|| factor.ComponentCount != 1 || factor.Kind != UsilValueKind.Float)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The array a member is an element of, such as <c>tessfactor</c> for <c>tessfactor[1]</c>, or null.
	/// </summary>
	private static string? GetArrayName(HlslStageMember member)
	{
		int bracket = member.Name.IndexOf('[', StringComparison.Ordinal);
		return bracket > 0 ? member.Name[..bracket] : null;
	}

	/// <summary>
	/// Creates the member for one signature element, with a name that is unique among <paramref name="names"/>.
	/// </summary>
	/// <param name="element">The signature element.</param>
	/// <param name="names">The names the struct's members already have.</param>
	/// <param name="modifier">The interpolation modifier, or empty.</param>
	/// <param name="name">The member name, or null for the name of the element's semantic.</param>
	public static HlslStageMember CreateMember(UsilInputOutput element, HashSet<string> names, string modifier, string? name = null)
	{
		string baseName = name ?? Naming.HlslInterfaceNames.BySemantic(element);
		string type = string.Equals(element.SemanticName, "SV_IsFrontFace", StringComparison.OrdinalIgnoreCase)
			? "bool"
			: GetTypeName(element.Kind, element.ComponentCount);
		return new HlslStageMember(type, UniqueName(baseName, names), element.Type, modifier, element.Kind, Math.Max(element.ComponentCount, 1), element);
	}

	/// <summary>
	/// Returns <paramref name="name"/>, or the name with a number added when it is already in <paramref name="names"/>, and adds it.
	/// </summary>
	public static string UniqueName(string name, HashSet<string> names)
	{
		string result = name;
		for (int i = 1; !names.Add(result); i++)
		{
			result = string.Create(CultureInfo.InvariantCulture, $"{name}_{i}");
		}
		return result;
	}

	/// <summary>
	/// The HLSL type of <paramref name="width"/> components of <paramref name="kind"/>, such as uint2.
	/// </summary>
	public static string GetTypeName(UsilValueKind kind, int width)
	{
		string baseName = kind switch
		{
			UsilValueKind.Int => "int",
			UsilValueKind.UInt => "uint",
			_ => "float",
		};
		return width <= 1 ? baseName : string.Create(CultureInfo.InvariantCulture, $"{baseName}{width}");
	}

	/// <summary>
	/// Whether two member lists have the same semantics and types, and, when <paramref name="compareModifiers"/> is set, the same modifiers.
	/// </summary>
	public static bool SameMembers(IReadOnlyList<HlslStageMember> a, IReadOnlyList<HlslStageMember> b, bool compareModifiers)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; i++)
		{
			if (!string.Equals(a[i].Semantic, b[i].Semantic, StringComparison.OrdinalIgnoreCase)
				|| !string.Equals(a[i].Type, b[i].Type, StringComparison.Ordinal)
				|| (compareModifiers && !string.Equals(a[i].Modifier, b[i].Modifier, StringComparison.Ordinal)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Writes a struct declaration.
	/// </summary>
	public static void WriteStruct(StringBuilder builder, int indent, HlslStageStruct type)
	{
		string tabs = new('\t', indent);
		builder.Append(tabs).Append("struct ").Append(type.Name).Append('\n');
		builder.Append(tabs).Append("{\n");
		HashSet<string> declaredArrays = new(StringComparer.Ordinal);
		foreach (HlslStageMember member in type.Members)
		{
			string? arrayName = GetArrayName(member);
			if (arrayName is not null && !declaredArrays.Add(arrayName))
			{
				// The first element of the array declared it.
				continue;
			}
			builder.Append(tabs).Append('\t');
			if (member.Modifier.Length > 0)
			{
				builder.Append(member.Modifier).Append(' ');
			}
			if (arrayName is not null)
			{
				// The array takes the place of its first element, with the semantic of element 0; other members can lie between its elements.
				int count = type.Members.Count(m => string.Equals(GetArrayName(m), arrayName, StringComparison.Ordinal));
				string semantic = member.Source?.SemanticName ?? member.Semantic;
				builder.Append(member.Type).Append(' ').Append(arrayName).Append('[').Append(count.ToString(CultureInfo.InvariantCulture)).Append("] : ").Append(semantic).Append(";\n");
				continue;
			}
			builder.Append(member.Type).Append(' ').Append(member.Name).Append(" : ").Append(member.Semantic).Append(";\n");
		}
		builder.Append(tabs).Append("};\n");
	}

	/// <summary>
	/// The member made from an element with the same semantic as <paramref name="element"/>, or null.
	/// </summary>
	public static HlslStageMember? FindMember(IReadOnlyList<HlslStageMember> members, UsilInputOutput element)
	{
		foreach (HlslStageMember member in members)
		{
			if (member.Source is not null && member.Source.HasSameSemantic(element))
			{
				return member;
			}
		}
		return null;
	}

	/// <summary>
	/// The float4 value of each register of <paramref name="elements"/>, built from the struct members the elements are read from.
	/// </summary>
	/// <param name="elements">The elements, such as a program's inputs.</param>
	/// <param name="findSource">The expression and member each element is read from, or null when nothing provides it.</param>
	/// <returns>The register numbers in order, each with its float4 expression.</returns>
	public static List<(int Register, string Value)> BuildRegisters(IEnumerable<UsilInputOutput> elements, Func<UsilInputOutput, (string Expression, HlslStageMember Member)?> findSource)
	{
		List<(int, string)> result = [];
		foreach (IGrouping<int, UsilInputOutput> register in elements.Where(i => i.Register >= 0).GroupBy(i => i.Register).OrderBy(g => g.Key))
		{
			LaneSource?[] lanes = new LaneSource?[4];
			foreach (UsilInputOutput input in register)
			{
				if (findSource(input) is not { } source)
				{
					continue;
				}
				for (int k = 0; k < input.ComponentCount; k++)
				{
					int lane = input.FirstComponent + k;
					if (lane < 4)
					{
						lanes[lane] = k < source.Member.Width ? new LaneSource(source.Expression, k, source.Member) : null;
					}
				}
			}
			result.Add((register.Key, BuildVector(lanes)));
		}
		return result;
	}

	/// <summary>
	/// Declares the output register variables of <paramref name="program"/>: <c>outN</c>, or <c>uint4 ioutN</c> for registers
	/// with integer elements, and the variables of outputs without a register such as <c>oDepth</c>.
	/// </summary>
	public static void AddOutputRegisters(List<string> prologue, UShaderProgram program)
	{
		foreach (int register in program.Outputs.Where(o => o.Register >= 0).Select(o => o.Register).Distinct().Order())
		{
			// Registers with integer elements are kept as uint, see UsilRegisterStorageAnalyzer.
			bool integer = HasIntegerElement(program, register);
			prologue.Add($"{(integer ? "uint4 i" : "float4 ")}{UsilOperand.GetTypeShortForm(UsilOperandType.OutputRegister)}{register.ToString(CultureInfo.InvariantCulture)} = 0;");
		}
		foreach (UsilInputOutput output in program.Outputs.Where(o => o.Register < 0))
		{
			string name = HlslNamingUtils.GetSpecialInputOutputName(output.SemanticName);
			if (name.Length > 0)
			{
				prologue.Add($"{GetTypeName(output.Kind, 1)} {name} = 0;");
			}
		}
	}

	/// <summary>
	/// Whether an output register of <paramref name="program"/> holds an integer element, and so is kept as uint.
	/// </summary>
	public static bool HasIntegerElement(UShaderProgram program, int register)
	{
		return program.Outputs.Any(o => o.Register == register && o.Kind != UsilValueKind.Float);
	}

	/// <summary>
	/// The expression that reads output <paramref name="output"/> of <paramref name="program"/> from its register variable,
	/// converted to the type of <paramref name="member"/>.
	/// </summary>
	public static string ReadOutput(UShaderProgram program, UsilInputOutput output, HlslStageMember member)
	{
		if (output.Register < 0)
		{
			string name = HlslNamingUtils.GetSpecialInputOutputName(output.SemanticName);
			return name.Length > 0 ? name : "0";
		}
		bool integer = HasIntegerElement(program, output.Register);
		string variable = $"{(integer ? "i" : string.Empty)}{UsilOperand.GetTypeShortForm(UsilOperandType.OutputRegister)}{output.Register.ToString(CultureInfo.InvariantCulture)}";
		return ReadLanes(variable, output, member, integer ? UsilValueKind.UInt : UsilValueKind.Float);
	}

	/// <summary>
	/// The expression that reads the lanes of <paramref name="element"/> from the register variable <paramref name="variable"/>,
	/// whose storage is <paramref name="storage"/>, converted to the type of <paramref name="member"/>.
	/// </summary>
	public static string ReadLanes(string variable, UsilInputOutput element, HlslStageMember member, UsilValueKind storage)
	{
		StringBuilder swizzle = new(".");
		for (int k = 0; k < element.ComponentCount; k++)
		{
			swizzle.Append(UsilConstants.MaskChars[(element.FirstComponent + k) & 3]);
		}
		string value = swizzle.Length == 5 ? variable : $"{variable}{swizzle}";
		bool integer = storage != UsilValueKind.Float;
		return (member.Kind, integer) switch
		{
			(UsilValueKind.Int, _) => $"asint({value})",
			(UsilValueKind.UInt, false) => $"asuint({value})",
			(UsilValueKind.Float, true) => $"asfloat({value})",
			_ => value,
		};
	}

	/// <summary>
	/// Writes the statements that copy every member of <paramref name="members"/> from the output registers of
	/// <paramref name="program"/> into the struct variable <paramref name="target"/>.
	/// </summary>
	/// <param name="program">The program whose output registers are read.</param>
	/// <param name="outputs">The outputs the members can come from, such as the outputs of one stream.</param>
	/// <param name="members">The members to fill; a member no output provides is set to 0.</param>
	/// <param name="target">The struct variable.</param>
	public static List<string> CopyOutputs(UShaderProgram program, IReadOnlyList<UsilInputOutput> outputs, IReadOnlyList<HlslStageMember> members, string target)
	{
		List<string> lines = [];
		foreach (HlslStageMember member in members)
		{
			UsilInputOutput? output = member.Source is null ? null : outputs.FirstOrDefault(o => o.HasSameSemantic(member.Source));
			lines.Add(output is null
				? $"{target}.{member.Name} = 0;"
				: $"{target}.{member.Name} = {ReadOutput(program, output, member)};");
		}
		return lines;
	}

	/// <summary>
	/// One register lane filled from component <paramref name="Component"/> of a member.
	/// </summary>
	private sealed record class LaneSource(string Expression, int Component, HlslStageMember Member);

	/// <summary>
	/// Builds a float4 from lane sources, grouping consecutive components of the same member and filling missing lanes with zero.
	/// </summary>
	private static string BuildVector(LaneSource?[] lanes)
	{
		List<string> parts = [];
		int lane = 0;
		while (lane < 4)
		{
			LaneSource? source = lanes[lane];
			if (source is null)
			{
				parts.Add("0.0");
				lane++;
				continue;
			}
			int end = lane + 1;
			while (end < 4 && lanes[end] is { } next && ReferenceEquals(next.Member, source.Member)
				&& string.Equals(next.Expression, source.Expression, StringComparison.Ordinal) && next.Component == source.Component + (end - lane))
			{
				end++;
			}
			int count = end - lane;
			string value = source.Expression;
			if (!(source.Component == 0 && count == source.Member.Width))
			{
				StringBuilder swizzle = new(".");
				for (int k = 0; k < count; k++)
				{
					swizzle.Append(UsilConstants.MaskChars[source.Component + k]);
				}
				value += swizzle.ToString();
			}
			if (string.Equals(source.Member.Type, "bool", StringComparison.Ordinal))
			{
				value = $"asfloat({value} ? 0xFFFFFFFFu : 0u)";
			}
			else if (source.Member.Kind != UsilValueKind.Float)
			{
				value = $"asfloat({value})";
			}
			parts.Add(value);
			lane = end;
		}
		return parts.Count == 1 ? parts[0] : $"float4({string.Join(", ", parts)})";
	}
}
