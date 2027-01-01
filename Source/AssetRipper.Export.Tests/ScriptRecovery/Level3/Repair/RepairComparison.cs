using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Compares the compiled scripts of a repaired export with the bodies that were recovered before the repair, method by method.
/// </summary>
/// <remarks>
/// The bodies before the repair are the truth here, because each of them was proven against the machine code of the game. What a processor
/// of the export, the decompiler, a repair or the compiler makes of them is all behind that point, so a mistake of any of them shows.
/// </remarks>
internal sealed class RepairComparison
{
	private readonly RecoveredMethods methods;
	private readonly List<(TimeSpan Time, string Method)> slowest = [];
	private readonly RepairList repairs;
	private readonly ComparisonCache? cache;
	private readonly ConcurrentBag<BuildComparison> comparisons = [];
	private readonly Dictionary<MethodDefinition, MethodResult> results = [];
	private readonly HashSet<MethodDefinition> stubs = [];
	private readonly Lock sync = new();
	private Callers? callers;

	/// <summary>
	/// The assemblies from before the repair, with the names of the export.
	/// </summary>
	public ManagedFolder Recovered { get; }

	/// <summary>
	/// The compiled scripts and everything that they need.
	/// </summary>
	public ManagedFolder Compiled { get; }

	/// <summary>
	/// The names that the export has changed.
	/// </summary>
	public ExportedNames Names { get; }

	/// <summary>
	/// The names of the members that a compiler made.
	/// </summary>
	public GeneratedNames GeneratedNames { get; }

	/// <summary>
	/// The methods that nothing has decided yet, with their compiled bodies.
	/// </summary>
	public Dictionary<MethodDefinition, (CilMethodBody Compiled, BodyComparison Result)> Open { get; } = [];

	/// <summary>
	/// The methods that took the longest time.
	/// </summary>
	public IEnumerable<(TimeSpan Time, string Method)> Slowest => slowest.OrderByDescending(s => s.Time);

	/// <summary>
	/// What is known so far.
	/// </summary>
	public IReadOnlyCollection<MethodResult> Results => results.Values;

