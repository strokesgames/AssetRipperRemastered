using LibCpp2IL;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Chooses arguments for generic types and methods.
/// </summary>
/// <remarks>
/// Many choices share one machine code, and the metadata names it for <c>System.Object</c>. That is no choice that the game could make if the
/// parameter has a constraint: the machine code reads a field of the wanted class right away, and a random object does not have it.
/// </remarks>
/// <param name="types">The types of the game.</param>
/// <param name="structures">Knows which type can be used as which other one.</param>
internal sealed class GenericInstances(WitnessTypes types, RuntimeStructures structures)
{
	/// <summary>
	/// The versions of a method that have their own machine code. A method without generic arguments has one.
	/// </summary>
	public IEnumerable<WitnessMethod> Find(Il2CppMethodDefinition definition)
	{
		WitnessType owner = types.Get(definition.DeclaringType!, []);
		if (definition.GenericContainer is null && definition.DeclaringType!.GenericContainer is null)
		{
			yield return types.Get(definition, owner, []);
			yield break;
		}
		List<Cpp2IlMethodRef> references = types.Context.Binary.ConcreteGenericMethods.TryGetValue(definition, out List<Cpp2IlMethodRef>? list) ? list : [];
		foreach (IGrouping<ulong, Cpp2IlMethodRef> version in references.Where(r => r.GenericVariantPtr != 0).GroupBy(r => r.GenericVariantPtr))
		{
			// One version can be for all types at once. It gets its arguments in another way.
			WitnessMethod[] methods = [.. version.Select(r => types.Get(r, [], [])).Where(m => !GetArguments(m).Any(a => a.IsOpen || a.Name.Contains("__Il2CppFullyShared", StringComparison.Ordinal)))];
			if (methods.Length > 0)
			{
				yield return methods.FirstOrDefault(IsPossible) ?? Replace(methods[0]);
			}
		}
	}

	private static IEnumerable<WitnessType> GetArguments(WitnessMethod method)
	{
		return method.Owner.Arguments.Concat(method.Arguments);
	}

	private bool IsPossible(WitnessMethod method)
	{
		WitnessType[] arguments = [.. GetArguments(method)];
		return Enumerable.Range(0, arguments.Length).All(i => IsPossible(method, arguments, i));
	}

	/// <summary>
	/// Whether one of the arguments fulfils the constraints of its parameter, which can contain the other ones and itself.
	/// </summary>
	private bool IsPossible(WitnessMethod method, WitnessType[] arguments, int index)
	{
		int count = method.Owner.Arguments.Length;
		return GetConstraints(method, index).All(c => structures.IsAssignable(arguments[index], types.Bind(c, arguments[..count], arguments[count..])));
	}

	private IEnumerable<WitnessType> GetConstraints(WitnessMethod method, int index)
	{
		int count = method.Owner.Arguments.Length;
		Il2CppGenericContainer? container = index < count ? method.Definition.DeclaringType!.GenericContainer : method.Definition.GenericContainer;
		return (container?.GenericParameters.ElementAt(index < count ? index : index - count).ConstraintTypes ?? []).Select(types.Get);
	}

	/// <summary>
	/// Puts types that fulfil the constraints in the place of those that do not. The machine code is the same for all classes.
	/// </summary>
	private WitnessMethod Replace(WitnessMethod method)
	{
		WitnessType[] arguments = [.. GetArguments(method)];
		for (int i = 0; i < arguments.Length; i++)
		{
			if (!arguments[i].IsReference || IsPossible(method, arguments, i))
			{
				continue;
			}
			foreach (WitnessType candidate in GetConstraints(method, i).ToArray().SelectMany(FindClasses))
			{
				arguments[i] = candidate;
				if (IsPossible(method, arguments, i))
				{
					break;
				}
			}
		}
		int count = method.Owner.Arguments.Length;
		WitnessMethod result = types.Get(method.Definition, types.Get(method.Definition.DeclaringType!, arguments[..count]), arguments[count..]);
		return result.Address == method.Address && IsPossible(result) ? result : throw new NotPossibleException("no arguments for a generic method that its constraints allow", method.ToString());
	}

	/// <summary>
	/// The classes of the game that extend or implement a type, and the type itself.
	/// </summary>
	private IEnumerable<WitnessType> FindClasses(WitnessType wanted)
	{
		if (wanted.Definition is not { } first)
		{
			yield break;
		}
		HashSet<Il2CppTypeDefinition> known = [first];
		Queue<Il2CppTypeDefinition> open = new([first]);
		while (open.TryDequeue(out Il2CppTypeDefinition? definition))
		{
			if (definition is { GenericContainer: null, IsAbstract: false, IsInterface: false, IsValueType: false })
			{
				yield return types.Get(definition, []);
			}
			foreach (Il2CppTypeDefinition next in types.GetDerived(definition).Where(known.Add))
			{
				open.Enqueue(next);
			}
		}
		if (!wanted.IsOpen)
		{
			yield return wanted;
		}
	}
}
