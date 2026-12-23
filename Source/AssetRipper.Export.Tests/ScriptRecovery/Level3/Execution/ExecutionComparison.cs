using AsmResolver.DotNet;
using System.Diagnostics;
using System.Reflection;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs the methods of two builds of an assembly with the same random values and compares everything that they leave behind.
/// </summary>
/// <remarks>
/// This knows nothing of terms, effects or proofs. So it can find mistakes that the engine and its checker share. It compares the
/// result, the exception, all objects that the method can reach, all static fields, and the calls of delegates and of the engine with
/// their order and arguments. It does not see when a static constructor runs, how often a field is read, or what other threads see.
/// </remarks>
internal sealed class ExecutionComparison
{
	private const int Budget = 10_000;
	private const int ExtraRuns = 10;
	private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

	private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan ExtraTimeLimit = TimeSpan.FromSeconds(2);

	private readonly ExecutableModule first;
	private readonly ExecutableModule second;
	private readonly MethodCaller caller = new();
	private readonly HashSet<string> spoiled = new(StringComparer.Ordinal);

	/// <param name="first">The first build. It is changed.</param>
	/// <param name="second">The second build. It is changed.</param>
	/// <param name="folder">The folder with the assemblies that the builds need and the runtime does not have.</param>
	public ExecutionComparison(ModuleDefinition first, ModuleDefinition second, string folder)
	{
		EngineRewriter rewriter = new();
		this.first = new ExecutableModule(first, new EngineAssemblies(rewriter, folder));
		this.second = new ExecutableModule(second, new EngineAssemblies(rewriter, folder));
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
		first.ClearReached();
		second.ClearReached();
		(MethodBase A, MethodBase B)[] instances = [.. FindInstances(method, index)];
		Stopwatch watch = Stopwatch.StartNew();
		for (int seed = 0; seed < runs * ExtraRuns && (seed < runs || result.Verdict is ExecutionVerdict.PartlyTheSame or ExecutionVerdict.AlwaysThrows) && result.Difference is null && watch.Elapsed < (seed < runs ? TimeLimit : ExtraTimeLimit); seed++)
		{
			foreach ((MethodBase a, MethodBase b) in instances)
			{
				if (result.Difference is not null)
				{
					break;
				}
				try
				{
					Run(a, b, hints, seed, result);
				}
				catch (OutOfMemoryException)
				{
					result.Unfinished++;
				}
			}
			result.FirstMissing = [.. first.FindMissing(codes[0])];
			result.SecondMissing = [.. second.FindMissing(codes[1])];
		}
		return result;
	}

	private void Run(MethodBase a, MethodBase b, ValueHints hints, int seed, ExecutionResult result)
	{
		RandomWorld x = new(first.Types, hints, seed);
		RandomWorld y = new(second.Types, hints, seed);
		if (!TryPrepare(x, a, out object? firstTarget, out object?[] firstArguments, out object? firstReplacement)
			|| !TryPrepare(y, b, out object? secondTarget, out object?[] secondArguments, out object? secondReplacement))
		{
			result.Unsupported++;
			return;
		}
		object? firstResult = Invoke(first, x, a, firstTarget, firstArguments, firstReplacement);
		object? secondResult = Invoke(second, y, b, secondTarget, secondArguments, secondReplacement);
		if (!first.HasBudgetLeft || !second.HasBudgetLeft || IsOutOfResources(firstResult) || IsOutOfResources(secondResult))
		{
			result.Unfinished++;
			return;
		}

		result.Finished++;
		if (firstResult is Exception)
		{
			result.Thrown++;
		}
		WorldComparer comparer = new(x, y);
		string? difference = comparer.FindDifference(firstResult, secondResult, "result")
			?? comparer.FindDifference(x.Calls.ToArray(), y.Calls.ToArray(), "calls")
			?? comparer.FindDifference(firstTarget, secondTarget, "this")
			?? comparer.FindDifference(firstArguments, secondArguments, "arguments")
			?? CompareStaticFields(comparer, first.Types.Variables, second.Types.Variables)
			?? CompareStaticFields(comparer, first.Types.Constants, second.Types.Constants);
		if (difference is not null)
		{
			result.Difference = $"run {seed} of {a}: {difference}";
		}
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

	private static bool TryPrepare(RandomWorld world, MethodBase method, out object? target, out object?[] arguments, out object? replacement)
	{
		world.FillStaticFields();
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
	private object? Invoke(ExecutableModule module, RandomWorld world, MethodBase method, object? target, object?[] arguments, object? replacement)
	{
		module.SetBudget(Budget);
		module.Engine.Listen(world.AnswerEngine);
		try
		{
			return caller.Invoke(method, target, arguments, replacement);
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
		foreach (Func<Assembly, Type?>[] arguments in GetGenericArguments(count))
		{
			MethodBase? a = MakeInstance(types[0], typeArguments, index, [.. arguments.Select(f => f(first.Assembly))]);
			MethodBase? b = MakeInstance(types[1], typeArguments, index, [.. arguments.Select(f => f(second.Assembly))]);
			if (a is not null && b is not null)
			{
				yield return (a, b);
			}
		}
	}

	/// <summary>
	/// References, numbers and structures, which IL2CPP compiles in different ways.
	/// </summary>
	private static IEnumerable<Func<Assembly, Type?>[]> GetGenericArguments(int count)
	{
		Func<Assembly, Type?>[] choices = [_ => typeof(string), _ => typeof(int), a => a.GetTypes().FirstOrDefault(t => t.Name == "Meter"), a => a.GetTypes().FirstOrDefault(t => t.Name == "FastWorker"), a => a.GetTypes().FirstOrDefault(t => t.Name == "Manager")];
		for (int i = 0; i < choices.Length; i++)
		{
			yield return [.. Enumerable.Repeat(choices[i], count)];
			if (count == 2)
			{
				yield return [choices[i], choices[(i + 1) % choices.Length]];
			}
		}
	}

	private static MethodBase? MakeInstance(Type type, int typeArguments, int index, Type?[] arguments)
	{
		if (arguments.Contains(null))
		{
			return null;
		}
		try
		{
			Type instance = typeArguments == 0 ? type : type.MakeGenericType([.. arguments.Take(typeArguments)!]);
			MethodBase method = GetMethods(instance)[index];
			return method.IsGenericMethodDefinition ? ((MethodInfo)method).MakeGenericMethod([.. arguments.Skip(typeArguments)!]) : method;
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
