using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Splits the resource declarations of a pass's variant branches into declarations shared at pass level and per-branch ones.
/// </summary>
/// <remarks>
/// A declaration is shared when every branch either declares it identically or declares none of its names, so writing it once
/// before the branches never clashes with a branch's own declaration. Constant buffers that use a struct type are only shared together
/// with that type. Shared declarations keep the SRP Batcher's requirement visible: UnityPerMaterial appears once when all variants agree.
/// The work is linear in the number of declarations, since passes such as the Standard shader's have thousands of branches.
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
		// For every declaration and every name: the branches that have it. Within a branch each name is declared once.
		Dictionary<(HlslDeclarationKind, string, string), HlslDeclaration> distinct = [];
		Dictionary<(HlslDeclarationKind, string, string), int> declarationBranches = [];
		Dictionary<string, int> identifierBranches = new(StringComparer.Ordinal);
		foreach (IReadOnlyList<HlslDeclaration> branch in branches)
		{
			foreach (HlslDeclaration declaration in branch)
			{
				(HlslDeclarationKind, string, string) key = Key(declaration);
				distinct.TryAdd(key, declaration);
				declarationBranches[key] = declarationBranches.GetValueOrDefault(key) + 1;
				foreach (string identifier in declaration.Identifiers)
				{
					identifierBranches[identifier] = identifierBranches.GetValueOrDefault(identifier) + 1;
				}
			}
		}

		// Shared when every branch that declares one of its names declares exactly this declaration.
		HashSet<(HlslDeclarationKind, string, string)> shared = [];
		foreach (((HlslDeclarationKind, string, string) key, HlslDeclaration declaration) in distinct)
		{
			int count = declarationBranches[key];
			if (declaration.Identifiers.All(id => identifierBranches[id] == count))
			{
				shared.Add(key);
			}
		}

		// A shared declaration that names a struct type only some branches share would come before that type is declared.
		bool changed = true;
		while (changed)
		{
			changed = false;
			HashSet<string> unsharedTypes = new(distinct.Where(p => p.Key.Item1 == HlslDeclarationKind.StructType && !shared.Contains(p.Key)).Select(p => p.Value.Name), StringComparer.Ordinal);
			if (unsharedTypes.Count == 0)
			{
				break;
			}
			foreach ((HlslDeclarationKind, string, string) key in shared.ToList())
			{
				if (Words().Matches(distinct[key].Text).Any(m => unsharedTypes.Contains(m.Value)))
				{
					shared.Remove(key);
					changed = true;
				}
			}
		}

		perBranch = [];
		foreach (IReadOnlyList<HlslDeclaration> branch in branches)
		{
			perBranch.Add(Order(branch.Where(d => !shared.Contains(Key(d)))));
		}
		return Order(distinct.Where(p => shared.Contains(p.Key)).Select(p => p.Value));
	}

	private static (HlslDeclarationKind, string, string) Key(HlslDeclaration declaration)
	{
		return (declaration.Kind, declaration.Name, declaration.Text);
	}

	private static List<HlslDeclaration> Order(IEnumerable<HlslDeclaration> declarations)
	{
		return declarations.Select((d, i) => (d, i)).OrderBy(p => p.d.Kind).ThenBy(p => p.i).Select(p => p.d).ToList();
	}

	[GeneratedRegex(@"\b\w+\b")]
	private static partial Regex Words();
}
