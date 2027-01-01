using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Gives another name to methods of one type that C# cannot tell apart, because only their results differ, or <c>ref</c> and <c>out</c>.
/// </summary>
/// <remarks>
/// C# has no such methods (CS0111, CS0663), only the conversions of an operator. An obfuscator makes them, because the runtime can tell
/// them apart, and renames these operators too.
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that may be changed, because the exported project gets them.</param>
public sealed class SameSignatureProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		SignatureComparer comparer = manager.RuntimeContext?.SignatureComparer ?? SignatureComparer.Default;
		ProjectTypes types = ProjectTypes.Find(manager, getAssemblies(gameData));
		List<List<MethodDefinition>> groups = [.. types.All.SelectMany(type => FindGroups(type, comparer))];
		if (groups.Count == 0)
		{
			return;
		}

		HashSet<string> methodNames = [.. groups.Select(group => group[0].Name!.Value)];
		KeptNames texts = KeptNames.Find(gameData, methodNames);
		groups.RemoveAll(group => texts.Contains(group[0].Name));
		MethodFamilies families = MethodFamilies.Find(types.All, methodNames, manager.RuntimeContext);

		MemberRenames renames = new();
		MemberNameSpace names = new(types, []);
		foreach (List<MethodDefinition> group in groups)
		{
			// One method keeps the name: one that has to, or else the one that most other methods depend on.
			foreach (MethodDefinition method in group.OrderBy(CanBeRenamed).ThenByDescending(m => families.GetFamily(m).Count).Skip(1))
			{
				if (!CanBeRenamed(method) || renames.Contains(method))
				{
					continue;
				}
				IReadOnlyList<MethodDefinition> family = families.GetFamily(method);
				string name = names.FindFreeName($"{method.Name}_{GetResultName(method)}", GetNames);
				names.Add(GetNames(name));
				foreach (MethodDefinition relative in family)
				{
					renames.Set(relative, name);
				}

				IEnumerable<(TypeDefinition Type, string Name)> GetNames(string candidate)
				{
					return family.Select(relative => (relative.DeclaringType!, candidate));
				}
			}
		}
		renames.Apply(manager);
		Logger.Info(LogCategory.Processing, $"{renames.Count} methods got another name, because C# could not tell them apart.");

		bool CanBeRenamed(MethodDefinition method)
		{
			return families.GetFamily(method).All(relative => types.Contains(relative.DeclaringType) && relative.Semantics is null && !AccessorNameProcessor.IsExplicit(relative));
		}
	}

	private static IEnumerable<List<MethodDefinition>> FindGroups(TypeDefinition type, SignatureComparer comparer)
	{
		foreach (IGrouping<(string, int, int), MethodDefinition> candidates in type.Methods
			.Where(IsOrdinary)
			.GroupBy(m => (m.Name!.Value, m.GenericParameters.Count, m.Signature!.ParameterTypes.Count)))
		{
			List<List<MethodDefinition>> groups = [];
			foreach (MethodDefinition method in candidates)
			{
				if (groups.Find(group => AreSameForLanguage(group[0], method, comparer)) is { } group)
				{
					group.Add(method);
				}
				else
				{
					groups.Add([method]);
				}
			}
			foreach (List<MethodDefinition> group in groups)
			{
				if (group.Count > 1)
				{
					yield return group;
				}
			}
		}
	}

	/// <summary>
	/// Whether the decompiler writes a method as one with its own name.
	/// </summary>
	private static bool IsOrdinary(MethodDefinition method)
	{
		return method is { Signature: not null, Semantics: null, IsConstructor: false, Name.Value: { } name }
			&& !name.StartsWith("op_", StringComparison.Ordinal)
			&& !name.Contains('.')
			&& !name.Contains('<');
	}

	private static bool AreSameForLanguage(MethodDefinition left, MethodDefinition right, SignatureComparer comparer)
	{
		return left.Signature!.ParameterTypes.Zip(right.Signature!.ParameterTypes).All(pair => comparer.Equals(RemoveModifiers(pair.First), RemoveModifiers(pair.Second)));
	}

	/// <summary>
	/// Removes the marks of <c>in</c> and <c>volatile</c>. The modifiers <c>ref</c>, <c>out</c> and <c>in</c> are all the same reference.
	/// </summary>
	private static TypeSignature RemoveModifiers(TypeSignature type)
	{
		TypeSignature result = type.StripModifiers();
		return result is ByReferenceTypeSignature { BaseType: CustomModifierTypeSignature modified } ? new ByReferenceTypeSignature(modified.StripModifiers()) : result;
	}

	/// <summary>
	/// The name of the result, without what a name cannot have in it.
	/// </summary>
	private static string GetResultName(MethodDefinition method)
	{
		string name = method.Signature!.ReturnType.Name ?? "";
		int index = name.IndexOf('`');
		return string.Concat((index < 0 ? name : name[..index]).Where(c => char.IsLetterOrDigit(c) || c == '_'));
	}
}
