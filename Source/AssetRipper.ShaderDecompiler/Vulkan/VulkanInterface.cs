using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Recovers the HLSL semantics of the vertex inputs and of the values passed from the vertex to the fragment stage.
/// </summary>
/// <remarks>
/// <para>
/// SPIR-V identifies inputs and outputs only by location. Vertex inputs get their semantic from Unity's bind channels: each
/// maps a mesh channel (position, normal, tangent, color, texture coordinates, blend weights and indices) to a generic
/// attribute, and attribute <c>n + 1</c> is location <c>n</c>. The offset is checked against the locations the program
/// declares, and when it does not fit the channels are assigned to the locations in order.
/// </para>
/// <para>
/// Varyings are matched by location between the two stages. Unity keeps the debug names of some of them (<c>vs_TEXCOORD0</c>),
/// which give the original semantic; the others get the lowest unused TEXCOORD index, the same in both stages.
/// </para>
/// </remarks>
internal sealed partial class VulkanInterface
{
	private const uint FirstAttribute = (uint)VertexComponent.Attrib0;

	private VulkanInterface()
	{
	}

	/// <summary>
	/// The semantic of each vertex input location.
	/// </summary>
	public Dictionary<uint, (string Name, int Index)> VertexInputs { get; } = [];

	/// <summary>
	/// The semantic of each varying, by location and component.
	/// </summary>
	public Dictionary<(uint Location, uint Component), (string Name, int Index)> Varyings { get; } = [];

	/// <summary>
	/// The values the vertex stage passes on, in location order, with their component type and count; vectors and scalars only.
	/// </summary>
	public List<(uint Location, uint Component, UsilValueKind Kind, int Count)> VertexOutputs { get; } = [];

	/// <summary>
	/// Builds the semantics from the bind channels and the modules of the vertex and fragment stages.
	/// </summary>
	/// <param name="channels">Unity's bind channels of the sub-program.</param>
	/// <param name="vertex">The vertex module, or null.</param>
	/// <param name="fragment">The fragment module, or null.</param>
	public static VulkanInterface Create(IReadOnlyList<ShaderBindChannel> channels, SpirvModule? vertex, SpirvModule? fragment)
	{
		VulkanInterface result = new();
		if (vertex is not null)
		{
			result.MapVertexInputs(channels, vertex);
		}

		// Varyings: vertex outputs and fragment inputs that have a location.
		SortedDictionary<(uint, uint), string?> varyings = [];
		if (vertex is not null)
		{
			AddLocations(vertex, SpirvStorageClass.Output, varyings);
			result.AddVertexOutputs(vertex);
		}
		if (fragment is not null)
		{
			AddLocations(fragment, SpirvStorageClass.Input, varyings);
		}
		HashSet<(string, int)> used = [];
		foreach (((uint location, uint component), string? name) in varyings)
		{
			if (name is not null && TryParseSemantic(name, out string semantic, out int index) && used.Add((semantic, index)))
			{
				result.Varyings[(location, component)] = (semantic, index);
			}
		}
		int next = 0;
		foreach ((uint, uint) key in varyings.Keys)
		{
			if (result.Varyings.ContainsKey(key))
			{
				continue;
			}
			while (used.Contains(("TEXCOORD", next)))
			{
				next++;
			}
			used.Add(("TEXCOORD", next));
			result.Varyings[key] = ("TEXCOORD", next);
		}
		return result;
	}

	/// <summary>
	/// The semantic of a mesh channel, as Unity numbers them in bind channel sources.
	/// </summary>
	public static (string Name, int Index)? GetChannelSemantic(uint channel)
	{
		return channel switch
		{
			0 => ("POSITION", 0),
			1 => ("NORMAL", 0),
			2 => ("TANGENT", 0),
			3 => ("COLOR", 0),
			>= 4 and <= 11 => ("TEXCOORD", (int)channel - 4),
			12 => ("BLENDWEIGHTS", 0),
			13 => ("BLENDINDICES", 0),
			_ => null,
		};
	}

	/// <summary>
	/// Reads the semantic from a debug name such as <c>vs_TEXCOORD1</c> or <c>in_POSITION0</c>.
	/// </summary>
	public static bool TryParseSemantic(string name, out string semantic, out int index)
	{
		Match match = SemanticNameRegex().Match(name);
		if (!match.Success)
		{
			semantic = string.Empty;
			index = 0;
			return false;
		}
		semantic = match.Groups[1].Value.ToUpperInvariant();
		index = match.Groups[2].Length > 0 ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
		return true;
	}

