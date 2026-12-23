using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the methods that call a function of a native library, by the variable in which each of them keeps the address of its function.
/// </summary>
/// <remarks>
/// Only methods that pass their own arguments and return the result as it is are known here. If the runtime has to convert something, a
/// string for example, the conversion is a part of the method, and a call of the function alone is not a call of the method.
/// </remarks>
internal sealed class LibraryCalls
{
	private readonly Lazy<FrozenDictionary<ulong, LibraryFunction>>? functions;
	private readonly ManagedMethod? probed;

	/// <summary>
	/// What the code of the probed method looks up, or null.
	/// </summary>
	private LibraryFunction? Found { get; set; }

	/// <summary>
	/// Prepares a game.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="reader">Reads the code of the methods.</param>
	/// <param name="lift">Lifts a method with another instance of this class.</param>
	/// <param name="limits">The limits for each of the methods.</param>
	public LibraryCalls(LifterServices services, IMethodCodeReader reader, Func<ManagedMethod, MethodCode, TermFactory, LibraryCalls, LiftedMethod> lift, EngineLimits limits)
	{
		functions = new Lazy<FrozenDictionary<ulong, LibraryFunction>>(() => FindAll(services, reader, lift, limits));
	}

	/// <summary>
	/// Prepares one of these methods, whose own code shows how it finds its function.
	/// </summary>
	private LibraryCalls(ManagedMethod probed)
	{
		this.probed = probed;
	}

	/// <summary>
	/// Whether a variable is known to hold the address of such a function.
	/// </summary>
	public bool IsKnown(ulong variable)
	{
		return functions is null || functions.Value.ContainsKey(variable);
	}

	/// <summary>
	/// The method whose code does the same lookup, or null.
	/// </summary>
	/// <param name="variable">The address of the variable for the pointer.</param>
	/// <param name="resolver">The function that is called to find it.</param>
	/// <param name="request">What the function is told.</param>
	public ManagedMethod? Find(ulong variable, ulong resolver, ImmutableArray<ulong> request)
	{
		if (probed is not null)
		{
			LibraryFunction function = new(probed, variable, resolver, request);
			Found ??= function;
			return Found.IsSameAs(function) ? probed : null;
		}
		return functions!.Value.TryGetValue(variable, out LibraryFunction? known) && known.IsSameAs(new LibraryFunction(known.Method, variable, resolver, request)) ? known.Method : null;
	}

	private static FrozenDictionary<ulong, LibraryFunction> FindAll(LifterServices services, IMethodCodeReader reader, Func<ManagedMethod, MethodCode, TermFactory, LibraryCalls, LiftedMethod> lift, EngineLimits limits)
	{
		Dictionary<ulong, LibraryFunction> result = [];
		HashSet<ulong> shared = [];
		foreach (MethodDefinition definition in services.Model.Context.GetLoadedAssemblies().SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			if (definition.IsPInvokeImpl && FindFunction(services, reader, lift, limits, definition) is { } function && !result.TryAdd(function.Variable, function))
			{
				// The variable of a method belongs to it alone, so this is something else.
				shared.Add(function.Variable);
			}
		}
		return result.Where(p => !shared.Contains(p.Key)).ToFrozenDictionary();
	}

	private static LibraryFunction? FindFunction(LifterServices services, IMethodCodeReader reader, Func<ManagedMethod, MethodCode, TermFactory, LibraryCalls, LiftedMethod> lift, EngineLimits limits,
		MethodDefinition definition)
	{
		if (definition.GenericParameters.Count > 0 || definition.DeclaringType!.GenericParameters.Count > 0)
		{
			return null;
		}
		try
		{
			ManagedMethod method = services.Model.GetManagedMethod(definition);
			if (services.Methods.GetAddress(method) is not { } address)
			{
				return null;
			}
			LibraryCalls probe = new(method);
			TermFactory terms = new(limits);
			return IsPlain(lift(method, reader.Read(address), terms, probe), terms) ? probe.Found : null;
		}
		catch (StubException)
		{
			// The method converts something, or it is not understood.
			return null;
		}
	}

	/// <summary>
	/// Whether the code of a method does nothing but call the function with the arguments of the method and return the result.
	/// </summary>
	private static bool IsPlain(LiftedMethod lifted, TermFactory terms)
	{
		ManagedMethod method = lifted.Method;
		if (lifted.Blocks is not [{ Effects: [Effect call], Exit: { Kind: BlockExitKind.Return } exit }])
		{
			return false;
		}
		EffectRecorder expected = new(terms, 0, [], []);
		Term? result = expected.Call(0, method, [.. method.ArgumentTypes.Select((t, i) => terms.Argument(i, t))]);
		return call.IsSameAs(expected.Effects[0]) && exit.Value == result;
	}
}
