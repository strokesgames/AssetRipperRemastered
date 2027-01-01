using AsmResolver.DotNet;
using System.Diagnostics;
using System.Reflection;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs the methods of two builds of an assembly with the same random values and compares everything that they leave behind.
/// </summary>
/// <remarks>
/// This knows nothing of terms, effects or proofs. So it can find mistakes that the engine and its checker share. It compares the
/// result, all values of an iterator, the exception, all objects that the method can reach, all static fields, and the calls of delegates and of the engine with
/// their order and arguments. It does not see when a static constructor runs, how often a field is read, or what other threads see.
/// </remarks>
internal sealed class ExecutionComparison
{
	private const int Budget = 10_000;
	private const int ExtraRuns = 10;
	private const int MaximumInstances = 6;
	private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

	private readonly TimeSpan timeLimit;
	private readonly long stepLimit;
	private readonly ExecutableModule first;
	private readonly ExecutableModule second;
	private readonly MethodCaller caller = new();
	private readonly HashSet<string> spoiled = new(StringComparer.Ordinal);

	/// <param name="first">The first build. It is changed.</param>
	/// <param name="second">The second build. It is changed.</param>
	/// <param name="folder">The folder with the assemblies that the builds need and the runtime does not have.</param>
	/// <param name="timeLimit">The time for all runs of one method.</param>
	/// <param name="stepLimit">The number of steps for all runs of one method. Unlike the time, it does not depend on what else the machine
	/// does.</param>
	/// <param name="isClosed">Whether the builds are from a real game, whose code must not reach anything outside of the test.</param>
	public ExecutionComparison(ModuleDefinition first, ModuleDefinition second, string folder, TimeSpan timeLimit, long stepLimit = long.MaxValue, bool isClosed = false)
	{
		this.timeLimit = timeLimit;
		this.stepLimit = stepLimit;
		EngineRewriter rewriter = new(isClosed);
		this.first = new ExecutableModule(first, new EngineAssemblies(rewriter, folder), rewriter);
		this.second = new ExecutableModule(second, new EngineAssemblies(rewriter, folder), rewriter);
	}

	/// <summary>
	/// The types whose static constructor only works in one of the builds. Nothing that uses such a type can be compared.
	/// </summary>
	public IEnumerable<string> FindFailedTypes()
	{
		Dictionary<string, string> a = first.Engine.FailedTypes;
		Dictionary<string, string> b = second.Engine.FailedTypes;
		return a.Keys.Union(b.Keys, StringComparer.Ordinal)
			.Where(t => !a.ContainsKey(t) || !b.ContainsKey(t))
			.Select(t => $"static constructor of {t}: {a.GetValueOrDefault(t, "works")} instead of {b.GetValueOrDefault(t, "works")}");
	}

	/// <summary>
	/// Runs one method.
	/// </summary>
	/// <param name="method">The method, in the module that one of the builds was written from.</param>
	/// <param name="runs">How often to run it, each time with other values. It runs more often if some of its code does not run or if it only throws.</param>
	public ExecutionResult Compare(MethodDefinition method, int runs)
	{
		ExecutionResult result = new();
		TypeDefinition type = method.DeclaringType!;
		int index = type.Methods.IndexOf(method);
		MethodCode[] codes = [first.GetCode(type.FullName, index), second.GetCode(type.FullName, index)];
		ValueHints hints = codes[0].Hints.With(codes[1].Hints);
		if (first.UsesPointers(type.FullName, index) || second.UsesPointers(type.FullName, index))
		{
			result.Unsupported++;
			return result;
		}
		HashSet<string> names = [.. first.FindStaticFields(type.FullName, index), .. second.FindStaticFields(type.FullName, index)];
		UsedFields fields = new(first.Types, second.Types, names);
		first.ClearReached();
		second.ClearReached();
		(MethodBase A, MethodBase B)[] instances = [.. FindInstances(method, index)];
		Stopwatch watch = Stopwatch.StartNew();
		for (int seed = 0; seed < runs * ExtraRuns && (seed < runs || result.Verdict is ExecutionVerdict.PartlyTheSame or ExecutionVerdict.AlwaysThrows) && result.Difference is null && result.Steps < stepLimit && watch.Elapsed < (seed < runs ? timeLimit : timeLimit / 5); seed++)
		{
			foreach ((MethodBase a, MethodBase b) in instances)
			{
				if (result.Difference is not null)
				{
					break;
				}
				try
				{
					Run(a, b, hints, fields, seed, result);
				}
				catch (OutOfMemoryException)
				{
					AddUnfinished(result);
				}
				catch (Exception exception) when (exception is TypeInitializationException or TargetInvocationException)
				{
					// The static constructor of a type cannot do without the engine, so there are no values of that type.
					result.Unsupported++;
				}
			}
			result.FirstMissing = [.. first.FindMissing(codes[0])];
			result.SecondMissing = [.. second.FindMissing(codes[1])];
		}
		return result;
	}

