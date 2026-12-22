using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Compares a recovered body with the original one, first instruction by instruction, then as terms, then in many concrete states.
/// </summary>
/// <remarks>
/// <para>
/// "Equivalent" needs a proof for every path. "Different" needs a state in which the two bodies do different things that another
/// method can see, or a called method that the original does not call. Whatever is in between is "undecided": usually a rule is
/// missing.
/// </para>
/// <para>
/// A method that only the original body calls was probably put into its caller by the native compiler. Then its original code takes
/// the place of the call, and the detail names it. If that does not explain a difference, all calls in both bodies are replaced.
/// </para>
/// </remarks>
internal sealed class BodyComparer : IBodyComparer
{
	private const int StateCount = 60;
	private const int MaximumDepth = 4;
	private readonly ManagedModel recovered;
	private readonly ManagedModel original;
	private readonly MatchedMembers members;
	private readonly MemberMap map;
	private readonly ITypeLayout layout;
	private readonly EngineLimits symbolicLimits = EngineLimits.Default with { TermWork = 100000 };
	private readonly EngineLimits concreteLimits = EngineLimits.Default with { TermWork = 5000 };

	/// <param name="recovered">The build with the recovered bodies.</param>
	/// <param name="original">The build with the original bodies.</param>
	public BodyComparer(ManagedModel recovered, ManagedModel original)
	{
		this.recovered = recovered;
		this.original = original;
		map = new MemberMap(original);
		members = new MatchedMembers(recovered, original, map);
		layout = new MetadataLayout(original);
	}