	private void MapVertexInputs(IReadOnlyList<ShaderBindChannel> channels, SpirvModule vertex)
	{
		SortedDictionary<(uint, uint), string?> locations = [];
		AddLocations(vertex, SpirvStorageClass.Input, locations);
		HashSet<uint> declared = locations.Keys.Select(k => k.Item1).ToHashSet();
		List<(uint Attribute, (string, int) Semantic)> attributes = [];
		foreach (ShaderBindChannel channel in channels)
		{
			uint target = (uint)channel.Target;
			if (target >= FirstAttribute && target < (uint)VertexComponent.Count && GetChannelSemantic(channel.Source) is { } semantic)
			{
				attributes.Add((target - FirstAttribute, semantic));
			}
		}

		// Attribute n + 1 is location n in every version seen; fall back to attribute n, then to declaration order.
		bool mapped = false;
		foreach (uint shift in (ReadOnlySpan<uint>)[1, 0])
		{
			if (attributes.Count > 0 && attributes.All(a => a.Attribute >= shift && declared.Contains(a.Attribute - shift)))
			{
				foreach ((uint attribute, (string, int) semantic) in attributes)
				{
					VertexInputs[attribute - shift] = semantic;
				}
				mapped = true;
				break;
			}
		}
		if (!mapped)
		{
			List<uint> ordered = declared.Order().ToList();
			List<(uint Attribute, (string, int) Semantic)> sorted = attributes.OrderBy(a => a.Attribute).ToList();
			for (int i = 0; i < Math.Min(ordered.Count, sorted.Count); i++)
			{
				VertexInputs[ordered[i]] = sorted[i].Semantic;
			}
		}

		HashSet<(string, int)> used = VertexInputs.Values.ToHashSet();
		foreach (((uint location, uint _), string? name) in locations)
		{
			if (VertexInputs.ContainsKey(location))
			{
				continue;
			}
			if (name is not null && TryParseSemantic(name, out string semantic, out int index) && used.Add((semantic, index)))
			{
				VertexInputs[location] = (semantic, index);
				continue;
			}
			int next = 0;
			while (used.Contains(("TEXCOORD", next)))
			{
				next++;
			}
			used.Add(("TEXCOORD", next));
			VertexInputs[location] = ("TEXCOORD", next);
		}
	}

	private void AddVertexOutputs(SpirvModule vertex)
	{
		SpirvEntryPoint? entryPoint = vertex.EntryPoints.FirstOrDefault(e => e.Model == SpirvExecutionModel.Vertex);
		foreach (SpirvInstruction variable in vertex.GlobalVariables)
		{
			uint id = variable[1];
			if ((SpirvStorageClass)variable[2] != SpirvStorageClass.Output || (entryPoint is not null && !entryPoint.Interface.Contains(id))
				|| vertex.GetDecorationValue(id, SpirvDecoration.Location) is not { } location)
			{
				continue;
			}
			SpirvType type = vertex.GetType(vertex.GetType(variable[0]).ElementType);
			int count = type.Kind == SpirvTypeKind.Vector ? type.Count : type.IsScalar ? 1 : 0;
			SpirvType scalar = type.Kind == SpirvTypeKind.Vector ? vertex.GetType(type.ElementType) : type;
			UsilValueKind kind = scalar.Kind switch
			{
				SpirvTypeKind.Float => UsilValueKind.Float,
				SpirvTypeKind.Int when scalar.Signed => UsilValueKind.Int,
				_ => UsilValueKind.UInt,
			};
			if (count > 0)
			{
				VertexOutputs.Add((location, vertex.GetDecorationValue(id, SpirvDecoration.Component) ?? 0, kind, count));
			}
		}
		VertexOutputs.Sort((a, b) => a.Location != b.Location ? a.Location.CompareTo(b.Location) : a.Component.CompareTo(b.Component));
	}

	private static void AddLocations(SpirvModule module, SpirvStorageClass storage, SortedDictionary<(uint, uint), string?> locations)
	{
		foreach (SpirvInstruction variable in module.GlobalVariables)
		{
			if ((SpirvStorageClass)variable[2] != storage)
			{
				continue;
			}
			uint id = variable[1];
			if (module.GetDecorationValue(id, SpirvDecoration.Location) is not { } location)
			{
				continue;
			}
			uint component = module.GetDecorationValue(id, SpirvDecoration.Component) ?? 0;
			string? name = module.GetName(id);
			if (!locations.TryGetValue((location, component), out string? existing) || existing is null)
			{
				locations[(location, component)] = name;
			}
		}
	}

	[GeneratedRegex("^(?:in|vs|gs|ds|hs|ps)_([A-Za-z_]*[A-Za-z])([0-9]*)$", RegexOptions.CultureInvariant)]
	private static partial Regex SemanticNameRegex();
}
