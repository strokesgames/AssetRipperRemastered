using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Builds the constant buffer, texture, sampler and buffer declarations of a pass from the programs of all its variants.
/// </summary>
/// <remarks>
/// <para>
/// A declaration that is the same in every variant is written once for the whole pass. Constant buffers are merged
/// across variants, because each variant only records the members it uses; a buffer whose members cannot be merged
/// (the same name at two offsets, overlapping members, or two sizes) is declared in each variant instead, with that
/// variant's layout. Declarations that differ between variants, such as a texture that is a 2D array
/// only in stereo variants, are also written per variant, together with everything that depends on them.
/// </para>
/// <para>
/// Declarations are ordered by register, because the compiler assigns registers in declaration order. When that order
/// cannot give every program its original registers, because programs use different subsets in a different order, the
/// declarations of that register space get explicit <c>register()</c> bindings, where the register is the same in every
/// program and no other declaration claims it. The <c>$Globals</c> members are written as plain global variables.
/// </para>
/// </remarks>
internal sealed partial class HlslDeclarationBuilder
{
	private const string GlobalsName = "$Globals";
	private const string GlobalsKey = "cbuffer:$Globals";

	/// <summary>
	/// The groups below this one are bound by declaration order: constant buffers (1), textures and buffers (2) and samplers (3).
	/// Unordered access views always get explicit registers.
	/// </summary>
	private const int ExplicitGroupCount = 4;

	private readonly IReadOnlyList<IReadOnlyList<Stage>> variants;

	/// <summary>
	/// One converted program and its Unity parameters.
	/// </summary>
	/// <param name="Program">The converted program.</param>
	/// <param name="Parameters">The parameters it was named from.</param>
	public sealed record class Stage(UShaderProgram Program, ShaderParameters Parameters);

	/// <summary>
	/// One declaration.
	/// </summary>
	/// <param name="Key">What is declared, such as cbuffer:UnityPerMaterial.</param>
	/// <param name="Group">The output group: 0 struct types, 1 constant buffers, 2 textures and buffers, 3 samplers, 4 unordered access views.</param>
	/// <param name="Register">The register the first program that uses it bound it to, or -1.</param>
	/// <param name="Lines">The declaration text.</param>
	/// <param name="Dependencies">The keys of the declarations this one needs, such as its struct type.</param>
	/// <param name="Binding">The explicit register binding in the declaration, or null.</param>
	private sealed record class Item(string Key, int Group, int Register, IReadOnlyList<string> Lines, IReadOnlyList<string> Dependencies, int? Binding = null)
	{
		public string Text => string.Join('\n', Lines);
	}

	/// <summary>
	/// The declarations of one variant and the registers each of its programs bound them to.
	/// </summary>
	private sealed class VariantItems
	{
		public Dictionary<string, Item> Items { get; } = new(StringComparer.Ordinal);
		public List<Dictionary<string, int>> StageRegisters { get; } = [];
	}

	/// <summary>
	/// Creates a builder for the stages of each variant.
	/// </summary>
	public HlslDeclarationBuilder(IReadOnlyList<IReadOnlyList<Stage>> variants)
	{
		this.variants = variants;
		VariantDeclarations = new List<string>(variants.Count);
	}

	/// <summary>
	/// The declarations shared by every variant.
	/// </summary>
	public string GlobalDeclarations { get; private set; } = string.Empty;

	/// <summary>
	/// The declarations of each variant that are not shared, by variant index.
	/// </summary>
	public List<string> VariantDeclarations { get; }

