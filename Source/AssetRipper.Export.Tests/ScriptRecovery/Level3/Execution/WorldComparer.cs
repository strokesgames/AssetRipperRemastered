using System.Collections;
using System.Reflection;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Compares two worlds after the same method of two builds ran in them.
/// </summary>
/// <remarks>
/// The builds have different types with the same names. Two references are the same if they lead to objects that correspond, so an
/// object that is a copy in one world and the original in the other one is a difference.
/// </remarks>
internal sealed class WorldComparer(RandomWorld first, RandomWorld second)
{
	private readonly Dictionary<object, object> counterparts = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<object, object> reverse = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Looks for a difference.
	/// </summary>
	/// <param name="a">A value of the first world.</param>
	/// <param name="b">The same value of the second world.</param>
	/// <param name="path">How to get there.</param>
	/// <returns>A description of the difference, or null.</returns>
	public string? FindDifference(object? a, object? b, string path)
	{
		Queue<(object? A, object? B, string Path)> queue = new();
		queue.Enqueue((a, b, path));
		while (queue.TryDequeue(out (object? A, object? B, string Path) pair))
		{
			if (CompareOne(pair.A, pair.B, pair.Path, queue) is { } difference)
			{
				return difference;
			}
		}
		return null;
	}

	private string? CompareOne(object? a, object? b, string path, Queue<(object? A, object? B, string Path)> queue)
	{
		if (a is null || b is null)
		{
			return a is null && b is null ? null : Describe(a, b, path);
		}
		Type type = a.GetType();
		if (type.FullName != b.GetType().FullName)
		{
			return Describe(a, b, path);
		}
		switch (a)
		{
			case float x:
				return SameBits(x, (float)b) ? null : Describe(a, b, path);
			case double x:
				return SameBits(x, (double)b) ? null : Describe(a, b, path);
			case IntPtr or UIntPtr:
				// Addresses on the stack are never the same.
				return a.Equals(Activator.CreateInstance(type)) == b.Equals(Activator.CreateInstance(type)) ? null : Describe(a, b, path);
			case MemberInfo:
				return a.ToString() == b.ToString() ? null : Describe(a, b, path);
			case string or decimal:
				return a.Equals(b) ? null : Describe(a, b, path);
		}
		if (type.IsPrimitive)
		{
			return a.Equals(b) ? null : Describe(a, b, path);
		}
		if (type.IsEnum)
		{
			return Convert.ToInt64(a, null) == Convert.ToInt64(b, null) ? null : Describe(a, b, path);
		}
		if (!type.IsValueType)
		{
			bool isKnown = counterparts.TryGetValue(a, out object? other);
			if (isKnown || reverse.ContainsKey(b))
			{
				return isKnown && ReferenceEquals(other, b) ? null : $"{path}: another object";
			}
			counterparts.Add(a, b);
			reverse.Add(b, a);
		}
		switch (a)
		{
			case Delegate x:
				return CompareDelegates(x, (Delegate)b, path, queue);
			case Array x:
				return CompareLists(x, (Array)b, path, queue);
			case ICollection x when type.Namespace == "System.Collections.Generic" && b is ICollection y:
				return CompareLists(x, y, path, queue);
			case IEnumerable x when type.Name == "HashSet`1":
				return CompareLists(x.Cast<object?>().ToArray(), ((IEnumerable)b).Cast<object?>().ToArray(), path, queue);
			case StringBuilder:
				return a.ToString() == b.ToString() ? null : Describe(a.ToString(), b.ToString(), path);
			case Exception x when type.Namespace?.StartsWith("System", StringComparison.Ordinal) is true:
				return x.Message == ((Exception)b).Message ? null : Describe(x.Message, ((Exception)b).Message, path);
		}
		if (type.Namespace == "System" && !type.IsValueType && !type.Name.StartsWith("Tuple`", StringComparison.Ordinal) || type.Namespace?.StartsWith("System.Threading", StringComparison.Ordinal) is true)
		{
			return null;
		}
		if (type.Namespace == "System.Linq.Expressions.Interpreter")
		{
			// A static field can still have a delegate that the test made for an earlier method. Behind it are only the objects of the test.
			return null;
		}
		FieldInfo[] fields = WorldTypes.GetFields(type);
		FieldInfo[] others = WorldTypes.GetFields(b.GetType());
		for (int i = 0; i < fields.Length; i++)
		{
			if (!fields[i].FieldType.IsPointer)
			{
				queue.Enqueue((fields[i].GetValue(a), others[i].GetValue(b), $"{path}.{fields[i].Name}"));
			}
		}
		return null;
	}

	private string? CompareDelegates(Delegate a, Delegate b, string path, Queue<(object? A, object? B, string Path)> queue)
	{
		Delegate[] x = a.GetInvocationList();
		Delegate[] y = b.GetInvocationList();
		if (x.Length != y.Length)
		{
			return $"{path}: {x.Length} delegates instead of {y.Length}";
		}
		for (int i = 0; i < x.Length; i++)
		{
			int? number = first.FindDelegate(x[i]);
			if (number != second.FindDelegate(y[i]))
			{
				return $"{path}: another delegate";
			}
			if (number is null)
			{
				if (x[i].Method.ToString() != y[i].Method.ToString() || x[i].Method.DeclaringType?.FullName != y[i].Method.DeclaringType?.FullName)
				{
					return $"{path}: delegate of {x[i].Method} instead of {y[i].Method}";
				}
				queue.Enqueue((x[i].Target, y[i].Target, $"{path}.Target"));
			}
		}
		return null;
	}

	private static string? CompareLists(ICollection a, ICollection b, string path, Queue<(object? A, object? B, string Path)> queue)
	{
		if (a.Count != b.Count)
		{
			return $"{path}: {a.Count} elements instead of {b.Count}";
		}
		IEnumerator x = a.GetEnumerator();
		IEnumerator y = b.GetEnumerator();
		for (int i = 0; x.MoveNext() && y.MoveNext(); i++)
		{
			queue.Enqueue((x.Current, y.Current, $"{path}[{i}]"));
		}
		return null;
	}

	private static bool SameBits(double x, double y)
	{
		return double.IsNaN(x) ? double.IsNaN(y) : BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y);
	}

	private static string Describe(object? a, object? b, string path)
	{
		return $"{path}: {Text(a)} instead of {Text(b)}";
	}

	private static string Text(object? value)
	{
		return value switch
		{
			null => "null",
			float x => $"{x:R}",
			double x => $"{x:R}",
			string x => $"\"{x}\"",
			TypeInitializationException { InnerException: { } inner } x => $"{x.GetType().Name} of {x.TypeName} because of {inner.GetType().Name} at {inner.StackTrace?.Split('\n')[0].Trim()}",
			Exception x => $"{x.GetType().Name} ({x.Message.Split('\n')[0].Trim()})",
			_ when value.GetType().IsPrimitive || value.GetType().IsEnum => $"{value}",
			_ => value.GetType().Name,
		};
	}
}
