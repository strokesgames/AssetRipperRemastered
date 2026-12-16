using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Splits the declarations of the kernel branches of a compute shader into the ones written once, before the branches, and
/// the ones each branch writes itself.
/// </summary>
/// <remarks>
/// <para>
/// A declaration is shared when every branch that declares one of its names declares exactly this declaration, so writing it
/// once never clashes with a branch's own declaration: a loose uniform that another kernel has in a cbuffer, or two cbuffers
/// that declare a member of the same name, stay in their branches. Constants, thread group memory and helper functions are
/// never shared. A shared declaration that names a struct type which stays in the branches is not shared either, because it
/// would come before the type is declared.
/// </para>
/// <para>
/// Sharing also decides the <c>$Globals</c> layout: the compiler lays out every loose uniform the kernel can see, so loose
/// uniforms written once give every kernel the same layout, in the order of their first appearance, as one source file does.
/// </para>
/// </remarks>
internal static partial class ComputeTextDeclarationMerger
{
	/// <summary>
	/// Splits the declarations of <paramref name="branches"/>.
	/// </summary>
	/// <param name="branches">The declarations of each branch; within a branch each name is declared once.</param>
	/// <param name="perBranch">Receives the declarations each branch keeps, in output order.</param>
	/// <returns>The shared declarations, in output order.</returns>
	public static List<ComputeTextDeclaration> Merge(IReadOnlyList<IReadOnlyList<ComputeTextDeclaration>> branches, out List<List<ComputeTextDeclaration>> perBranch)
	{
		Dictionary<(ComputeTextDeclarationKind, string, string), ComputeTextDeclaration> distinct = [];
		List<(ComputeTextDeclarationKind, string, string)> firstSeen = [];
		Dictionary<(ComputeTextDeclarationKind, string, string), int> declarationBranches = [];
		Dictionary<string, int> identifierBranches = new(StringComparer.Ordinal);
		foreach (IReadOnlyList<ComputeTextDeclaration> branch in branches)
		{
			foreach (ComputeTextDeclaration declaration in branch)
			{
				(ComputeTextDeclarationKind, string, string) key = Key(declaration);
				if (distinct.TryAdd(key, declaration))
				{
					firstSeen.Add(key);
				}
				declarationBranches[key] = declarationBranches.GetValueOrDefault(key) + 1;
				foreach (string identifier in declaration.Identifiers)
				{
					identifierBranches[identifier] = identifierBranches.GetValueOrDefault(identifier) + 1;
				}
			}
		}

		HashSet<(ComputeTextDeclarationKind, string, string)> shared = [];
		foreach (((ComputeTextDeclarationKind, string, string) key, ComputeTextDeclaration declaration) in distinct)
		{
			int count = declarationBranches[key];
			if (declaration.CanBeShared && declaration.Identifiers.All(id => identifierBranches[id] == count))
			{
				shared.Add(key);
			}
		}

		bool changed = true;
		while (changed)
		{
			changed = false;
			HashSet<string> unsharedTypes = new(distinct.Where(p => p.Key.Item1 == ComputeTextDeclarationKind.StructType && !shared.Contains(p.Key)).Select(p => p.Value.Name), StringComparer.Ordinal);
			if (unsharedTypes.Count == 0)
			{
				break;
			}
			foreach ((ComputeTextDeclarationKind, string, string) key in shared.ToList())
			{
				if (Words().Matches(distinct[key].Text).Any(m => unsharedTypes.Contains(m.Value)))
				{
					shared.Remove(key);
					changed = true;
				}
			}
		}

		perBranch = [];
		foreach (IReadOnlyList<ComputeTextDeclaration> branch in branches)
		{
			perBranch.Add(Order(branch.Where(d => !shared.Contains(Key(d)))));
		}
		return Order(firstSeen.Where(shared.Contains).Select(k => distinct[k]));
	}

	private static (ComputeTextDeclarationKind, string, string) Key(ComputeTextDeclaration declaration)
	{
		return (declaration.Kind, declaration.Name, declaration.Text);
	}

	/// <summary>
	/// Orders declarations by kind, keeping the order of each kind.
	/// </summary>
	private static List<ComputeTextDeclaration> Order(IEnumerable<ComputeTextDeclaration> declarations)
	{
		return declarations.Select((d, i) => (d, i)).OrderBy(p => p.d.Kind).ThenBy(p => p.i).Select(p => p.d).ToList();
	}

	[GeneratedRegex(@"\b\w+\b")]
	private static partial Regex Words();
}
