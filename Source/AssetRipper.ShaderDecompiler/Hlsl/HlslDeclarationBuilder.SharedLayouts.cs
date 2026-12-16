using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.ShaderLab;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The constant buffers that <see cref="HlslDeclarationBuilder"/> declares with the layout of the whole sub-shader.
/// </summary>
/// <remarks>
/// <para>
/// With <see cref="SetSharedLayouts"/>, a buffer of <see cref="SubShaderBufferLayouts"/> is declared with every member that any
/// pass of the sub-shader uses, not only the members of this pass, so the declaration is the same text in every pass and
/// variant. This is what the SRP Batcher needs from <c>UnityPerMaterial</c>. The extra members are never read by this pass's
/// code, so the compiled programs do not change: the compiler drops unread members and keeps the offsets and the size.
/// </para>
/// <para>
/// A shared layout is used only when it contains the layout of every program of the pass (each member at the same offset
/// with the same type, and the same size). An extra member keeps its padding instead when its name is declared by another
/// declaration of the pass, appears in the pass's code or is a keyword of the pass, where a second declaration of the name
/// could clash. A variant whose programs do not use the buffer gets the declaration only when none of its own declarations
/// has a name of the buffer.
/// </para>
/// </remarks>
internal sealed partial class HlslDeclarationBuilder
{
	private IReadOnlyDictionary<string, ConstantBufferLayout>? sharedLayouts;
	private IReadOnlyList<string> codeTexts = [];
	private HashSet<string> passKeywords = new(StringComparer.Ordinal);

	/// <summary>
	/// Declares the buffers of <paramref name="layouts"/> with their sub-shader layouts.
	/// </summary>
	/// <param name="layouts">The merged layouts of the sub-shader, or null to declare every buffer with the pass's own layout.</param>
	/// <param name="code">The code written after the declarations, whose identifiers extra members must not take.</param>
	public void SetSharedLayouts(SubShaderBufferLayouts? layouts, IReadOnlyList<string> code)
	{
		sharedLayouts = layouts?.Layouts;
		codeTexts = code;
	}

	/// <summary>
	/// Sets the keywords of the pass's variants.
	/// </summary>
	/// <remarks>
	/// Unity defines every keyword of a variant as a macro when it compiles the pass, so a name the builder adds (an extra
	/// member of a shared layout, or a name of an included library) must not be one of them: the macro would replace it.
	/// </remarks>
	public void SetKeywords(IEnumerable<string> keywords)
	{
		passKeywords = new HashSet<string>(keywords, StringComparer.Ordinal);
	}

