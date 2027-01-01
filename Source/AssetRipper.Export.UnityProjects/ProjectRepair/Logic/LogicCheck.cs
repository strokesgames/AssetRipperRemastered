using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Compares every method of the compiled scripts with the one that the game had before the repair.
/// </summary>
/// <remarks>
/// <para>
/// The bodies from before the repair are the truth here. In an IL2CPP game each of them was proven against the machine code. What the
/// decompiler, a repair or the compiler makes of them comes later, so a mistake of any of them shows.
/// </para>
/// <para>
/// A method in a file that changed gets the large budget, because something at the top of the file can change the meaning of any line in it.
/// All others get the small one.
/// </para>
/// <para>
/// Nobody has to ask for all assemblies each time. The ones from earlier questions stay known as long as their files exist, because the
/// others refer to them.
/// </para>
/// </remarks>
/// <param name="classLibrary">The assemblies of the class library, with code.</param>
/// <param name="engineLibraries">The assemblies of the engine.</param>
/// <param name="projectLibraries">The libraries of the project.</param>
/// <param name="gameAssemblies">The folder with all assemblies of the game from before the repair.</param>
internal sealed class LogicCheck(IReadOnlyList<string> classLibrary, IReadOnlyList<string> engineLibraries, IReadOnlyList<string> projectLibraries, string gameAssemblies) : ILogicCheck
{
	/// <summary>
	/// The comparison follows expressions into their parts. The usual stack of a thread is not enough for long ones.
	/// </summary>
	private const int StackSize = 64 << 20;

	private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(250);

	private readonly Lazy<ManagedFolder> game = new(() => new ManagedFolder(gameAssemblies));
	private readonly KnownAnswers answers = new();
	private readonly Dictionary<string, LogicQuestion> known = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of methods that are compared at the same time.
	/// </summary>
	public int WorkerCount { get; set; } = int.Clamp(Environment.ProcessorCount / 2, 1, 8);

	/// <summary>
	/// Gets the name of each method right before it is compared, to find those that take long. Several threads call it.
	/// </summary>
	public Action<string>? Listener { get; set; }