	/// <param name="recovered">The assemblies from before the repair.</param>
	/// <param name="exported">The same assemblies as the export has them, with its names.</param>
	/// <param name="compiled">The compiled scripts next to everything that they need, the class library included.</param>
	/// <param name="methods">Which methods had a recovered body.</param>
	/// <param name="repairs">What the repair says that it has emptied or removed.</param>
	/// <param name="scripts">The names of the assemblies with scripts.</param>
	/// <param name="cache">Remembers results for the next run, or null.</param>
	public RepairComparison(ManagedFolder recovered, ManagedFolder exported, ManagedFolder compiled, RecoveredMethods methods, RepairList repairs, IReadOnlySet<string> scripts, ComparisonCache? cache = null)
	{
		this.methods = methods;
		this.repairs = repairs;
		this.cache = cache;
		Recovered = recovered;
		Compiled = compiled;
		Names = new ExportedNames(recovered.Modules, exported.Modules);
		GeneratedNames = new GeneratedNames(recovered, compiled, scripts);
		// The runs put recovered bodies into the compiled assemblies, where only names tell what a body means.
		MemberNames generated = new();
		foreach ((IMetadataMember member, IMetadataMember? counterpart) in GeneratedNames.Pairs.All)
		{
			generated.SetCounterpart(member, counterpart);
		}
		generated.Apply(recovered.Modules);

		MemberMap map = new(compiled.Model, GeneratedNames.Pairs);
		foreach (MethodDefinition method in recovered.Modules.Where(m => scripts.Contains(m.Assembly!.Name!)).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null && !IsRecovered(m)))
		{
			try
			{
				if (map.Find(recovered.Model.GetManagedMethod(method)) is { } stub)
				{
					stubs.Add(stub.Definition);
				}
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, such as a function pointer.
			}
		}
	}

	/// <summary>
	/// Compares all methods of an assembly without running them.
	/// </summary>
	/// <param name="module">The assembly.</param>
	/// <param name="workers">The number of threads.</param>
	/// <param name="filter">A part of the names of the methods to compare, or null for all.</param>
	public void Compare(ModuleDefinition module, int workers, string? filter = null)
	{
		ParallelOptions options = new();
		options.MaxDegreeOfParallelism = workers;
		MethodDefinition[] all = [.. module.GetAllTypes().SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null && (filter is null || GetName(m).Contains(filter, StringComparison.Ordinal)))];
		// A comparison can only be used by one thread at a time.
		Parallel.ForEach(all, options, () => comparisons.TryTake(out BuildComparison? free) ? free : new BuildComparison(Recovered.Model, Compiled, GeneratedNames.Pairs, m => !stubs.Contains(m), true), (method, _, comparison) =>
		{
			Compare(comparison, method);
			return comparison;
		}, comparisons.Add);
	}

	/// <summary>
	/// Sets what is known about a method.
	/// </summary>
	public void Decide(MethodDefinition method, RepairVerdict verdict, string? detail)
	{
		MethodResult result = new(method.DeclaringModule!.Assembly!.Name!, GetName(method), Names.GetOldName(method), verdict, detail);
		lock (sync)
		{
			results[method] = result;
		}
	}

	/// <summary>
	/// Tells the members of the compiler that no recovered method uses from the ones that something should have shown.
	/// </summary>
	public void FindUsersOfGeneratedMembers()
	{
		callers ??= new Callers(Recovered.Modules);
		foreach (MethodDefinition method in results.Where(r => r.Value.Verdict is RepairVerdict.MadeByTheCompiler).Select(r => r.Key).ToArray())
		{
			// A class of the compiler is used if anything of it is.
			TypeDefinition? type = SourceNames.GetGeneratedType(method.DeclaringType);
			IEnumerable<MethodDefinition> members = type is null ? [method] : type.NestedTypes.Prepend(type).SelectMany(t => t.Methods);
			MethodDefinition[] users = [.. members.SelectMany(callers.Find).Where(u => type is null || SourceNames.GetGeneratedType(u.DeclaringType) != type).Distinct()];
			if (users.FirstOrDefault(IsRecovered) is { } user)
			{
				Decide(method, RepairVerdict.MadeByTheCompiler, $"used by {GetName(user)} ({GetVerdict(user)})");
			}
			else if (!method.DeclaringType!.FullName.StartsWith("UnitySourceGenerated", StringComparison.Ordinal))
			{
				Decide(method, RepairVerdict.OnlyUsedByStubs, users.Length == 0 ? "nothing uses it" : $"used by {GetName(users[0])}");
			}
		}
	}

	/// <summary>
	/// Describes the methods that the repair has emptied or removed: what they are, why, and which recovered methods call them.
	/// </summary>
	public IEnumerable<string> DescribeLosses()
	{
		callers ??= new Callers(Recovered.Modules);
		foreach ((MethodDefinition method, MethodResult result) in results.Where(r => r.Value.Verdict is RepairVerdict.ReplacedByRepair or RepairVerdict.RemovedByRepair or RepairVerdict.Lost).OrderBy(r => r.Value.Method, StringComparer.Ordinal))
		{
			MethodDefinition[] found = [.. callers.Find(method).Where(IsRecovered)];
			yield return $"{result.Verdict} {result.Assembly} {result.Method}: {result.Detail}";
			yield return $"    called by {found.Length} recovered methods: {string.Join(", ", found.Take(8).Select(m => $"{GetName(m)} ({GetVerdict(m)})"))}";
			yield return $"    recovered: {string.Join(" ; ", method.CilMethodBody!.Instructions.Select(i => i.ToString()))}";
		}
		foreach (string entry in repairs.Unused)
		{
			yield return $"In the list of the repair, but not a recovered method: {entry}";
		}
	}

	/// <summary>
	/// Whether the list of the repair has a method.
	/// </summary>
	public bool IsInList(MethodDefinition method)
	{
		return repairs.Find(method.DeclaringModule!.Assembly!.Name!, GetName(method), out _) is not null;
	}

	/// <summary>
	/// Whether a method had a recovered body before the repair.
	/// </summary>
	public bool IsRecovered(MethodDefinition method)
	{
		return method.CilMethodBody is not null && methods.Find(method.DeclaringModule!.Assembly!.Name!, Names.GetOldName(method)) is not null;
	}

	/// <summary>
	/// The key of the two bodies of a method that is still open, see <see cref="ComparisonCache.GetKey"/>.
	/// </summary>
	public string GetKey(MethodDefinition method)
	{
		return ComparisonCache.GetKey(method, method.CilMethodBody!, Open[method].Compiled);
	}

	/// <summary>
	/// What is known about a method so far.
	/// </summary>
	public RepairVerdict GetVerdict(MethodDefinition method)
	{
		return results.TryGetValue(method, out MethodResult? result) ? result.Verdict : RepairVerdict.NotDecided;
	}

	/// <summary>
	/// Why that is known.
	/// </summary>
	public string? GetDetail(MethodDefinition method)
	{
		return results[method].Detail;
	}

	/// <summary>
	/// Whether a body does nothing but return a default value, or throw because it is not there.
	/// </summary>
	private static bool IsEmpty(CilMethodBody body)
	{
		return body.Instructions.All(i => i.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj or CilCode.Ldfld or CilCode.Ldflda or CilCode.Stfld or CilCode.Ldsfld or CilCode.Ldsflda or CilCode.Stsfld
			or CilCode.Newarr or CilCode.Ldstr or CilCode.Castclass or CilCode.Isinst or CilCode.Box or CilCode.Unbox_Any)
			|| i.Operand is IMethodDescriptor { DeclaringType.FullName: "System.NotImplementedException" });
	}

	/// <summary>
	/// The full name of a method in the export.
	/// </summary>
	private string GetName(MethodDefinition method)
	{
		return (Names.FindExported(method) ?? method).FullName;
	}

	private void Compare(BuildComparison comparison, MethodDefinition method)
	{
		string assembly = method.DeclaringModule!.Assembly!.Name!;
		if (methods.Find(assembly, Names.GetOldName(method)) is null)
		{
			Decide(method, RepairVerdict.StubBefore, methods.Contains(assembly, Names.GetOldName(method)) ? null : "not in the list of the methods");
			return;
		}

		CilMethodBody? body = comparison.FindBody(method);
		if (repairs.Find(assembly, GetName(method), out string reason) is { } known)
		{
			bool isMissing = body is null;
			Decide(method, known, isMissing == known is RepairVerdict.RemovedByRepair ? reason : $"{reason} (but the compiled scripts {(isMissing ? "do not have" : "have")} it)");
			return;
		}
		if (method.IsConstructor && method.IsStatic && (body is null || IsEmpty(body)) && method.CilMethodBody!.Instructions.All(i => i.OpCode.Code is CilCode.Ldnull or CilCode.Ldc_I4_0 or CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldloc
			or CilCode.Ldloc_S or CilCode.Ldloc_0 or CilCode.Ldloc_1 or CilCode.Ldloc_2 or CilCode.Ldloc_3 or CilCode.Initobj or CilCode.Stsfld or CilCode.Ret))
		{
			Decide(method, RepairVerdict.ProvenEqual, "a static constructor that only stores default values is not in the source");
			return;
		}
		if (body is null)
		{
			// Unity makes the second one again for each project, so an export leaves it out.
			bool isGenerated = method.Name!.Value.StartsWith('<') || SourceNames.GetGeneratedType(method.DeclaringType) is not null || method.DeclaringType!.FullName.StartsWith("UnitySourceGenerated", StringComparison.Ordinal);
			Decide(method, isGenerated ? RepairVerdict.MadeByTheCompiler : RepairVerdict.Lost, null);
			return;
		}

		string? key = cache is null ? null : ComparisonCache.GetKey(method, method.CilMethodBody!, body);
		if (key is null || cache!.Find(key) is not var (result, detail))
		{
			Stopwatch watch = Stopwatch.StartNew();
			result = comparison.Compare(method, body, out detail);
			lock (sync)
			{
				slowest.Add((watch.Elapsed, GetName(method)));
			}
			if (key is not null)
			{
				cache!.Add(key, result, detail);
			}
		}
		if (result is BodyComparison.Undecided && IsEmpty(body) && !IsEmpty(method.CilMethodBody!))
		{
			// What the recovered body names may be gone too, so that nothing can be compared. But it is clear what has happened.
			result = BodyComparison.Different;
			detail = $"the body is empty now | {detail}";
		}
		if (result is not (BodyComparison.Identical or BodyComparison.Equivalent))
		{
			lock (sync)
			{
				Open.Add(method, (body, result));
			}
		}
		switch (result)
		{
			case BodyComparison.Identical:
				Decide(method, RepairVerdict.SameInstructions, null);
				break;
			case BodyComparison.Equivalent:
				Decide(method, RepairVerdict.ProvenEqual, detail);
				break;
			case BodyComparison.EquivalentOnSomePaths:
				Decide(method, RepairVerdict.EqualWhereCompared, detail);
				break;
			case BodyComparison.Different:
				Decide(method, RepairVerdict.Different, detail);
				break;
			case BodyComparison.Undecided:
				Decide(method, RepairVerdict.NotDecided, detail);
				break;
		}
	}
}
