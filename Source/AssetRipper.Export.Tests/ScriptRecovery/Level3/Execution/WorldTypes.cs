using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The types of a loaded assembly that a <see cref="RandomWorld"/> makes objects of, and the static fields.
/// </summary>
internal sealed class WorldTypes
{
	private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
	private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

	private static readonly ConcurrentDictionary<Type, FieldInfo[]> InstanceFields = new();

	private readonly Dictionary<Type, Type[]> candidates = [];

	/// <summary>
	/// How many types at the start of <see cref="Arguments"/> are a mix of references, numbers and structures.
	/// </summary>
	public const int CommonArguments = 5;

	/// <summary>
	/// The assembly.
	/// </summary>
	public Assembly Assembly { get; }

	/// <summary>
	/// The classes with objects.
	/// </summary>
	public Type[] Classes { get; }

	/// <summary>
	/// The types that can be arguments of generic ones. IL2CPP compiles code for references, numbers and structures in different ways.
	/// </summary>
	public Type[] Arguments { get; }

	/// <summary>
	/// The static fields that code can change.
	/// </summary>
	public FieldInfo[] Variables { get; }

	/// <summary>
	/// The static fields that always refer to the same object, whose contents can change.
	/// </summary>
	public FieldInfo[] Constants { get; }

	/// <param name="assembly">The assembly.</param>
	public WorldTypes(Assembly assembly)
	{
		Assembly = assembly;
		// The compiler keeps delegates in fields of its own classes, which only hold what the code itself stores.
		Type[] types = [.. EngineAssemblies.GetTypes(assembly).Where(t => !t.ContainsGenericParameters && !t.Name.Contains('<', StringComparison.Ordinal) && t.Name is not (ExecutableModule.HelperType or EngineRewriter.HandlerType))];
		Classes = [.. types.Where(t => t.IsClass && !t.IsAbstract && !t.IsSubclassOf(typeof(Delegate)) && !t.IsSubclassOf(typeof(Exception)) && !t.IsSubclassOf(typeof(Attribute)))];
		Type[] structures = [.. types.Where(t => t.IsValueType && !t.IsByRefLike && !t.IsEnum)];
		Type[] enums = [.. types.Where(t => t.IsEnum)];
		Arguments = [typeof(string), typeof(int), .. structures.Where(t => GetFields(t).Length > 1).Take(1), .. Classes.Take(1), .. enums.Take(1), typeof(long), typeof(float), typeof(object), .. structures, .. Classes];
		FieldInfo[] fields = [.. types.Where(IsInitialized).SelectMany(t => t.GetFields(Static)).Where(f => !f.IsLiteral)];
		Variables = [.. fields.Where(f => !f.IsInitOnly)];
		Constants = [.. fields.Where(f => f.IsInitOnly && !f.FieldType.IsValueType && f.FieldType != typeof(string))];
	}

	/// <summary>
	/// Whether the static constructor of a type did not fail. If it did, nothing can use the static fields.
	/// </summary>
	private static bool IsInitialized(Type type)
	{
		try
		{
			RuntimeHelpers.RunClassConstructor(type.TypeHandle);
			return true;
		}
		catch (TypeInitializationException)
		{
			return false;
		}
	}

	/// <summary>
	/// The classes whose objects have a type.
	/// </summary>
	public Type[] FindClasses(Type type)
	{
		if (!candidates.TryGetValue(type, out Type[]? result))
		{
			result = [.. Classes.Where(type.IsAssignableFrom)];
			candidates.Add(type, result);
		}
		return result;
	}

	/// <summary>
	/// The type with a name, in the assembly or in the class library, or null.
	/// </summary>
	public Type? Find(string name)
	{
		return Assembly.GetType(name) ?? typeof(object).Assembly.GetType(name);
	}

	/// <summary>
	/// The fields of an object, those of its base types included.
	/// </summary>
	public static FieldInfo[] GetFields(Type type)
	{
		return InstanceFields.GetOrAdd(type, Find);

		static FieldInfo[] Find(Type type)
		{
			List<FieldInfo> result = [];
			for (Type? current = type; current is not null && current != typeof(object) && current != typeof(ValueType) && current != typeof(Exception); current = current.BaseType)
			{
				result.AddRange(current.GetFields(Instance));
			}
			return [.. result];
		}
	}
}