	public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
	{
		if (assemblies.Count == 0)
		{
			return [];
		}
		control?.Checkpoint();
		ManagedFolder before = game.Value;
		foreach (LogicQuestion question in assemblies)
		{
			known[question.Assembly] = question;
		}
		LogicQuestion[] scripts = [.. known.Values.Where(k => File.Exists(k.Library))];
		answers.SetLibraries(scripts);
		CompiledWorld after = new(scripts.Select(a => a.Library), projectLibraries, classLibrary, engineLibraries, Directory.EnumerateFiles(gameAssemblies, "*.dll"));
		control?.Checkpoint();
		HashSet<string> names = scripts.Select(a => a.Assembly).ToHashSet(StringComparer.Ordinal);
		MemberPairs pairs = new GeneratedNames(before, after.Assemblies, names).Pairs;
		MemberMap map = new(after.Assemblies.Model, pairs);

		List<CheckedMethod> methods = [];
		List<MethodDefinition> withCode = [];
		HashSet<MethodDefinition> replaced = [];
		HashSet<MethodDefinition> found = [];
		foreach (LogicQuestion question in scripts)
		{
			control?.Checkpoint();
			bool isAsked = assemblies.Contains(question);
			ModuleDefinition module = before.Modules.FirstOrDefault(m => m.Assembly?.Name == question.Assembly)
				?? throw new FileNotFoundException($"{question.Assembly} is not among the assemblies of the game.");
			foreach (TypeDefinition type in module.TopLevelTypes)
			{
				MethodDefinition[] all = [.. GetMethods(type)];
				// The code of a lambda expression is in the file of the method around it, but in a type of its own.
				bool isTouched = all.Any(m => question.Touched.Contains(GetToken(m)));
				HashSet<MethodDefinition> stubs = FindStubs(all, question.Stubs, before.Model.Context);
				foreach (MethodDefinition method in all)
				{
					int token = GetToken(method);
					bool isReplaced = question.Replaced.Contains(token);
					if (isReplaced)
					{
						replaced.Add(method);
					}
					MethodDefinition? counterpart = Find(map, before.Model, method);
					if (counterpart is not null)
					{
						found.Add(counterpart);
						if (isReplaced || stubs.Contains(method))
						{
							after.SetUnknown(counterpart);
						}
						else if (question.Effects.TryGetValue(token, out RepairEffect effect) && method.CilMethodBody is { } body)
						{
							AnnouncedStart.TryRemove(effect, counterpart, body, after.Assemblies.Model.Context);
						}
					}
					if (method.CilMethodBody is not null && !isReplaced && isAsked)
					{
						methods.Add(new CheckedMethod(GetKey(method), method, counterpart, stubs.Contains(method), isTouched));
						if (!stubs.Contains(method))
						{
							withCode.Add(method);
						}
					}
				}
			}
		}

		List<MethodLogic> added = [];
		foreach (MethodDefinition method in scripts.SelectMany(a => after.Assemblies.Files[a.Library].GetAllTypes()).SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null && !found.Contains(m)))
		{
			string assembly = method.DeclaringModule!.Assembly!.Name!;
			if (assemblies.Any(a => a.Assembly == assembly))
			{
				added.Add(new MethodLogic(new MethodKey(assembly, 0), method.FullName, LogicResult.MadeByCompiler, "only the compiled scripts have it"));
			}
			if (SourceNames.GetGeneratedType(method.DeclaringType) is null && !method.Name!.Value.StartsWith('<'))
			{
				after.SetUnknown(method);
			}
		}
		GeneratedUse use = new(withCode, before.Model.Context);
		MethodLogic[] results = Compare(() => new MethodComparison(before, after, pairs, use, answers), methods, control);
		DeclarationComparison declarations = new(before.Model, after.Assemblies.Model, names, replaced.Contains, pairs);
		foreach (LogicQuestion question in assemblies)
		{
			control?.Checkpoint();
			declarations.Compare(before.Modules.First(m => m.Assembly?.Name == question.Assembly));
		}
		return [.. AddWrongCalls(results, declarations), .. added];
	}

	/// <summary>
	/// A body can be the same although no call reaches it any more, or another one than before, for example because a repair wrote <c>new</c> in
	/// place of <c>override</c>. The answer then belongs to the method that such a call reached before. If that is none of the scripts, a new
	/// method got the call.
	/// </summary>
	private static List<MethodLogic> AddWrongCalls(MethodLogic[] results, DeclarationComparison declarations)
	{
		List<MethodLogic> all = [.. results];
		Dictionary<MethodKey, int> positions = [];
		for (int i = 0; i < results.Length; i++)
		{
			positions.Add(results[i].Key, i);
		}
		foreach ((MethodDefinition expected, MethodDefinition? actual, string text) in declarations.WrongCalls)
		{
			if (positions.TryGetValue(GetKey(expected), out int position))
			{
				if (all[position].Result is not (LogicResult.Missing or LogicResult.Different))
				{
					all[position] = all[position] with { Result = LogicResult.Different, Detail = text };
				}
			}
			else
			{
				MethodDefinition owner = actual ?? expected;
				all.Add(new MethodLogic(new MethodKey(owner.DeclaringModule!.Assembly!.Name!, 0), owner.FullName, LogicResult.Different, text));
			}
		}
		return all;
	}

	private static MethodKey GetKey(MethodDefinition method)
	{
		return new MethodKey(method.DeclaringModule!.Assembly!.Name!, GetToken(method));
	}

	private MethodLogic[] Compare(Func<MethodComparison> createComparison, List<CheckedMethod> methods, ExportControl? control)
	{
		MethodLogic[] results = new MethodLogic[methods.Count];
		ConcurrentQueue<ExceptionDispatchInfo> failures = [];
		int next = -1;
		int done = 0;
		Thread[] threads = [.. Enumerable.Range(0, int.Clamp(WorkerCount, 1, int.Max(methods.Count, 1))).Select(_ => new Thread(Work, StackSize))];
		foreach (Thread thread in threads)
		{
			thread.IsBackground = true;
			thread.Start();
		}
		foreach (Thread thread in threads)
		{
			while (!thread.Join(ReportInterval))
			{
				control?.ReportProgress(Volatile.Read(ref done), methods.Count);
			}
		}
		if (failures.TryDequeue(out ExceptionDispatchInfo? failure))
		{
			failure.Throw();
		}
		control?.ReportProgress(done, methods.Count);
		return results;

		void Work()
		{
			try
			{
				// A comparison can only be used by one thread at a time.
				MethodComparison comparison = createComparison.Invoke();
				int index;
				while (failures.IsEmpty && (index = Interlocked.Increment(ref next)) < methods.Count)
				{
					control?.Checkpoint();
					Listener?.Invoke(methods[index].Method.FullName);
					results[index] = comparison.Compare(methods[index]);
					Interlocked.Increment(ref done);
				}
			}
			catch (Exception exception)
			{
				failures.Enqueue(ExceptionDispatchInfo.Capture(exception));
			}
		}
	}

	private static MethodDefinition? Find(MemberMap map, ManagedModel model, MethodDefinition method)
	{
		try
		{
			return map.Find(model.GetManagedMethod(method))?.Definition;
		}
		catch (StubException)
		{
			// The signature has something that the model does not know, such as a function pointer.
			return null;
		}
	}

	/// <summary>
	/// The methods without code. An iterator or async method whose code nobody could recover is one of them with everything that belongs to it,
	/// because the decompiler does not show what is left of its class.
	/// </summary>
	private static HashSet<MethodDefinition> FindStubs(MethodDefinition[] methods, IReadOnlySet<int> tokens, RuntimeContext context)
	{
		// The stub of a method that returns a reference to a variable throws null, which no source does.
		HashSet<MethodDefinition> result = [.. methods.Where(m => tokens.Contains(GetToken(m)) || m.CilMethodBody?.Instructions is [{ OpCode.Code: CilCode.Ldnull }, { OpCode.Code: CilCode.Throw }])];
		HashSet<TypeDefinition> machines = [.. result.Where(m => m.Name == "MoveNext" && SourceNames.IsStateMachine(m.DeclaringType!)).Select(m => m.DeclaringType!)];
		if (machines.Count > 0)
		{
			HashSet<string> names = machines.Select(m => m.Name!.Value).ToHashSet(StringComparer.Ordinal);
			foreach (MethodDefinition method in methods)
			{
				if (machines.Contains(method.DeclaringType!) || method.CilMethodBody is { } body && body.Instructions.Any(i => i.Operand is IMethodDescriptor { DeclaringType: { } type } operand
					&& names.Contains(GetSimpleName(type)) && operand.TryResolve(context, out MethodDefinition? definition) && machines.Contains(definition.DeclaringType!)))
				{
					result.Add(method);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// The name of a type without its generic arguments.
	/// </summary>
	private static string GetSimpleName(ITypeDescriptor type)
	{
		return (type is TypeSpecification { Signature: { } signature } ? signature.GetUnderlyingTypeDefOrRef()?.Name?.Value : type.Name) ?? "";
	}

	private static IEnumerable<MethodDefinition> GetMethods(TypeDefinition type)
	{
		return type.Methods.Concat(type.NestedTypes.SelectMany(GetMethods));
	}

	private static int GetToken(MethodDefinition method)
	{
		return method.MetadataToken.ToInt32();
	}
}