	/// <summary>
	/// The names of the members declared only because another pass of the sub-shader uses them, by buffer name.
	/// </summary>
	public Dictionary<string, List<string>> SharedLayoutExtraMembers { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Replaces the declarations of the buffers that have a shared layout, see <see cref="SetSharedLayouts"/>.
	/// </summary>
	private void ApplySharedLayouts(List<VariantItems> variantItems)
	{
		if (sharedLayouts is null || sharedLayouts.Count == 0 || variantItems.Count == 0)
		{
			return;
		}
		HashSet<string>? codeIdentifiers = null;
		foreach ((string name, ConstantBufferLayout shared) in sharedLayouts.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			string key = $"cbuffer:{name}";
			bool declared = variantItems.Any(v => v.Items.ContainsKey(key));
			if (!declared && !SubShaderBufferLayouts.IsDeclaredInEveryPass(name))
			{
				continue;
			}
			if (!TryGetUsedMembers(name, shared, out HashSet<string>? used))
			{
				continue;
			}

			HashSet<string> otherNames = new(StringComparer.Ordinal);
			// The names of each variant that does not declare the buffer, which decide whether it can get the declaration.
			HashSet<string>?[] lackingNames = new HashSet<string>?[variantItems.Count];
			for (int v = 0; v < variantItems.Count; v++)
			{
				HashSet<string> names = GetTakenNames(variantItems[v], key);
				otherNames.UnionWith(names);
				if (!variantItems[v].Items.ContainsKey(key))
				{
					lackingNames[v] = names;
				}
			}

			HashSet<string> dropped = new(StringComparer.Ordinal);
			List<string> extra = [];
			foreach (ConstantBufferLayout.Field field in shared.Fields)
			{
				if (used.Contains(field.Name))
				{
					continue;
				}
				codeIdentifiers ??= CollectIdentifiers(codeTexts);
				if (otherNames.Contains(field.Name) || codeIdentifiers.Contains(field.Name) || passKeywords.Contains(field.Name))
				{
					dropped.Add(field.Name);
				}
				else
				{
					extra.Add(field.Name);
				}
			}
			ConstantBufferLayout layout = dropped.Count == 0 ? shared : shared.Without(dropped);
			IReadOnlyList<string> lines = WriteBuffer(name, layout);
			Item added = new(key, 1, -1, lines, []);
			HashSet<string> bufferNames = GetDeclaredNames(added);
			for (int v = 0; v < variantItems.Count; v++)
			{
				Dictionary<string, Item> items = variantItems[v].Items;
				if (items.TryGetValue(key, out Item? existing))
				{
					items[key] = existing with { Lines = lines };
				}
				else if (!lackingNames[v]!.Overlaps(bufferNames))
				{
					// The programs of this variant do not use the buffer, so it binds no register and changes no program.
					// A variant that declares one of its names elsewhere, such as a member the other variants read from the
					// buffer and this one reads as a global, goes without it, as it did without the shared layout.
					items.Add(key, added);
				}
			}
			SharedLayoutExtraMembers[name] = extra;
		}
	}

	/// <summary>
	/// The names the declarations of a variant other than <paramref name="excludedKey"/> take at global scope: its variables
	/// and its struct types.
	/// </summary>
	private static HashSet<string> GetTakenNames(VariantItems variant, string excludedKey)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (Item item in variant.Items.Values)
		{
			if (string.Equals(item.Key, excludedKey, StringComparison.Ordinal))
			{
				continue;
			}
			names.UnionWith(GetDeclaredNames(item));
			if (item.Group == 0 && item.Key.StartsWith("struct:", StringComparison.Ordinal))
			{
				names.Add(item.Key["struct:".Length..]);
			}
		}
		return names;
	}

	/// <summary>
	/// Collects the members of buffer <paramref name="name"/> that the programs of the pass use, and checks that
	/// <paramref name="shared"/> holds each of them at its offset with its type, and has the same size.
	/// </summary>
	/// <returns>False when a program's layout of the buffer does not fit the shared layout.</returns>
	private bool TryGetUsedMembers(string name, ConstantBufferLayout shared, [NotNullWhen(true)] out HashSet<string>? used)
	{
		used = new HashSet<string>(StringComparer.Ordinal);
		string sharedKey = shared.GetKey();
		foreach (Stage stage in variants.SelectMany(v => v))
		{
			foreach (ConstantBuffer buffer in stage.Parameters.ConstantBuffers)
			{
				if (!string.Equals(buffer.Name, name, StringComparison.Ordinal))
				{
					continue;
				}
				if (buffer.Structs.Count > 0)
				{
					used = null;
					return false;
				}
				ConstantBufferLayout check = new();
				check.Add(shared);
				check.Add(buffer, true);
				if (check.HasConflict || !string.Equals(check.GetKey(), sharedKey, StringComparison.Ordinal))
				{
					used = null;
					return false;
				}
				foreach (ConstantBufferParameter parameter in buffer.Parameters)
				{
					used.Add(parameter.Name);
				}
			}
		}
		return true;
	}

	/// <summary>
	/// The identifiers of the given code.
	/// </summary>
	private static HashSet<string> CollectIdentifiers(IReadOnlyList<string> texts)
	{
		HashSet<string> identifiers = new(StringComparer.Ordinal);
		HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = identifiers.GetAlternateLookup<ReadOnlySpan<char>>();
		foreach (string text in texts)
		{
			foreach (ValueMatch match in Identifier().EnumerateMatches(text))
			{
				lookup.Add(text.AsSpan(match.Index, match.Length));
			}
		}
		return identifiers;
	}

	[GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*")]
	private static partial Regex Identifier();
}
