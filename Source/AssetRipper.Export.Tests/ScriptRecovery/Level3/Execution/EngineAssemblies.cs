using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The assemblies around a module that runs, one set for each build, so that the builds share no static fields.
/// </summary>
/// <param name="rewriter">Makes the assemblies of the engine run.</param>
/// <param name="folder">The folder with the assemblies that the runtime does not have.</param>
internal sealed class EngineAssemblies(EngineRewriter rewriter, string folder)
{
	private readonly List<Assembly> loaded = [];
	private int thread;

	/// <summary>
	/// Answers the calls of functions that are only in the engine. While it is null, every function does nothing and returns zero, or an address that exists.
	/// </summary>
	public Func<string, object?[], Type?, object?>? Listener { get; private set; }

	/// <summary>
	/// The types whose static constructor failed, each with the reason.
	/// </summary>
	public Dictionary<string, string> FailedTypes { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Loads a module and everything around it, and runs all static constructors.
	/// </summary>
	/// <remarks>
	/// Otherwise a static constructor would run in the middle of a method, and maybe of only one of the builds.
	/// </remarks>
	/// <param name="name">A name for the context.</param>
	/// <param name="module">The bytes of the module.</param>
	/// <param name="prepare">Runs before any code of the module does.</param>
	public Assembly Load(string name, byte[] module, Action<Assembly> prepare)
	{
		AssemblyLoadContext context = new(name, false);
		context.Resolving += Resolve;
		Assembly result = context.LoadFromStream(new MemoryStream(module));
		Connect(result);
		prepare.Invoke(result);
		LoadReferences(context, result);
		foreach (Type type in loaded.Append(result).SelectMany(GetTypes).Where(t => !t.ContainsGenericParameters))
		{
			try
			{
				RuntimeHelpers.RunClassConstructor(type.TypeHandle);
			}
			catch (Exception exception) when (exception is TypeInitializationException or TypeLoadException)
			{
				// It cannot do without the engine. That is fine if it is the same in both builds.
				Exception reason = exception.InnerException ?? exception;
				FailedTypes[type.FullName!] = $"{reason.GetType().Name}: {reason.Message} {reason.StackTrace?.Split('\n')[0].Trim()}";
			}
		}
		return result;
	}

	/// <summary>
	/// Sets who answers the calls that the current thread makes.
	/// </summary>
	public void Listen(Func<string, object?[], Type?, object?>? listener)
	{
		thread = Environment.CurrentManagedThreadId;
		Listener = listener;
	}

	private void LoadReferences(AssemblyLoadContext context, Assembly assembly)
	{
		foreach (AssemblyName name in assembly.GetReferencedAssemblies())
		{
			int count = loaded.Count;
			if (File.Exists(GetPath(name)) && context.LoadFromAssemblyName(name) is { } reference && loaded.Count > count)
			{
				LoadReferences(context, reference);
			}
		}
	}

	private Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
	{
		string path = GetPath(name);
		if (!File.Exists(path))
		{
			return null;
		}
		Assembly result = context.LoadFromStream(new MemoryStream(rewriter.Read(path)));
		Connect(result);
		loaded.Add(result);
		return result;
	}

	/// <summary>
	/// The types of an assembly without those that this runtime cannot load, such as a structure with references between its numbers.
	/// </summary>
	public static IEnumerable<Type> GetTypes(Assembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException exception)
		{
			return exception.Types.OfType<Type>();
		}
	}

	private void Connect(Assembly assembly)
	{
		assembly.GetType(EngineRewriter.HandlerType)?.GetField(EngineRewriter.HandlerField)!.SetValue(null, new Func<string, object?[], Type?, object?>(Answer));
	}

	private string GetPath(AssemblyName name)
	{
		return Path.Combine(folder, $"{name.Name}.dll");
	}

	private object? Answer(string name, object?[] arguments, Type? result)
	{
		// Finalizers call the engine from their own thread, at any time.
		if (Listener is { } listener && Environment.CurrentManagedThreadId == thread)
		{
			return listener.Invoke(name, arguments, result);
		}
		if (name is "Object::CurrentThreadIsMainThread")
		{
			return true;
		}
		if (result == typeof(IntPtr))
		{
			// A static constructor that gets no memory from the engine fails, and then nothing can use its type any more.
			return EngineMemory.GetAddress(0);
		}
		return result is { IsValueType: true } ? RuntimeHelpers.GetUninitializedObject(result) : null;
	}
}
