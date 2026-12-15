namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Decides which declarations of the variant branches of a pass are written once, before the branches.
/// </summary>
/// <remarks>
/// Resource declarations (structs, cbuffers, loose uniforms, textures, samplers, buffers) that every branch writes the same
/// way are shared; helper functions and constants stay in their branches. A shared declaration must not clash with a
/// declaration another branch makes: a loose uniform that some branch has in a cbuffer, that cbuffer, and two cbuffers with
/// a member of the same name stay in the branches.
/// </remarks>
internal static class MetalSharedDeclarations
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

		// A loose uniform cannot be shared when a branch declares a constant buffer member of the same name.
		HashSet<string> bufferMembers = new(StringComparer.Ordinal);
		foreach (List<MetalDeclaration> list in byName.Where(p => p.Key.Item1 == MetalDeclarationKind.ConstantBuffer).Select(p => p.Value))
		{
			foreach (MetalDeclaration buffer in list)
			{
				bufferMembers.UnionWith(MetalVariantWriter.GetMemberNames(buffer));
			}
		}
		sharedKeys.RemoveWhere(k => k.Item1 == MetalDeclarationKind.Global && bufferMembers.Contains(k.Item2));

		// Two constant buffers that declare the same member, such as unity_StereoEyeIndex in UnityPerFrame and in
		// UnityStereoEyeIndex, only meet in different branches, so neither can be declared for all of them.
		Dictionary<string, List<string>> owners = new(StringComparer.Ordinal);
		foreach ((MetalDeclarationKind kind, string name) in sharedKeys.Where(k => k.Item1 == MetalDeclarationKind.ConstantBuffer))
		{
			foreach (string member in MetalVariantWriter.GetMemberNames(byName[(kind, name)][0]))
			{
				if (!owners.TryGetValue(member, out List<string>? buffers))
				{
					buffers = [];
					owners.Add(member, buffers);
				}
				buffers.Add(name);
			}
		}
		// The same holds for a cbuffer member that some branch declares as a loose uniform.
		HashSet<string> globals = byName.Keys.Where(k => k.Item1 == MetalDeclarationKind.Global).Select(k => k.Item2).ToHashSet(StringComparer.Ordinal);
		foreach ((string member, List<string> buffers) in owners)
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
}
