using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Splits the resource declarations of a pass's variant branches into declarations shared at pass level and per-branch ones.
/// </summary>
/// <remarks>
/// A declaration is shared when every branch either declares it identically or declares none of its names, so writing it once
/// before the branches never clashes with a branch's own declaration. Constant buffers that use a struct type are only shared together
/// with that type. Shared declarations keep the SRP Batcher's requirement visible: UnityPerMaterial appears once when all variants agree.
/// </remarks>
internal static partial class GlesDeclarationMerger
{
	/// <summary>
	/// Merges the declarations of the branches.
	/// </summary>
	/// <param name="branches">The declarations of each branch; a failed branch has none.</param>
	/// <param name="perBranch">The declarations each branch still writes itself, in output order.</param>
	/// <returns>The shared declarations, in output order.</returns>
	public static List<HlslDeclaration> Merge(IReadOnlyList<IReadOnlyList<HlslDeclaration>> branches, out List<List<HlslDeclaration>> perBranch)
	{
		List<HlslDeclaration> shared = [];
		HashSet<string> sharedIdentifiers = new(StringComparer.Ordinal);
		foreach (HlslDeclaration candidate in branches.SelectMany(b => b))
		{
			if (shared.Any(s => s.IsSameAs(candidate)) || candidate.Identifiers.Any(sharedIdentifiers.Contains))
			{
				continue;
			}
			bool shareable = branches.All(branch => branch.Any(d => d.IsSameAs(candidate))
				|| !branch.Any(d => d.Identifiers.Any(id => candidate.Identifiers.Contains(id, StringComparer.Ordinal))));
			if (shareable)
			{
				shared.Add(candidate);
				sharedIdentifiers.UnionWith(candidate.Identifiers);
			}
		}

		// A shared declaration that names a struct type only some branches share would come before that type is declared.
		bool changed = true;
		while (changed)
		{
			changed = false;
			HashSet<string> unsharedTypes = new(branches.SelectMany(b => b).Where(d => d.Kind == HlslDeclarationKind.StructType && !shared.Any(s => s.IsSameAs(d))).Select(d => d.Name), StringComparer.Ordinal);
			foreach (HlslDeclaration declaration in shared.ToList())
			{
				if (Words().Matches(declaration.Text).Any(m => unsharedTypes.Contains(m.Value)))
				{
					shared.Remove(declaration);
					changed = true;
				}
			}
		}

		perBranch = [];
		foreach (IReadOnlyList<HlslDeclaration> branch in branches)
		{
			perBranch.Add(Order(branch.Where(d => !shared.Any(s => s.IsSameAs(d)))));
		}
		return Order(shared);
	}

	private static List<HlslDeclaration> Order(IEnumerable<HlslDeclaration> declarations)
	{
		return declarations.Select((d, i) => (d, i)).OrderBy(p => p.d.Kind).ThenBy(p => p.i).Select(p => p.d).ToList();
	}

	[GeneratedRegex(@"\b\w+\b")]
	private static partial Regex Words();
}