	private void Run(MethodBase a, MethodBase b, ValueHints hints, UsedFields fields, int seed, ExecutionResult result)
	{
		RandomWorld x = new(first.Types, hints, seed);
		RandomWorld y = new(second.Types, hints, seed);
		if (!TryPrepare(x, a, fields.FirstVariables, out object? firstTarget, out object?[] firstArguments, out object? firstReplacement)
			|| !TryPrepare(y, b, fields.SecondVariables, out object? secondTarget, out object?[] secondArguments, out object? secondReplacement))
		{
			result.Unsupported++;
			return;
		}
		object? firstResult = Invoke(first, x, a, firstTarget, firstArguments, firstReplacement, seed);
		object? secondResult = Invoke(second, y, b, secondTarget, secondArguments, secondReplacement, seed);
		if (!first.HasBudgetLeft || !second.HasBudgetLeft || IsOutOfResources(firstResult) || IsOutOfResources(secondResult))
		{
			AddUnfinished(result);
			return;
		}

		result.Finished++;
		result.Steps += first.GetUsedSteps(Budget) + second.GetUsedSteps(Budget);
		if (firstResult is Exception)
		{
			result.Thrown++;
		}
		WorldComparer comparer = new(x, y);
		string? difference = comparer.FindDifference(firstResult, secondResult, "result")
			?? comparer.FindDifference(x.Calls.ToArray(), y.Calls.ToArray(), "calls")
			?? comparer.FindDifference(firstTarget, secondTarget, "this")
			?? comparer.FindDifference(firstArguments, secondArguments, "arguments")
			?? CompareStaticFields(comparer, fields.FirstVariables, fields.SecondVariables)
			?? CompareStaticFields(comparer, fields.FirstConstants, fields.SecondConstants);
		if (difference is not null)
		{
			result.Difference = $"run {seed} of {a}: {difference}";
			// Later methods must find the same static fields in both builds again.
			new RandomWorld(first.Types, hints, 0).FillStaticFields(first.Types.Variables);
			new RandomWorld(second.Types, hints, 0).FillStaticFields(second.Types.Variables);
		}
	}

	/// <summary>
	/// Counts a run that was stopped. It could have been the time or the memory, so it counts like one that has used all its steps.
	/// </summary>
	private static void AddUnfinished(ExecutionResult result)
	{
		result.Unfinished++;
		result.Steps += 2 * Budget;
	}

	private string? CompareStaticFields(WorldComparer comparer, FieldInfo[] a, FieldInfo[] b)
	{
		for (int i = 0; i < a.Length; i++)
		{
			string name = $"{a[i].DeclaringType!.Name}::{a[i].Name}";
			if (!spoiled.Contains(name) && comparer.FindDifference(a[i].GetValue(null), b[i].GetValue(null), name) is { } difference)
			{
				if (a[i].IsInitOnly)
				{
					// Nothing makes these objects equal again, and later methods are not to blame.
					spoiled.Add(name);
				}
				return difference;
			}
		}
		return null;
	}

	private static bool TryPrepare(RandomWorld world, MethodBase method, FieldInfo[] variables, out object? target, out object?[] arguments, out object? replacement)
	{
		world.FillStaticFields(variables);
		target = null;
		replacement = null;
		ParameterInfo[] parameters = method.GetParameters();
		arguments = new object?[parameters.Length];
		// The object comes first, because later values may refer to it.
		if (!method.IsStatic && !world.TryCreateTarget(method.DeclaringType!, !method.IsConstructor, out target))
		{
			return false;
		}
		for (int i = 0; i < parameters.Length; i++)
		{
			Type type = parameters[i].ParameterType;
			if (type.IsByRef)
			{
				if (!world.TryCreatePlace(type.GetElementType()!, out Place? place))
				{
					return false;
				}
				arguments[i] = place;
			}
			else if (!world.TryCreate(type, 1, out arguments[i]))
			{
				return false;
			}
		}
		return !MethodCaller.ReturnsPlace(method) || world.TryCreate(((MethodInfo)method).ReturnType.GetElementType()!, 1, out replacement);
	}

