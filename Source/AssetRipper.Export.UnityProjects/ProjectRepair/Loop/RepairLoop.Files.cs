using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

partial class RepairLoop
{
	/// <summary>
	/// Repairs the errors of one script with the repairs of one level.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <param name="places">The errors. If the script has to go back to an older copy, they are found again in it, so this list changes.</param>
	/// <param name="level">The level.</param>
	/// <param name="whyNotLess">Why nothing gentler is possible, or null to say it with what was tried.</param>
	/// <returns>Whether something changed.</returns>
	private bool RepairScript(string assembly, List<ErrorPlace> places, RepairLevel level, string? whyNotLess)
	{
		if (!places.Exists(place => repairs.Any(repair => MayTry(repair, level, place))))
		{
			return false;
		}

		OpenedScript script = places[0].Repair.Script;
		FileHistory history = GetHistory(script.RelativePath, assembly, script);
		FileHistory.SavedFile before = history.Save();
		Dictionary<string, string> texts = GetOtherFiles();
		List<ScriptChange>? made = TryRepairs(assembly, script, places, level, whyNotLess);
		while (made is null)
		{
			// One repair failed in the middle of its work. The file goes back, that repair is barred, and the others are made again.
			history.Restore(before);
			RestoreOtherFiles(texts);
			CompilerMessage[] messages = [.. places.Select(place => place.Repair.Message)];
			places.Clear();
			places.AddRange(messages.Select(message => ErrorPlace.Find(script, message, context)).OfType<ErrorPlace>());
			made = TryRepairs(assembly, script, places, level, whyNotLess);
		}
		if (made.Count > 0)
		{
			history.Update();
			if (history.Text != before.Text)
			{
				history.Keep(Rounds, before);
				Store(history);
			}
		}
		changes.Add(made);
		return made.Count > 0;
	}

	/// <returns>The changes, or null if one repair must not stay. Then it is barred, and the script can have any content.</returns>
	private List<ScriptChange>? TryRepairs(string assembly, OpenedScript script, List<ErrorPlace> places, RepairLevel level, string? whyNotLess)
	{
		List<ScriptChange> made = [];
		foreach (ErrorPlace place in places.OrderBy(place => place.Repair.Message.Line).ThenBy(place => place.Repair.Message.Column))
		{
			foreach (IScriptRepair repair in repairs.Where(repair => place.Exists && MayTry(repair, level, place)))
			{
				CompilerMessage message = place.Repair.Message;
				string usings = GetUsings(script.Tree);
				string? member = place.Members.LastOrDefault() is { } outermost ? MemberNames.Get(outermost) : place.Repair.Member?.Name;
				int[] around = [.. place.Methods];
				bool isAttribute = place.Repair.Node.AncestorsAndSelf.Any(node => node is AttributeSection);
				ILookup<string, EntityDeclaration>? declared = level is RepairLevel.Declaration ? GetDeclarations(script.Tree) : null;
				Dictionary<string, string> texts = GetOtherFiles();
				RepairChange? result;
				try
				{
					result = repair.TryRepair(place.Repair);
				}
				catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
				{
					Logger.Error(LogCategory.Export, $"{repair.Name} failed for {message.Code} in {script.RelativePath}({message.Line}).", exception);
					attempts.BarForError(repair.Name, place.Key, message, "it failed");
					return null;
				}
				if (result is null)
				{
					continue;
				}

				HashSet<int> methods = [.. result.Members.SelectMany(changed => MemberTokens.GetMethods(changed, assembly))];
				HashSet<string> names = new(StringComparer.Ordinal);
				if (GetUsings(script.Tree) != usings)
				{
					names.UnionWith(GetNewNames(script.Tree, usings));
				}
				if (declared is not null)
				{
					names.UnionWith(result.Members.OfType<IMember>().Select(changed => changed.Name));
					names.UnionWith(GetDeclarations(script.Tree).Where(declarations => declarations.Count() > declared[declarations.Key].Count()).Select(declarations => declarations.Key));
				}
				if (level < RepairLevel.Body || methods.Count == 0 && result.Members.Count == 0)
				{
					methods.UnionWith(around);
				}
				// Without an attribute, a method still does the same.
				IReadOnlySet<int> lost = level < RepairLevel.Body || isAttribute && level is RepairLevel.Part ? new HashSet<int>() : methods;
				string? reason = level < RepairLevel.Body ? null : whyNotLess ?? Explain(place, level);
				ScriptChange change = new(Rounds, assembly, StoreOtherFiles(texts, assembly) ?? script.RelativePath, place.Key, message, repair.Name, level, result.Effect, result.Description, member, methods, lost, names, reason);
				if (attempts.IsBarred(change))
				{
					attempts.BarForError(repair.Name, place.Key, message, "the same change was taken back before");
					return null;
				}
				made.Add(change);
				break;
			}
		}
		return made;
	}

