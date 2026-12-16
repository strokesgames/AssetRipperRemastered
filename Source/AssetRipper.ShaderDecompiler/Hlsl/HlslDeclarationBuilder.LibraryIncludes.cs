using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl.Libraries;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Including a Unity shader library instead of declaring what it declares.
/// </summary>
/// <remarks>
/// <para>
/// With <see cref="SetLibrary"/>, the pass includes the library when that gives every program exactly its original
/// declarations: each constant buffer of the library the pass uses has the library's layout (every member the programs
/// use at the library's offset with the library's type, and the library's size); each global the pass uses that the
/// library declares is at the library's offset in <c>$Globals</c>, and the pass's other globals come after the library's;
/// textures and samplers of the library have its types; the compiler gives every constant buffer, texture and sampler its
/// original register when the library's declarations come first; no name of the pass's own declarations or code is one
/// the library defines (a function, a type or a macro for any graphics API), and no name the pass still declares is one the
/// library declares; and no keyword of the pass is a name of the library (see <see cref="SetKeywords"/>). The original
/// programs show this when the original source included the same library first.
/// </para>
/// <para>
/// The pass then starts with the <c>#include</c> and declares only the rest. Otherwise, nothing changes.
/// </para>
/// </remarks>
internal sealed partial class HlslDeclarationBuilder
{
	private const string GlobalsPadding = "_GlobalsPadding";

	private ShaderLibrary? library;

	/// <summary>
	/// The declarations of the included library that the registers of the programs are checked with, first in each group.
	/// </summary>
	private readonly List<Item> libraryItems = [];

	/// <summary>
	/// The layout of each buffer merged over all variants, built once for the variants that <see cref="GetVariantLayout"/> asks for.
	/// </summary>
	private readonly Dictionary<string, ConstantBufferLayout> mergedLayouts = new(StringComparer.Ordinal);

	/// <summary>
	/// Lets the pass include <paramref name="value"/> instead of declaring what it declares, when the programs allow it.
	/// The code to check against the library's names is given by <see cref="SetSharedLayouts"/>.
	/// </summary>
	public void SetLibrary(ShaderLibrary? value)
	{
		library = value;
	}

	/// <summary>
	/// The library the declarations include, or null.
	/// </summary>
	public ShaderLibrary? IncludedLibrary { get; private set; }

	/// <summary>
	/// Why the library given to <see cref="SetLibrary"/> is not included, or null.
	/// </summary>
	public string? LibraryRejection { get; private set; }

	/// <summary>
	/// The <c>#include</c> line for the included library, or an empty string.
	/// </summary>
	private string GetIncludeDirective(int indent)
	{
		return IncludedLibrary is null ? string.Empty : $"{new string('\t', indent)}#include \"{IncludedLibrary.Include}\"\n";
	}

	/// <summary>
	/// Includes the library when the programs allow it, removing the declarations it makes.
	/// </summary>
	private void ApplyLibrary(List<VariantItems> variantItems)
	{
		if (library is null || variantItems.Count == 0)
		{
			return;
		}
		LibraryRejection = Plan(library, variantItems, out HashSet<string>? dropped, out List<IReadOnlyList<string>?>? globals);
		if (LibraryRejection is not null)
		{
			return;
		}
		for (int v = 0; v < variantItems.Count; v++)
		{
			Dictionary<string, Item> items = variantItems[v].Items;
			foreach (string key in dropped!)
			{
				items.Remove(key);
			}
			if (globals![v] is { } lines && items.TryGetValue(GlobalsKey, out Item? existing))
			{
				if (lines.Count == 0)
				{
					items.Remove(GlobalsKey);
				}
				else
				{
					items[GlobalsKey] = existing with { Lines = lines };
				}
			}
		}
		IncludedLibrary = library;
		libraryItems.Clear();
		libraryItems.Add(new Item(GlobalsKey, 1, -1, [], []));
		libraryItems.AddRange(library.Buffers.Select(b => new Item($"cbuffer:{b.Name}", 1, -1, [], [])));
		libraryItems.AddRange(library.Resources.Select(r => new Item(r.IsSampler ? $"sampler:{r.Name}" : $"resource:{r.Name}", r.IsSampler ? 3 : 2, -1, [], [])));
	}

