using AssetRipper.Assets.Traversal;
using AssetRipper.Primitives;
using System.Collections.Concurrent;
using System.Reflection;

namespace AssetRipper.Export.Tests.Traversal;

partial class CustomInjectedObjectBase
{
	private static class PrimitiveHelper
	{
		// Tests run in parallel, so the cache is filled from several threads.
		private static readonly ConcurrentDictionary<Type, MethodInfo> walkCache = new();

		public static void VisitPrimitive(AssetWalker walker, Type type, object? value)
		{
			if (!walkCache.TryGetValue(type, out MethodInfo? method))
			{
				method = typeof(AssetWalker).GetMethod(nameof(AssetWalker.VisitPrimitive), BindingFlags.Public | BindingFlags.Instance)
					!.MakeGenericMethod(type);
				walkCache.TryAdd(type, method);
			}
			method.Invoke(walker, [value]);
		}

		public static bool IsPrimitive(Type type) => type.IsPrimitive || type == typeof(string) || type == typeof(Utf8String);
	}
}