	/// <summary>
	/// The result of a method, or the exception that it throws.
	/// </summary>
	private object? Invoke(ExecutableModule module, RandomWorld world, MethodBase method, object? target, object?[] arguments, object? replacement, int seed)
	{
		module.SetBudget(Budget);
		module.Engine.Listen(world.AnswerEngine);
		try
		{
			return LaterWork.Run(() => IteratorRun.Follow(caller.Invoke(method, target, arguments, replacement), seed));
		}
		catch (Exception exception)
		{
			return exception;
		}
		finally
		{
			module.Engine.Listen(null);
		}
	}

	private static bool IsOutOfResources(object? result)
	{
		return result is InsufficientExecutionStackException or OutOfMemoryException or TimeoutException;
	}

	private IEnumerable<(MethodBase First, MethodBase Second)> FindInstances(MethodDefinition method, int index)
	{
		TypeDefinition type = method.DeclaringType!;
		Type[] types = [first.Assembly.GetType(type.FullName, true)!, second.Assembly.GetType(type.FullName, true)!];
		MethodBase[] methods = [.. types.Select(t => GetMethods(t)[index])];
		if (methods[0].Name != method.Name || methods[1].Name != method.Name)
		{
			throw new InvalidOperationException($"{method.FullName} is not where it should be.");
		}
		if (!methods[0].ContainsGenericParameters)
		{
			yield return (methods[0], methods[1]);
			yield break;
		}
		int typeArguments = types[0].GetGenericArguments().Length;
		int count = typeArguments + (methods[0].IsGenericMethodDefinition ? methods[0].GetGenericArguments().Length : 0);
		int found = 0;
		foreach (int[] choice in GetChoices(count, first.Types.Arguments.Length))
		{
			MethodBase? a = MakeInstance(types[0], typeArguments, index, [.. choice.Select(i => first.Types.Arguments[i])]);
			MethodBase? b = MakeInstance(types[1], typeArguments, index, [.. choice.Select(i => second.Types.Arguments[i])]);
			if (a is not null && b is not null)
			{
				yield return (a, b);
				if (++found == MaximumInstances)
				{
					yield break;
				}
			}
		}
	}

	/// <summary>
	/// Ways to choose the arguments of a generic type or method: first the same one for all parameters and neighbors in the list, then
	/// everything, for parameters that only accept few types.
	/// </summary>
	private static IEnumerable<int[]> GetChoices(int count, int available)
	{
		for (int i = 0; i < Math.Min(WorldTypes.CommonArguments, available); i++)
		{
			yield return [.. Enumerable.Repeat(i, count)];
			if (count > 1)
			{
				yield return [.. Enumerable.Range(0, count).Select(j => (i + j) % Math.Min(WorldTypes.CommonArguments, available))];
			}
		}
		for (int i = 0; i < available; i++)
		{
			for (int j = 0; j < (count > 1 ? available : 1); j++)
			{
				yield return [i, .. Enumerable.Repeat(j, count - 1)];
			}
		}
	}

	private static MethodBase? MakeInstance(Type type, int typeArguments, int index, Type[] arguments)
	{
		try
		{
			Type instance = typeArguments == 0 ? type : type.MakeGenericType([.. arguments.Take(typeArguments)]);
			MethodBase method = GetMethods(instance)[index];
			return method.IsGenericMethodDefinition ? ((MethodInfo)method).MakeGenericMethod([.. arguments.Skip(typeArguments)]) : method;
		}
		catch (Exception exception) when (exception is ArgumentException or TypeLoadException)
		{
			// The arguments do not fit the constraints.
			return null;
		}
	}

	private static MethodBase[] GetMethods(Type type)
	{
		return [.. type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)).OrderBy(m => m.MetadataToken)];
	}
}