	/// <summary>
	/// Decides whether the pass can include <paramref name="included"/>.
	/// </summary>
	/// <param name="included">The library.</param>
	/// <param name="variantItems">The declarations of each variant.</param>
	/// <param name="dropped">The keys of the declarations the library makes.</param>
	/// <param name="globals">The new <c>$Globals</c> lines of each variant, or null for a variant without globals.</param>
	/// <returns>Null when it can, otherwise the reason it cannot.</returns>
	private string? Plan(ShaderLibrary included, List<VariantItems> variantItems, out HashSet<string>? dropped, out List<IReadOnlyList<string>?>? globals)
	{
		dropped = null;
		globals = null;
		// Unity defines the keywords before the library is included, and a macro of the library with a keyword's name would
		// also change which variant the selection after the include picks.
		foreach (string keyword in passKeywords.Order(StringComparer.Ordinal))
		{
			if (included.Identifiers.Contains(keyword) || included.Names.Contains(keyword))
			{
				return $"The keyword {keyword} is a name the library defines.";
			}
		}
		dropped = new HashSet<string>(StringComparer.Ordinal);
		globals = [];
		HashSet<string> provided = new(StringComparer.Ordinal);
		HashSet<string> remainingNames = new(StringComparer.Ordinal);
		for (int v = 0; v < variantItems.Count; v++)
		{
			IReadOnlyList<string>? globalLines = null;
			foreach (Item item in variantItems[v].Items.Values)
			{
				string? reason = item.Group switch
				{
					0 => CheckOwnName(included, item.Key["struct:".Length..], remainingNames),
					1 when IsGlobals(item) => CheckGlobals(included, v, provided, remainingNames, out globalLines),
					1 => CheckBuffer(included, v, item, dropped, provided, remainingNames),
					_ => CheckResource(included, item, dropped, provided, remainingNames),
				};
				if (reason is not null)
				{
					dropped = null;
					globals = null;
					return reason;
				}
			}
			globals.Add(globalLines);
		}
		if (provided.Count == 0)
		{
			return "The pass uses nothing the library declares.";
		}

		HashSet<string> code = CollectIdentifiers(codeTexts);
		foreach (string name in code)
		{
			if (included.Identifiers.Contains(name) && !IsSemantic(name))
			{
				return $"{name} is a name the library defines.";
			}
			if (included.Names.Contains(name) && !provided.Contains(name))
			{
				return $"{name} is declared by the library but not used from it.";
			}
		}
		// The pass's own remaining declarations come after the include, so none of them may take a name of the library,
		// not even one the pass reads from the library elsewhere.
		foreach (string name in remainingNames.Order(StringComparer.Ordinal))
		{
			if (included.Identifiers.Contains(name) && !IsSemantic(name))
			{
				return $"{name} is a name the library defines.";
			}
			if (included.Names.Contains(name))
			{
				return $"{name} is declared by the pass and by the library.";
			}
		}
		return CheckRegisters(included, variantItems, dropped);
	}

	private static string? CheckOwnName(ShaderLibrary included, string name, HashSet<string> remainingNames)
	{
		remainingNames.Add(name);
		return included.Identifiers.Contains(name) || included.Names.Contains(name) ? $"{name} is a name the library defines." : null;
	}

