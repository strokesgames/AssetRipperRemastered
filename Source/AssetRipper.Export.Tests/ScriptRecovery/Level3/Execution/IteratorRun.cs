using System.Collections;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs an iterator that a method returns, because nothing of its code has run before.
/// </summary>
internal static class IteratorRun
{
	private const int MaximumSteps = 12;
	private const int MaximumDepth = 3;

	/// <summary>
	/// Asks an iterator for its values.
	/// </summary>
	/// <remarks>
	/// Two compilers can give the class of an iterator other fields and other numbers for its states. So what counts is only what everybody can
	/// see: the values, the end or the exception, and that nothing comes after it. What an iterator has done before each value only shows if
	/// it stops there, so every run ends somewhere else.
	/// </remarks>
	/// <param name="result">What a method has returned.</param>
	/// <param name="run">The number of the run.</param>
	/// <param name="depth">The number of iterators around this one.</param>
	/// <returns>The values if it is an iterator, otherwise the result itself.</returns>
	public static object? Follow(object? result, int run, int depth = 0)
	{
		if (result is null || depth == MaximumDepth || !IsIterator(result.GetType()))
		{
			return result;
		}
		IEnumerator iterator = result is IEnumerable all ? all.GetEnumerator() : (IEnumerator)result;
		List<object?> steps = [];
		int ends = 0;
		int count = 1 + (run % MaximumSteps);
		while (steps.Count < count && ends < 2)
		{
			try
			{
				if (iterator.MoveNext())
				{
					steps.Add(Follow(iterator.Current, run, depth + 1));
					continue;
				}
				steps.Add("the end");
			}
			catch (Exception exception) when (exception is not (InsufficientExecutionStackException or OutOfMemoryException or TimeoutException))
			{
				steps.Add(exception);
			}
			ends++;
		}
		return steps.ToArray();
	}

	private static bool IsIterator(Type type)
	{
		return type.Name.StartsWith('<') && type.Name.Contains(">d", StringComparison.Ordinal) && type.IsNested && typeof(IEnumerator).IsAssignableFrom(type);
	}
}