	public BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, out string? detail)
	{
		return Compare(method, recovered, original, true, out detail);
	}

	/// <summary>
	/// Compares only what two bodies do, even if they have the same instructions.
	/// </summary>
	/// <remarks>
	/// A body that is compared with itself in this way shows whether the evaluator gives the same answer twice.
	/// </remarks>
	public BodyComparison CompareMeaning(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, out string? detail)
	{
		return Compare(method, recovered, original, false, out detail);
	}

	private BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, bool compareInstructions, out string? detail)
	{
		try
		{
			ManagedMethod counterpart = this.recovered == this.original ? method : map.Find(method) ?? throw new StubException(StubReason.UnresolvedMetadata, $"{method} is not in the original build");
			Side a = new(recovered, false, [.. recovered.LocalVariables.Select(l => this.recovered == this.original ? members.GetType(l.VariableType, counterpart) : members.GetRecoveredType(l.VariableType))]);
			Side b = new(original, true, [.. original.LocalVariables.Select(l => members.GetType(l.VariableType, counterpart))]);
			if (compareInstructions && IlInstructionComparer.FindDifference(members, counterpart, (a.Body, a.Locals), (b.Body, b.Locals)) is null)
			{
				detail = null;
				return BodyComparison.Identical;
			}
			return Compare(counterpart, a, b, out detail);
		}
		catch (Exception exception) when (exception is IlEvaluationException or StubException)
		{
			detail = exception.Message;
			return BodyComparison.Undecided;
		}
	}

	private BodyComparison Compare(ManagedMethod method, Side recovered, Side original, out string? detail)
	{
		HashSet<ManagedMethod> callees = FindCallees(method, recovered.Body, 0);
		string? difference = TryFindDifference(method, recovered, original, _ => false, m => !callees.Contains(m), out string expanded);
		if (difference is null)
		{
			detail = expanded.Length == 0 ? null : $"expanded: {expanded}";
			return BodyComparison.Equivalent;
		}
		if (FindContradiction(method, recovered, original, _ => false, m => !callees.Contains(m)) is null)
		{
			detail = difference;
			return BodyComparison.Undecided;
		}
		// The compiler may have put only some calls of a method into the caller.
		string? remaining = TryFindDifference(method, recovered, original, _ => true, _ => true, out expanded);
		if (remaining is not null && FindContradiction(method, recovered, original, _ => true, _ => true) is { } contradiction)
		{
			detail = contradiction;
			return BodyComparison.Different;
		}
		HashSet<ManagedMethod> known = FindCallees(method, original.Body, MaximumDepth);
		if (callees.FirstOrDefault(c => !known.Contains(c)) is { } unknown)
		{
			detail = $"the original does not call {unknown}";
			return BodyComparison.Different;
		}
		detail = remaining ?? $"expanded: {expanded}";
		return remaining is null ? BodyComparison.Equivalent : BodyComparison.Undecided;
	}

	/// <summary>
	/// Does the same as <see cref="FindDifference"/>, but a loop or too many branches count as a difference that the terms cannot
	/// decide.
	/// </summary>
	private string? TryFindDifference(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal, out string expanded)
	{
		try
		{
			return FindDifference(method, recovered, original, isExpandedInRecovered, isExpandedInOriginal, out expanded);
		}
		catch (StubException exception) when (exception.Reason is StubReason.WorkLimit or StubReason.TermLimit or StubReason.TermDepthLimit)
		{
			expanded = "";
			return exception.Message;
		}
	}

	/// <summary>
	/// Goes through all pairs of paths and returns the first difference that the terms show, or null if there is none.
	/// </summary>
	private string? FindDifference(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal, out string expanded)
	{
		TermFactory terms = new(symbolicLimits);
		IlPaths paths = new(terms);
		SortedSet<string> names = new(StringComparer.Ordinal);
		string? difference = null;
		while (difference is null && paths.MoveNext())
		{
			Run a = Evaluate(terms, method, recovered, isExpandedInRecovered, _ => paths);
			Run b = Evaluate(terms, method, original, isExpandedInOriginal, _ => paths);
			names.UnionWith(b.Expansion.Expanded.Select(m => m.ToString()));
			difference = TraceComparer.FindDifference(terms, paths.Conditions, HiddenVariables.RemoveStores(a.Recorder.Effects, a.Exit.Value), HiddenVariables.RemoveStores(b.Recorder.Effects, b.Exit.Value));
			Term? valueA = a.Exit.Value is null ? null : paths.Conditions.Apply(a.Exit.Value);
			Term? valueB = b.Exit.Value is null ? null : paths.Conditions.Apply(b.Exit.Value);
			if (difference is null && (a.Exit.Kind != b.Exit.Kind || valueA != valueB))
			{
				difference = $"{a.Exit.Kind} {valueA?.ToString() ?? "nothing"} instead of {b.Exit.Kind} {valueB?.ToString() ?? "nothing"}";
			}
		}
		expanded = string.Join(", ", names);
		return difference;
	}

	/// <summary>
	/// Runs both bodies in the same states and describes the first one that they leave differently, or returns null.
	/// </summary>
	private string? FindContradiction(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal)
	{
		ImmutableArray<UInt128> constants = [.. FindConstants(recovered.Body).Concat(FindConstants(original.Body)).Distinct().Order()];
		for (int seed = 0; seed < StateCount; seed++)
		{
			int state = seed;
			if (RunIn(state, recovered, isExpandedInRecovered) is not { } a || RunIn(state, original, isExpandedInOriginal) is not { } b)
			{
				continue;
			}
			if (!a.SequenceEqual(b) && !IsExplained(a, b))
			{
				int index = Enumerable.Range(0, int.Min(a.Count, b.Count)).FirstOrDefault(i => a[i] != b[i], int.Min(a.Count, b.Count));
				return $"in state {state}: \"{a.ElementAtOrDefault(index) ?? "nothing"}\" instead of \"{b.ElementAtOrDefault(index) ?? "nothing"}\"";
			}
		}
		return null;

		// The trace, or null if the state says nothing: a loop takes too long, or a local whose address is known elsewhere matters.
		List<string>? RunIn(int state, Side side, Func<ManagedMethod, bool> isExpanded)
		{
			ConcreteValues? values = null;
			try
			{
				Run run = Evaluate(new TermFactory(concreteLimits), method, side, isExpanded, recorder => values = new ConcreteValues(this.original, layout, recorder, constants, state));
				List<string> trace = ConcreteTrace.Create(values!, method, run.Recorder.Effects, run.Exit);
				return values!.UsesVariables ? null : trace;
			}
			catch (StubException exception) when (exception.Reason is StubReason.WorkLimit or StubReason.TermLimit or StubReason.TermDepthLimit)
			{
				return null;
			}
		}
	}

	/// <summary>
	/// Whether two traces differ only because the runtime has its own code for a method of the class library, so that the recovered
	/// body does not call it.
	/// </summary>
	private static bool IsExplained(List<string> recovered, List<string> original)
	{
		for (int i = 0; i < original.Count; i++)
		{
			string expected = original[i];
			string actual = recovered.ElementAtOrDefault(i) ?? "";
			if (expected != actual)
			{
				bool isReplaceable = expected.StartsWith("Call System.", StringComparison.Ordinal) || expected.StartsWith("Call UnityEngine.Mathf", StringComparison.Ordinal);
				return isReplaceable && !actual.StartsWith(expected[..expected.IndexOf(": ", StringComparison.Ordinal)], StringComparison.Ordinal);
			}
		}
		return false;
	}

	/// <summary>
	/// The methods that a body names in calls, and those that their original code names, down to a certain depth.
	/// </summary>
	private HashSet<ManagedMethod> FindCallees(ManagedMethod method, CilMethodBody body, int depth)
	{
		HashSet<ManagedMethod> result = [];
		List<(ManagedMethod Method, CilMethodBody Body)> current = [(method, body)];
		for (int i = 0; i <= depth && current.Count > 0; i++)
		{
			List<(ManagedMethod, CilMethodBody)> next = [];
			foreach ((ManagedMethod caller, CilMethodBody callerBody) in current)
			{
				foreach (CilInstruction instruction in callerBody.Instructions)
				{
					if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt or CilCode.Newobj
						&& FindMethod(instruction, caller) is { } callee && result.Add(callee) && callee.Definition.CilMethodBody is { } calleeBody)
					{
						next.Add((callee, calleeBody));
					}
				}
			}
			current = next;
		}
		return result;
	}

	private ManagedMethod? FindMethod(CilInstruction instruction, ManagedMethod caller)
	{
		try
		{
			return members.GetMethod((IMethodDescriptor)instruction.Operand!, caller);
		}
		catch (StubException)
		{
			// The operand is a method of an array type or of an assembly that is missing. The evaluator stops there too.
			return null;
		}
	}

	private Run Evaluate(TermFactory terms, ManagedMethod method, Side side, Func<ManagedMethod, bool> isExpanded, Func<EffectRecorder, IIlDecisions> createDecisions)
	{
		EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
		IlContext context = new(original, members, layout, terms, recorder, true);
		CallExpansion expansion = new(context, isExpanded);
		IlState state = expansion.CreateState(method, side.Body, side.Locals, [.. method.ArgumentTypes.Select((t, i) => terms.Argument(i, t))], side.IsOriginal);
		IlExit exit = new IlEvaluator(context, createDecisions(recorder), new HashSet<int>(), expansion).Run(state, new HashSet<int>());
		return new Run(recorder, expansion, exit);
	}

	private static IEnumerable<UInt128> FindConstants(CilMethodBody body)
	{
		foreach (CilInstruction instruction in body.Instructions)
		{
			long? value = instruction.IsLdcI4() ? instruction.GetLdcI4Constant() : instruction.Operand as long?;
			if (value is not null)
			{
				yield return unchecked((ulong)value.Value);
				yield return unchecked((ulong)value.Value + 1);
			}
		}
	}

	private sealed record Side(CilMethodBody Body, bool IsOriginal, ImmutableArray<ManagedType> Locals);

	private sealed record Run(EffectRecorder Recorder, CallExpansion Expansion, IlExit Exit);
}