	private bool MayTry(IScriptRepair repair, RepairLevel level, ErrorPlace place)
	{
		return repair.Level == level
			&& repair.Handles(place.Repair.Message.Code)
			&& !(level < RepairLevel.Body ? attempts.IsGentleBarred(place.Key) : waitingForPackages.Contains(place.Repair.Message))
			&& !attempts.IsBarred(repair.Name, place.Key, place.Repair.Message);
	}

	/// <summary>
	/// Says why nothing gentler is possible.
	/// </summary>
	private string Explain(ErrorPlace place, RepairLevel level)
	{
		string code = place.Repair.Message.Code;
		IReadOnlyDictionary<string, string> failures = attempts.GetFailures(place.Key);
		List<string> reasons = [.. failures.OrderBy(failure => failure.Key, StringComparer.Ordinal).Select(failure => $"{failure.Key}: {failure.Value}.")];
		string[] others = [.. repairs.Where(repair => repair.Level < level && repair.Handles(code) && !failures.ContainsKey(repair.Name)).Select(repair => repair.Name)];
		reasons.AddRange(others.Select(name => $"{name}: does not fit here."));
		return reasons.Count == 0 ? $"No other repair knows {code}." : string.Join(' ', reasons);
	}

	private FileHistory GetHistory(string path, string? assembly, OpenedScript? script)
	{
		if (!histories.TryGetValue(path, out FileHistory? history))
		{
			history = new FileHistory(path, assembly, script, script?.Text ?? (files.Exists(path) ? files.ReadText(path) : ""));
			histories.Add(path, history);
		}
		return history;
	}

	/// <summary>
	/// All declarations by their names. After a repair there can be more than before.
	/// </summary>
	private static ILookup<string, EntityDeclaration> GetDeclarations(SyntaxTree tree)
	{
		return tree.Descendants.OfType<EntityDeclaration>().ToLookup(declaration => declaration.Name, StringComparer.Ordinal);
	}

	private static string GetUsings(SyntaxTree tree)
	{
		return string.Join('\n', tree.Children.Where(child => child is UsingDeclaration or UsingAliasDeclaration));
	}

	/// <summary>
	/// The names of the aliases that were not there before. What a whole namespace adds is not known, so its last part stands for it.
	/// </summary>
	private static IEnumerable<string> GetNewNames(SyntaxTree tree, string usings)
	{
		foreach (AstNode child in tree.Children.Where(child => child is UsingDeclaration or UsingAliasDeclaration))
		{
			if (usings.Contains(child.ToString(), StringComparison.Ordinal))
			{
				continue;
			}
			if (child is UsingAliasDeclaration alias)
			{
				yield return alias.Alias;
			}
			else if (child is UsingDeclaration declaration)
			{
				yield return declaration.Namespace[(declaration.Namespace.LastIndexOf('.') + 1)..];
			}
		}
	}

	/// <summary>
	/// The new versions of all files that are no scripts: assembly definitions, <c>csc.rsp</c> and the manifest. Repairs write them directly.
	/// </summary>
	private Dictionary<string, string> GetOtherFiles()
	{
		return files.Changed.Where(path => !IsScript(path)).ToDictionary(path => path, files.ReadText, StringComparer.Ordinal);
	}

	/// <summary>
	/// Takes over the files that a repair wrote directly.
	/// </summary>
	/// <param name="before">The new versions before the repair.</param>
	/// <param name="assembly">The assembly that was repaired.</param>
	/// <returns>The file, or null if the repair changed the script.</returns>
	private string? StoreOtherFiles(Dictionary<string, string> before, string assembly)
	{
		string? target = null;
		foreach ((string path, string text) in GetOtherFiles().Where(file => before.GetValueOrDefault(file.Key) != file.Value))
		{
			string? definition = compiler.Project.Assemblies.FirstOrDefault(a => a.Name == assembly)?.DefinitionFile;
			bool isShared = definition is null || GetFolder(definition) != GetFolder(path);
			if (!histories.TryGetValue(path, out FileHistory? history))
			{
				history = new FileHistory(path, isShared ? null : assembly, null, before.GetValueOrDefault(path) ?? ReadFromProject(path));
				histories.Add(path, history);
			}
			history.Keep(Rounds, history.Save());
			history.Update(text);
			Assemblies.MarkProjectChanged(history.Assembly);
			target = path;
		}
		return target;
	}

	private void RestoreOtherFiles(Dictionary<string, string> texts)
	{
		foreach ((string path, string text) in GetOtherFiles())
		{
			string old = texts.GetValueOrDefault(path) ?? ReadFromProject(path);
			if (old != text)
			{
				histories.GetValueOrDefault(path)?.Update(old);
				sources.Store(path, old);
			}
		}
	}

	/// <returns>The content of a file in the project. It is empty if there is no such file.</returns>
	private string ReadFromProject(string path)
	{
		string projectPath = Path.Join(files.ProjectPath, path);
		return File.Exists(projectPath) ? File.ReadAllText(projectPath) : "";
	}

	private static string GetFolder(string path) => path[..(path.LastIndexOf('/') + 1)];
}
