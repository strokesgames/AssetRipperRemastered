using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Decides which declarations of the variant branches of a pass are written once, before the branches.
/// </summary>
/// <remarks>
/// Resource declarations (structs, cbuffers, loose uniforms, textures, samplers, buffers) that every branch writes the same
/// way are shared; helper functions and constants stay in their branches. A shared declaration must not clash with a
/// declaration another branch makes: a loose uniform that some branch has in a cbuffer, that cbuffer, and two cbuffers with
/// a member of the same name stay in the branches. Nor may it name a struct type that stays in the branches, since it is
/// written before the branches that declare that type.
/// </remarks>
internal static partial class MetalSharedDeclarations
{
	/// <summary>
	/// Splits the declarations of <paramref name="branches"/> into the shared ones, which are returned, and the rest.
	/// </summary>
	/// <param name="branches">The declarations of each branch.</param>
	/// <param name="remaining">One list per branch that receives the declarations the branch keeps.</param>
	public static List<MetalDeclaration> Split(IReadOnlyList<IReadOnlyList<MetalDeclaration>> branches, List<List<MetalDeclaration>> remaining)
	{
		List<MetalDeclaration> shared = [];
		Dictionary<(MetalDeclarationKind, string), List<MetalDeclaration>> byName = [];
		foreach (IReadOnlyList<MetalDeclaration> branch in branches)
		{
			foreach (MetalDeclaration declaration in branch)
			{
				if (!byName.TryGetValue((declaration.Kind, declaration.Name), out List<MetalDeclaration>? list))
				{
					list = [];
					byName.Add((declaration.Kind, declaration.Name), list);
				}
				list.Add(declaration);
			}
		}

		HashSet<(MetalDeclarationKind, string)> sharedKeys = [];
		foreach (((MetalDeclarationKind kind, string name), List<MetalDeclaration> list) in byName)
		{
			if (kind is MetalDeclarationKind.Constant or MetalDeclarationKind.Function)
			{
				continue;
			}
			if (list.All(d => d.SameAs(list[0])))
			{
				sharedKeys.Add((kind, name));
			}
		}

		// A cbuffer of instanced struct arrays is the same text in every branch even when a keyword adds a member to the
		// element struct, which then differs between branches and is declared in each of them.
		Dictionary<(MetalDeclarationKind, string), HashSet<string>> words = [];
		bool changed = true;
		while (changed)
		{
			changed = false;
			HashSet<string> unsharedStructs = byName.Keys.Where(k => k.Item1 == MetalDeclarationKind.Struct && !sharedKeys.Contains(k)).Select(k => k.Item2).ToHashSet(StringComparer.Ordinal);
			if (unsharedStructs.Count == 0)
			{
				break;
			}
			foreach ((MetalDeclarationKind, string) key in sharedKeys.ToList())
			{
				if (!words.TryGetValue(key, out HashSet<string>? used))
				{
					used = Words().Matches(byName[key][0].Text).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
					words.Add(key, used);
				}
				if (used.Overlaps(unsharedStructs))
				{
					sharedKeys.Remove(key);
					changed = true;
				}
			}
		}

		// The member names of every cbuffer, over all the forms the branches declare it in.
		Dictionary<string, HashSet<string>> members = new(StringComparer.Ordinal);
		foreach (((MetalDeclarationKind kind, string name), List<MetalDeclaration> list) in byName)
		{
			if (kind == MetalDeclarationKind.ConstantBuffer)
			{
				HashSet<string> names = new(StringComparer.Ordinal);
				foreach (MetalDeclaration buffer in list.DistinctBy(d => d.Text, StringComparer.Ordinal))
				{
					names.UnionWith(MetalVariantWriter.GetMemberNames(buffer));
				}
				members.Add(name, names);
			}
		}

		// A loose uniform cannot be shared when a branch declares a constant buffer member of the same name.
		HashSet<string> bufferMembers = members.Values.SelectMany(m => m).ToHashSet(StringComparer.Ordinal);
		sharedKeys.RemoveWhere(k => k.Item1 == MetalDeclarationKind.Global && bufferMembers.Contains(k.Item2));

		// Two constant buffers that declare the same member, such as unity_StereoEyeIndex in UnityPerFrame and in
		// UnityStereoEyeIndex, only meet in different branches, so neither can be declared for all of them. That holds whether
		// or not the other one is shared.
		Dictionary<string, HashSet<string>> owners = new(StringComparer.Ordinal);
		foreach ((string name, HashSet<string> names) in members)
		{
			foreach (string member in names)
			{
				if (!owners.TryGetValue(member, out HashSet<string>? buffers))
				{
					buffers = new(StringComparer.Ordinal);
					owners.Add(member, buffers);
				}
				buffers.Add(name);
			}
		}
		// The same holds for a cbuffer member that some branch declares as a loose uniform.
		HashSet<string> globals = byName.Keys.Where(k => k.Item1 == MetalDeclarationKind.Global).Select(k => k.Item2).ToHashSet(StringComparer.Ordinal);
		foreach ((string member, HashSet<string> buffers) in owners)
		{
			if (buffers.Count > 1 || globals.Contains(member))
			{
				foreach (string buffer in buffers)
				{
					sharedKeys.Remove((MetalDeclarationKind.ConstantBuffer, buffer));
				}
			}
		}

		for (int i = 0; i < branches.Count; i++)
		{
			foreach (MetalDeclaration declaration in branches[i])
			{
				if (sharedKeys.Contains((declaration.Kind, declaration.Name)))
				{
					if (!shared.Any(d => d.Kind == declaration.Kind && string.Equals(d.Name, declaration.Name, StringComparison.Ordinal)))
					{
						shared.Add(declaration);
					}
				}
				else
				{
					remaining[i].Add(declaration);
				}
			}
		}
		return shared.OrderBy(d => (int)d.Kind).ToList();
	}

	[GeneratedRegex(@"\b\w+\b")]
	private static partial Regex Words();
}