	/// <summary>
	/// A constant buffer: the library's when it has the library's layout, otherwise one whose names the library does not take.
	/// </summary>
	private string? CheckBuffer(ShaderLibrary included, int variant, Item item, HashSet<string> dropped, HashSet<string> provided, HashSet<string> remainingNames)
	{
		string name = item.Key["cbuffer:".Length..];
		if (name.StartsWith('#'))
		{
			// A buffer Unity has no name for, read by register.
			return null;
		}
		ConstantBufferLayout layout = GetVariantLayout(variant, name);
		ShaderLibraryBuffer? buffer = included.Buffers.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.Ordinal));
		if (buffer is null)
		{
			remainingNames.Add(name);
			foreach (ConstantBufferLayout.Field field in layout.Fields)
			{
				remainingNames.Add(field.Name);
			}
			// The declaration can hold more than the programs record, such as the members of a shared layout that only other passes read.
			remainingNames.UnionWith(GetDeclaredNames(item));
			return included.Identifiers.Contains(name) ? $"The buffer name {name} is a name the library defines." : null;
		}
		if (layout.HasConflict || RoundUp(layout.Size) != RoundUp(buffer.Size))
		{
			return $"{name} has {layout.Size} bytes, the library's {buffer.Size}.";
		}
		foreach (ConstantBufferLayout.Field field in layout.Fields)
		{
			if (buffer.Find(field.Name) is not { } member || member.Offset != field.Offset || !SameType(member.Declaration, field.Declaration))
			{
				return $"{name}.{field.Name} is not declared the same way in the library.";
			}
			provided.Add(field.Name);
		}
		dropped.Add(item.Key);
		provided.Add(name);
		return null;
	}

	/// <summary>
	/// The globals: those of the library at its offsets, the others after the library's.
	/// </summary>
	private string? CheckGlobals(ShaderLibrary included, int variant, HashSet<string> provided, HashSet<string> remainingNames, out IReadOnlyList<string>? lines)
	{
		lines = null;
		ConstantBufferLayout layout = GetVariantLayout(variant, GlobalsName);
		if (layout.HasConflict)
		{
			return "The globals of the variants cannot be merged.";
		}
		HashSet<string> fromLibrary = new(StringComparer.Ordinal);
		foreach (ConstantBufferLayout.Field field in layout.Fields)
		{
			if (included.Globals.Find(field.Name) is { } member)
			{
				if (member.Offset != field.Offset || !SameType(member.Declaration, field.Declaration))
				{
					return $"The global {field.Name} is not declared the same way in the library.";
				}
				fromLibrary.Add(field.Name);
				provided.Add(field.Name);
			}
			else if (field.Offset < included.Globals.Size)
			{
				return $"The global {field.Name} is among the library's globals.";
			}
			else
			{
				remainingNames.Add(field.Name);
			}
		}
		if (RoundUp(layout.Size) < RoundUp(included.Globals.Size) && included.Globals.Size > 0)
		{
			return "The globals are smaller than the library's.";
		}
		lines = layout.Without(fromLibrary).WriteMembers(GlobalsPadding, true, included.Globals.Size);
		return null;
	}

	/// <summary>
	/// A texture, buffer, view or sampler: the library's when it has the library's type.
	/// </summary>
	private static string? CheckResource(ShaderLibrary included, Item item, HashSet<string> dropped, HashSet<string> provided, HashSet<string> remainingNames)
	{
		int colon = item.Key.IndexOf(':', StringComparison.Ordinal);
		string name = item.Key[(colon + 1)..];
		bool sampler = item.Group == 3;
		ShaderLibraryResource? resource = included.Resources.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal) && r.IsSampler == sampler);
		if (resource is null)
		{
			remainingNames.Add(name);
			return null;
		}
		string declaration = item.Lines[^1].Trim();
		int nameStart = declaration.IndexOf($" {name}", StringComparison.Ordinal);
		string type = nameStart < 0 ? string.Empty : NormalizeResourceType(declaration[..nameStart]);
		if (item.Group == 4 || !string.Equals(type, NormalizeResourceType(resource.Type), StringComparison.Ordinal) || declaration.Contains(": register(", StringComparison.Ordinal))
		{
			return $"{name} is not declared the same way in the library.";
		}
		dropped.Add(item.Key);
		provided.Add(name);
		return null;
	}

	/// <summary>
	/// Checks that the compiler gives every program its original registers when the library's declarations come before the pass's own.
	/// </summary>
	private static string? CheckRegisters(ShaderLibrary included, List<VariantItems> variantItems, HashSet<string> dropped)
	{
		List<string>[] libraryKeys =
		[
			[],
			[.. included.Buffers.Select(b => $"cbuffer:{b.Name}")],
			[.. included.Resources.Where(r => !r.IsSampler).Select(r => $"resource:{r.Name}")],
			[.. included.Resources.Where(r => r.IsSampler).Select(r => $"sampler:{r.Name}")],
		];
		foreach (VariantItems variant in variantItems)
		{
			foreach (Dictionary<string, int> registers in variant.StageRegisters)
			{
				for (int group = 1; group < ExplicitGroupCount; group++)
				{
					List<string> order = [];
					if (group == 1 && registers.ContainsKey(GlobalsKey))
					{
						order.Add(GlobalsKey);
					}
					order.AddRange(libraryKeys[group].Where(registers.ContainsKey));
					order.AddRange(variant.Items.Values
						.Where(i => i.Group == group && !IsGlobals(i) && !dropped.Contains(i.Key) && registers.ContainsKey(i.Key))
						.OrderBy(i => registers[i.Key])
						.Select(i => i.Key));
					for (int i = 0; i < order.Count; i++)
					{
						int original = registers[order[i]];
						if (original >= 0 && original != i)
						{
							return $"{order[i]} would move from register {original} to {i}.";
						}
					}
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The layout a variant declares a buffer with: the pass's merged layout, or the variant's own when the variants conflict.
	/// </summary>
	private ConstantBufferLayout GetVariantLayout(int variant, string name)
	{
		if (!mergedLayouts.TryGetValue(name, out ConstantBufferLayout? merged))
		{
			merged = new ConstantBufferLayout();
			foreach (Stage stage in variants.SelectMany(v => v))
			{
				if (stage.Parameters.FindConstantBuffer(name) is { } buffer)
				{
					merged.Add(buffer, true);
				}
			}
			mergedLayouts.Add(name, merged);
		}
		if (!merged.HasConflict)
		{
			return merged;
		}
		ConstantBufferLayout own = new();
		foreach (Stage stage in variants[variant])
		{
			if (stage.Parameters.FindConstantBuffer(name) is { } buffer)
			{
				own.Add(buffer, true);
			}
		}
		return own;
	}

	/// <summary>
	/// Whether two member declarations have the same layout.
	/// </summary>
	private static bool SameType(string library, string own)
	{
		ShaderMemberDeclaration? a = ShaderMemberDeclaration.TryParse(library);
		ShaderMemberDeclaration? b = ShaderMemberDeclaration.TryParse(own);
		return a is not null && b is not null && a with { Name = b.Name } == b;
	}

	private static string NormalizeResourceType(string type)
	{
		return type.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("<float4>", string.Empty, StringComparison.Ordinal);
	}

	/// <summary>
	/// Whether a name is a semantic, which a library macro maps to the platform's own semantic in the original as well.
	/// </summary>
	private static bool IsSemantic(string name)
	{
		return SemanticName().IsMatch(name);
	}

	private static int RoundUp(int value)
	{
		return (value + 15) & ~15;
	}

	[GeneratedRegex(@"^(SV_[A-Za-z]+[0-9]*|COLOR[0-9]*|VPOS|VFACE|WPOS|FOGC|POSITION[0-9]*|NORMAL[0-9]*|TANGENT[0-9]*|TEXCOORD[0-9]*|DEPTH[0-9]*)$")]
	private static partial Regex SemanticName();
}