	/// <summary>
	/// Builds the declarations, indented by <paramref name="indent"/> tabs.
	/// </summary>
	public void Build(int indent)
	{
		Dictionary<string, ConstantBufferLayout> mergedBuffers = new(StringComparer.Ordinal);
		Dictionary<string, ConstantBufferLayout> mergedStructs = new(StringComparer.Ordinal);
		foreach (IReadOnlyList<Stage> variant in variants)
		{
			foreach (Stage stage in variant)
			{
				AddLayouts(stage.Parameters, mergedBuffers, mergedStructs);
			}
		}

		List<VariantItems> variantItems = new(variants.Count);
		foreach (IReadOnlyList<Stage> variant in variants)
		{
			variantItems.Add(CollectItems(variant, mergedBuffers, mergedStructs));
		}
		ApplySharedLayouts(variantItems);
		ApplyLibrary(variantItems);

		Dictionary<string, Item> sharedItems = FindShared(variantItems);
		List<Item> shared = OrderShared(sharedItems, variantItems);
		List<List<Item>> own = [];
		foreach (VariantItems items in variantItems)
		{
			own.Add(items.Items.Values.Where(i => !sharedItems.ContainsKey(i.Key)).OrderBy(i => i.Group).ThenBy(i => i.Register).ThenBy(i => i.Key, StringComparer.Ordinal).ToList());
		}

		AddExplicitRegisters(shared, own, variantItems);
		GlobalDeclarations = GetIncludeDirective(indent) + Write(shared, indent);
		foreach (List<Item> items in own)
		{
			VariantDeclarations.Add(Write(items, indent));
		}
	}

	/// <summary>
	/// Finds the declarations that are the same in every variant that has them, and whose dependencies are shared too.
	/// </summary>
	private static Dictionary<string, Item> FindShared(List<VariantItems> variantItems)
	{
		Dictionary<string, Item> shared = new(StringComparer.Ordinal);
		foreach (string key in variantItems.SelectMany(v => v.Items.Keys).Distinct(StringComparer.Ordinal))
		{
			List<Item> versions = variantItems.Where(v => v.Items.ContainsKey(key)).Select(v => v.Items[key]).ToList();
			if (versions.All(i => string.Equals(i.Text, versions[0].Text, StringComparison.Ordinal)))
			{
				shared.Add(key, versions[0]);
			}
		}
		RemoveNameConflicts(shared, variantItems);
		bool changed = true;
		while (changed)
		{
			changed = false;
			foreach (Item item in shared.Values.ToList())
			{
				if (item.Dependencies.Any(d => !shared.ContainsKey(d)))
				{
					shared.Remove(item.Key);
					changed = true;
				}
			}
		}
		return shared;
	}

	/// <summary>
	/// Keeps a declaration that only some variants have out of the shared ones when a variant without it declares one of its
	/// names in another declaration, such as a stereo matrix that some variants read from a cbuffer and others as a global.
	/// </summary>
	/// <remarks>
	/// The names each variant declares are collected once, when a shared declaration first needs them, so the work grows
	/// with the number of declarations and not with their product: a pass can have thousands of variants.
	/// </remarks>
	private static void RemoveNameConflicts(Dictionary<string, Item> shared, List<VariantItems> variantItems)
	{
		HashSet<string>?[] variantNames = new HashSet<string>?[variantItems.Count];
		foreach (Item item in shared.Values.ToList())
		{
			HashSet<string> names = GetDeclaredNames(item);
			if (names.Count == 0)
			{
				continue;
			}
			for (int i = 0; i < variantItems.Count; i++)
			{
				VariantItems variant = variantItems[i];
				if (variant.Items.ContainsKey(item.Key))
				{
					continue;
				}
				HashSet<string> declared = variantNames[i] ??= GetDeclaredNames(variant);
				if (declared.Overlaps(names))
				{
					shared.Remove(item.Key);
					break;
				}
			}
		}
	}

	/// <summary>
	/// The variable names all declarations of a variant introduce at global scope.
	/// </summary>
	private static HashSet<string> GetDeclaredNames(VariantItems variant)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (Item item in variant.Items.Values)
		{
			names.UnionWith(GetDeclaredNames(item));
		}
		return names;
	}

	/// <summary>
	/// The variable names a declaration introduces at global scope; none for struct types, whose members are scoped.
	/// </summary>
	private static HashSet<string> GetDeclaredNames(Item item)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		if (item.Group == 0)
		{
			return names;
		}
		foreach (string line in item.Lines)
		{
			string text = line.Trim();
			if (!text.EndsWith(';') || text.StartsWith('}'))
			{
				continue;
			}
			text = text[..^1];
			int colon = text.IndexOf(':', StringComparison.Ordinal);
			if (colon >= 0)
			{
				text = text[..colon];
			}
			int bracket = text.IndexOf('[', StringComparison.Ordinal);
			if (bracket >= 0)
			{
				text = text[..bracket];
			}
			text = text.TrimEnd();
			int start = text.Length;
			while (start > 0 && (char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
			{
				start--;
			}
			if (start < text.Length)
			{
				names.Add(text[start..]);
			}
		}
		return names;
	}

	private static void AddLayouts(ShaderParameters parameters, Dictionary<string, ConstantBufferLayout> buffers, Dictionary<string, ConstantBufferLayout> structs)
	{
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			// A buffer whose size differs between variants is declared per variant. For $Globals this happens when a variant
			// declares more globals, and its layout is then that variant's own.
			GetOrAdd(buffers, buffer.Name).Add(buffer, true);
			foreach (StructParameter structParameter in buffer.Structs)
			{
				GetOrAdd(structs, ConstantBufferLayout.GetStructTypeName(structParameter)).Add(structParameter);
			}
		}
	}

	private static ConstantBufferLayout GetOrAdd(Dictionary<string, ConstantBufferLayout> layouts, string name)
	{
		if (!layouts.TryGetValue(name, out ConstantBufferLayout? layout))
		{
			layout = new ConstantBufferLayout();
			layouts.Add(name, layout);
		}
		return layout;
	}

	private static VariantItems CollectItems(IReadOnlyList<Stage> variant, Dictionary<string, ConstantBufferLayout> mergedBuffers, Dictionary<string, ConstantBufferLayout> mergedStructs)
	{
		Dictionary<string, ConstantBufferLayout> ownBuffers = new(StringComparer.Ordinal);
		Dictionary<string, ConstantBufferLayout> ownStructs = new(StringComparer.Ordinal);
		foreach (Stage stage in variant)
		{
			AddLayouts(stage.Parameters, ownBuffers, ownStructs);
		}

		VariantItems result = new();
		Dictionary<string, Item> items = result.Items;
		foreach (Stage stage in variant)
		{
			ShaderParameters parameters = stage.Parameters;
			UShaderProgram program = stage.Program;
			Dictionary<string, int> registers = new(StringComparer.Ordinal);
			result.StageRegisters.Add(registers);

			foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
			{
				ConstantBufferLayout layout = mergedBuffers[buffer.Name].HasConflict ? ownBuffers[buffer.Name] : mergedBuffers[buffer.Name];
				int register = parameters.ConstantBufferBindings.FirstOrDefault(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal))?.Index ?? -1;
				List<string> dependencies = [];
				foreach (StructParameter structParameter in buffer.Structs)
				{
					string typeName = ConstantBufferLayout.GetStructTypeName(structParameter);
					ConstantBufferLayout structLayout = mergedStructs[typeName].HasConflict ? ownStructs[typeName] : mergedStructs[typeName];
					List<string> lines = [$"struct {typeName}", "{"];
					lines.AddRange(structLayout.WriteMembers("_pad", true).Select(l => $"\t{l}"));
					lines.Add("};");
					AddItem(items, new Item($"struct:{typeName}", 0, -1, lines, []));
					dependencies.Add($"struct:{typeName}");
				}
				AddItem(items, new Item($"cbuffer:{buffer.Name}", 1, register, WriteBuffer(buffer.Name, layout), dependencies), registers);
			}

			foreach ((int register, int size) in program.ConstantBufferSizes)
			{
				if (parameters.FindConstantBufferByRegister(register) is not null)
				{
					continue;
				}
				// Unity has no name for this buffer, so the code reads it by register as cbN[index].
				string name = UsilOperand.GetTypeShortForm(UsilOperandType.ConstantBuffer) + register.ToString(CultureInfo.InvariantCulture);
				AddItem(items, new Item($"cbuffer:#{name}", 1, register,
				[
					$"cbuffer UnnamedBuffer{register.ToString(CultureInfo.InvariantCulture)} : register(b{register.ToString(CultureInfo.InvariantCulture)})",
					"{",
					$"\tfloat4 {name}[{Math.Max(size, 1).ToString(CultureInfo.InvariantCulture)}];",
					"};",
				], [], register), registers);
			}

			foreach (UsilResource resource in program.Resources.Values)
			{
				string name = ShaderResourceNames.GetResourceName(parameters, resource.Register);
				AddResource(items, registers, resource, name, 2, string.Empty);
			}
			Dictionary<int, string> samplerNames = ShaderResourceNames.GetSamplerNames(program, parameters);
			foreach ((int register, bool comparison) in program.Samplers)
			{
				string name = samplerNames[register];
				AddItem(items, new Item($"sampler:{name}", 3, register, [$"{(comparison ? "SamplerComparisonState" : "SamplerState")} {name};"], []), registers);
			}
			foreach (UsilResource uav in program.Uavs.Values)
			{
				string name = ShaderResourceNames.GetUavName(parameters, uav.Register);
				AddResource(items, registers, uav, name, 4, $" : register(u{uav.Register.ToString(CultureInfo.InvariantCulture)})");
			}
		}
		return result;
	}

	private static void AddResource(Dictionary<string, Item> items, Dictionary<string, int> registers, UsilResource resource, string name, int group, string binding)
	{
		if (resource.Type == UsilResourceType.StructuredBuffer)
		{
			string elementName = $"{name}_Element";
			int dwords = Math.Max(resource.Stride / 4, 1);
			string dwordType = resource.SignedElements ? "int" : "uint";
			AddItem(items, new Item($"struct:{elementName}", 0, -1, [$"struct {elementName}", "{", $"\t{dwordType} data[{dwords.ToString(CultureInfo.InvariantCulture)}];", "};"], []));
			AddItem(items, new Item($"resource:{name}", group, resource.Register, [$"{resource.GetHlslType()}<{elementName}> {name}{binding};"], [$"struct:{elementName}"]), registers);
		}
		else
		{
			AddItem(items, new Item($"resource:{name}", group, resource.Register, [$"{resource.GetHlslType()} {name}{binding};"], []), registers);
		}
	}

	private static void AddItem(Dictionary<string, Item> items, Item item, Dictionary<string, int>? registers = null)
	{
		// The first stage's declaration wins; the vertex and fragment programs of one variant come from the same source.
		items.TryAdd(item.Key, item);
		registers?.TryAdd(item.Key, item.Register);
	}

	private static List<string> WriteBuffer(string name, ConstantBufferLayout layout)
	{
		if (string.Equals(name, GlobalsName, StringComparison.Ordinal))
		{
			return layout.WriteMembers("_GlobalsPadding", true);
		}
		List<string> lines = [$"cbuffer {name}", "{"];
		lines.AddRange(layout.WriteMembers($"_{name}Padding", true).Select(l => $"\t{l}"));
		lines.Add("};");
		return lines;
	}

	/// <summary>
	/// Orders the shared declarations so that every program sees its resources in register order, as far as the programs agree.
	/// </summary>
	private static List<Item> OrderShared(Dictionary<string, Item> shared, List<VariantItems> variantItems)
	{
		List<Item> result = [];
		foreach (IGrouping<int, Item> group in shared.Values.GroupBy(i => i.Group).OrderBy(g => g.Key))
		{
			// Each program contributes the order of its own registers; a topological sort keeps all of them where possible.
			Dictionary<string, HashSet<string>> successors = new(StringComparer.Ordinal);
			Dictionary<string, int> predecessorCount = new(StringComparer.Ordinal);
			Dictionary<string, int> firstRegister = new(StringComparer.Ordinal);
			foreach (Item item in group)
			{
				successors[item.Key] = new HashSet<string>(StringComparer.Ordinal);
				predecessorCount[item.Key] = 0;
				firstRegister[item.Key] = int.MaxValue;
			}
			foreach (Dictionary<string, int> registers in variantItems.SelectMany(v => v.StageRegisters))
			{
				List<(string Key, int Register)> ordered = registers.Where(r => predecessorCount.ContainsKey(r.Key)).Select(r => (r.Key, r.Value)).OrderBy(r => r.Value).ToList();
				for (int i = 0; i < ordered.Count; i++)
				{
					firstRegister[ordered[i].Key] = Math.Min(firstRegister[ordered[i].Key], ordered[i].Register);
					if (i > 0 && ordered[i].Register != ordered[i - 1].Register && successors[ordered[i - 1].Key].Add(ordered[i].Key))
					{
						predecessorCount[ordered[i].Key]++;
					}
				}
			}
			List<string> ready = predecessorCount.Where(p => p.Value == 0).Select(p => p.Key).ToList();
			HashSet<string> emitted = new(StringComparer.Ordinal);
			while (emitted.Count < predecessorCount.Count)
			{
				if (ready.Count == 0)
				{
					// A cycle: the programs disagree on the order. Break it at the item with the lowest register.
					ready.Add(predecessorCount.Keys.Where(k => !emitted.Contains(k)).OrderBy(k => firstRegister[k]).ThenBy(k => k, StringComparer.Ordinal).First());
				}
				string next = ready.OrderBy(k => firstRegister[k]).ThenBy(k => k, StringComparer.Ordinal).First();
				ready.Remove(next);
				if (!emitted.Add(next))
				{
					continue;
				}
				result.Add(shared[next]);
				foreach (string successor in successors[next])
				{
					if (--predecessorCount[successor] == 0 && !emitted.Contains(successor))
					{
						ready.Add(successor);
					}
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Adds explicit register bindings to a register space when that reproduces the original registers of more programs than declaration order alone.
	/// </summary>
	/// <remarks>
	/// A declaration gets a binding only when every program that uses it has it in the same register and no other declaration
	/// claims that register. Shared declarations that programs bind to different registers move into the variants, where each
	/// can be bound. The compiler is simulated: bound declarations take their register, and the others take the lowest
	/// registers no declaration is bound to, in declaration order, $Globals first.
	/// </remarks>
	private void AddExplicitRegisters(List<Item> shared, List<List<Item>> own, List<VariantItems> variantItems)
	{
		Dictionary<string, int?> registerByKey = GetRegisters(variantItems.SelectMany(v => v.StageRegisters));
		for (int group = 1; group < ExplicitGroupCount; group++)
		{
			int orderMismatches = CountMismatches(shared, own, variantItems, group);
			if (orderMismatches == 0)
			{
				continue;
			}

			List<Item> boundShared = [.. shared];
			List<List<Item>> boundOwn = own.Select(o => new List<Item>(o)).ToList();
			for (int i = boundShared.Count - 1; i >= 0; i--)
			{
				Item item = boundShared[i];
				if (item.Group == group && !IsGlobals(item) && registerByKey.GetValueOrDefault(item.Key) is null && item.Dependencies.Count == 0)
				{
					boundShared.RemoveAt(i);
					for (int v = 0; v < boundOwn.Count; v++)
					{
						if (variantItems[v].Items.TryGetValue(item.Key, out Item? version))
						{
							boundOwn[v].Add(version);
						}
					}
				}
			}

			HashSet<int> sharedClaims = [];
			HashSet<int> sharedDuplicates = [];
			foreach (Item item in boundShared.Where(i => i.Group == group))
			{
				if (GetBindableRegister(item, registerByKey) is { } register && !sharedClaims.Add(register))
				{
					sharedDuplicates.Add(register);
				}
			}
			for (int i = 0; i < boundShared.Count; i++)
			{
				if (boundShared[i].Group == group && GetBindableRegister(boundShared[i], registerByKey) is { } register && !sharedDuplicates.Contains(register))
				{
					boundShared[i] = WithRegister(boundShared[i], register);
				}
			}
			for (int v = 0; v < boundOwn.Count; v++)
			{
				List<Item> items = boundOwn[v];
				items.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : a.Register.CompareTo(b.Register));
				Dictionary<string, int?> variantRegisters = GetRegisters(variantItems[v].StageRegisters);
				HashSet<int> claims = [.. sharedClaims];
				for (int i = 0; i < items.Count; i++)
				{
					if (items[i].Group == group && GetBindableRegister(items[i], variantRegisters) is { } register && claims.Add(register))
					{
						items[i] = WithRegister(items[i], register);
					}
				}
			}

			if (CountMismatches(boundShared, boundOwn, variantItems, group) < orderMismatches)
			{
				shared.Clear();
				shared.AddRange(boundShared);
				for (int v = 0; v < own.Count; v++)
				{
					own[v] = boundOwn[v];
				}
			}
		}
	}

	/// <summary>
	/// Counts the programs' declarations in a register space that the compiler would bind to another register than the original.
	/// </summary>
	private int CountMismatches(List<Item> shared, List<List<Item>> own, List<VariantItems> variantItems, int group)
	{
		int mismatches = 0;
		for (int v = 0; v < variantItems.Count; v++)
		{
			List<Item> declared = [.. shared.Where(i => i.Group == group), .. own[v].Where(i => i.Group == group)];
			// The declarations of an included library come first; the compiler binds them before the pass's own.
			declared.InsertRange(0, libraryItems.Where(i => i.Group == group && declared.All(d => d.Key != i.Key)));
			foreach (Dictionary<string, int> registers in variantItems[v].StageRegisters)
			{
				List<Item> used = declared.Where(i => registers.ContainsKey(i.Key)).OrderBy(i => IsGlobals(i) ? 0 : 1).ToList();
				// The compiler keeps explicitly bound registers free even when the program does not use that declaration.
				HashSet<int> bound = [.. declared.Where(i => i.Binding is not null).Select(i => i.Binding!.Value)];
				int next = 0;
				foreach (Item item in used)
				{
					int assigned;
					if (item.Binding is { } binding)
					{
						assigned = binding;
					}
					else
					{
						while (bound.Contains(next))
						{
							next++;
						}
						assigned = next++;
					}
					if (registers[item.Key] >= 0 && registers[item.Key] != assigned)
					{
						mismatches++;
					}
				}
			}
		}
		return mismatches;
	}

	private static bool IsGlobals(Item item)
	{
		return string.Equals(item.Key, GlobalsKey, StringComparison.Ordinal);
	}

	/// <summary>
	/// The register of each declaration over the given programs, or null when they bind it to different registers.
	/// </summary>
	private static Dictionary<string, int?> GetRegisters(IEnumerable<Dictionary<string, int>> programs)
	{
		Dictionary<string, int?> result = new(StringComparer.Ordinal);
		foreach (Dictionary<string, int> registers in programs)
		{
			foreach ((string key, int register) in registers)
			{
				result[key] = result.TryGetValue(key, out int? existing) && existing != register ? null : register;
			}
		}
		return result;
	}

	private static int? GetBindableRegister(Item item, Dictionary<string, int?> registers)
	{
		if (item.Binding is not null || IsGlobals(item))
		{
			return null;
		}
		return registers.GetValueOrDefault(item.Key) is { } register && register >= 0 ? register : null;
	}

	/// <summary>
	/// The item with an explicit register binding added to its declaration.
	/// </summary>
	private static Item WithRegister(Item item, int register)
	{
		if (item.Binding is not null)
		{
			return item;
		}
		char space = item.Group switch
		{
			1 => 'b',
			2 => 't',
			_ => 's',
		};
		string binding = $" : register({space}{register.ToString(CultureInfo.InvariantCulture)})";
		List<string> lines = [.. item.Lines];
		if (item.Group == 1)
		{
			lines[0] += binding;
		}
		else
		{
			lines[^1] = string.Concat(lines[^1].AsSpan(0, lines[^1].Length - 1), binding, ";");
		}
		return item with { Lines = lines, Binding = register };
	}

	private static string Write(List<Item> items, int indent)
	{
		StringBuilder builder = new();
		string tabs = new('\t', indent);
		foreach (Item item in items)
		{
			foreach (string line in item.Lines)
			{
				builder.Append(tabs).Append(line).Append('\n');
			}
		}
		return builder.ToString();
	}
}
