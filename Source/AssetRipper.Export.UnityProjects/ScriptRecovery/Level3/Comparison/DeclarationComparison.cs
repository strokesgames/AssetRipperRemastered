using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Compares what a game does without any body: which method a virtual call reaches, which base type a class has, and the values of constants.
/// </summary>
/// <remarks>
/// A repair can change this without an error and without touching a body. If it removes an override, the method of the base type runs. If it
/// writes <c>new</c> in place of <c>override</c>, or gives a method the name of one in the base type, a call ends somewhere else.
/// </remarks>
internal sealed class DeclarationComparison
{
	private readonly ManagedModel recovered;
	private readonly ManagedModel compiled;
	private readonly MemberMap map;
	private readonly IReadOnlySet<string> scripts;
	private readonly Predicate<MethodDefinition> isKnown;

	/// <summary>
	/// The number of types that were compared.
	/// </summary>
	public int Types { get; private set; }

	/// <summary>
	/// The number of virtual calls whose target was compared, one for each type and each method that it inherits or implements.
	/// </summary>
	public int Calls { get; private set; }

	/// <summary>
	/// The differences.
	/// </summary>
	public List<string> Differences { get; } = [];

	/// <summary>
	/// The virtual calls among the differences: the method that the call reached before, the one that it reaches now, or null, and the text.
	/// </summary>
	public List<(MethodDefinition Expected, MethodDefinition? Actual, string Text)> WrongCalls { get; } = [];

	/// <param name="recovered">The recovered assemblies with the names of the export.</param>
	/// <param name="compiled">The compiled scripts.</param>
	/// <param name="scripts">The names of the assemblies with scripts. Another version of the engine can have other overrides, which says nothing about them.</param>
	/// <param name="isKnown">Whether the list of the repair has a method, so that its absence is no news.</param>
	/// <param name="pairs">The members that have another name in the compiled scripts, or null.</param>
	public DeclarationComparison(ManagedModel recovered, ManagedModel compiled, IReadOnlySet<string> scripts, Predicate<MethodDefinition> isKnown, MemberPairs? pairs = null)
	{
		this.recovered = recovered;
		this.compiled = compiled;
		this.scripts = scripts;
		this.isKnown = isKnown;
		map = new MemberMap(compiled, pairs);
	}

	/// <summary>
	/// Compares all types of an assembly that are still there.
	/// </summary>
	public void Compare(ModuleDefinition module)
	{
		foreach (TypeDefinition definition in module.GetAllTypes().Where(t => SourceNames.GetGeneratedType(t) is null))
		{
			try
			{
				ManagedType type = recovered.GetManagedType(definition);
				if (map.Find(type) is { Definition: { } counterpart } found)
				{
					Types++;
					Compare(module.Assembly!.Name!, definition, type, counterpart, found);
				}
				else if ((definition.Methods.Count > 0 || definition.IsEnum) && !definition.FullName.StartsWith("UnitySourceGenerated", StringComparison.Ordinal))
				{
					Differences.Add($"{module.Assembly!.Name}: the type {definition.FullName} is gone");
				}
			}
			catch (StubException exception)
			{
				Differences.Add($"{module.Assembly!.Name}: {definition.FullName} cannot be compared: {exception.Message}");
			}
		}
	}

	private void Compare(string assembly, TypeDefinition definition, ManagedType type, TypeDefinition counterpart, ManagedType found)
	{
		foreach (FieldDefinition field in definition.Fields.Where(f => f.Constant is not null))
		{
			FieldDefinition? other = counterpart.Fields.FirstOrDefault(f => f.Name == field.Name);
			// An empty text has no data at all.
			if (other?.Constant is null || !(other.Constant.Value?.Data ?? []).SequenceEqual(field.Constant!.Value?.Data ?? []))
			{
				Differences.Add($"{assembly}: the constant {field.FullName} has another value");
			}
		}
		if (definition.IsExplicitLayout != counterpart.IsExplicitLayout || definition.ClassLayout?.PackingSize != counterpart.ClassLayout?.PackingSize && definition.ClassLayout is not null)
		{
			Differences.Add($"{assembly}: {definition.FullName} has another layout");
		}
		if (definition.IsInterface || definition.IsEnum)
		{
			return;
		}
		if (recovered.GetBaseType(type) is { } baseType && map.Find(baseType) != compiled.GetBaseType(found))
		{
			Differences.Add($"{assembly}: {definition.FullName} has the base type {compiled.GetBaseType(found)} instead of {baseType}");
		}
		foreach (ManagedMethod method in FindVirtualMethods(type))
		{
			if (map.Find(method) is not { } declared || FindImplementation(recovered, method, type) is not { } expected)
			{
				// The linker has removed it from the class library of the game, or from the type.
				continue;
			}
			ManagedMethod? actual = FindImplementation(compiled, declared, found);
			if (isKnown.Invoke(expected.Definition) || !IsInScripts(expected) && (actual is null || !IsInScripts(actual)))
			{
				continue;
			}
			if (expected.Definition.IsAbstract)
			{
				// The metadata has no method for this call. Some tools write an override that does not say what it replaces, and the source has to say it.
				continue;
			}
			Calls++;
			ManagedMethod? wanted = map.Find(expected);
			if (wanted != actual && !(actual is not null && wanted is not null && OnlyCalls(actual.Definition, wanted.Definition)))
			{
				string text = $"a call of {method} on {definition.FullName} reaches {actual?.ToString() ?? "nothing"} instead of {expected}";
				Differences.Add($"{assembly}: {text}");
				WrongCalls.Add((expected.Definition, actual?.Definition, text));
			}
		}
	}

	private bool IsInScripts(ManagedMethod method)
	{
		return scripts.Contains(method.Definition.DeclaringModule!.Assembly!.Name!);
	}

	/// <summary>
	/// Whether a method does nothing but call another one with its own arguments. The source needs such a method if the one of the game has a
	/// name that does not fit the interface.
	/// </summary>
	private static bool OnlyCalls(MethodDefinition method, MethodDefinition target)
	{
		int count = method.Parameters.Count + (method.IsStatic ? 0 : 1);
		return method.CilMethodBody?.Instructions is { } il
			&& il.Count == count + 2
			&& il.Take(count).Select((instruction, i) => instruction.IsLdarg() && instruction.GetParameter(method.Parameters).MethodSignatureIndex == i).All(b => b)
			&& il[count].Operand is IMethodDescriptor called
			&& called.TryResolve(method.DeclaringModule!.RuntimeContext, out MethodDefinition? found)
			&& found == target
			&& il[count + 1].OpCode.Code is CilCode.Ret;
	}

	/// <summary>
	/// The virtual methods of the base types and interfaces of a type that a class can have its own version of.
	/// </summary>
	private IEnumerable<ManagedMethod> FindVirtualMethods(ManagedType type)
	{
		HashSet<ManagedType> known = [];
		Queue<ManagedType> queue = new([type]);
		while (queue.TryDequeue(out ManagedType? current))
		{
			if (current != type || current.Definition is { IsAbstract: false })
			{
				foreach (MethodDefinition method in current.Definition?.Methods.Where(m => m.IsVirtual && (m.IsNewSlot || current.Definition.IsInterface) && m.GenericParameters.Count == 0) ?? [])
				{
					yield return recovered.GetManagedMethod(current, method, []);
				}
			}
			IEnumerable<ManagedType> next = recovered.GetInterfaces(current);
			if (recovered.GetBaseType(current) is { } baseType)
			{
				next = next.Append(baseType);
			}
			foreach (ManagedType found in next.Where(known.Add))
			{
				queue.Enqueue(found);
			}
		}
	}

	internal static ManagedMethod? FindImplementation(ManagedModel model, ManagedMethod method, ManagedType type)
	{
		if (method.Owner.Definition is not { IsInterface: true })
		{
			return VirtualMethods.FindImplementation(model, method, type);
		}
		// Only a type that names the interface itself can have a new version of its methods. All others inherit it, with their overrides.
		ManagedType? start = type;
		while (start is not null && !FindAllInterfaces(model, start).Contains(method.Owner))
		{
			start = model.GetBaseType(start);
		}
		for (ManagedType? current = start; current is not null; current = model.GetBaseType(current))
		{
			TypeDefinition definition = current.Definition!;
			foreach (MethodImplementation implementation in definition.MethodImplementations)
			{
				if (implementation is { Declaration: { } declaration, Body: { } body } && declaration.Name == method.Definition.Name && body.TryResolve(model.Context, out MethodDefinition? found))
				{
					ManagedMethod candidate = model.GetManagedMethod(current, found, []);
					if (HaveSameSignature(candidate, method) && model.GetManagedType((ITypeDefOrRef)declaration.DeclaringType!, candidate) == method.Owner)
					{
						return candidate;
					}
				}
			}
			foreach (MethodDefinition found in definition.Methods.Where(m => m.IsVirtual && m.IsPublic && m.Name == method.Definition.Name && m.GenericParameters.Count == 0))
			{
				ManagedMethod candidate = model.GetManagedMethod(current, found, []);
				if (HaveSameSignature(candidate, method))
				{
					// A class that is derived from it can have an override.
					return VirtualMethods.FindImplementation(model, candidate, type);
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The interfaces that a type names, and the ones behind them.
	/// </summary>
	private static HashSet<ManagedType> FindAllInterfaces(ManagedModel model, ManagedType type)
	{
		HashSet<ManagedType> result = [];
		Queue<ManagedType> queue = new(model.GetInterfaces(type));
		while (queue.TryDequeue(out ManagedType? found))
		{
			if (result.Add(found))
			{
				foreach (ManagedType next in model.GetInterfaces(found))
				{
					queue.Enqueue(next);
				}
			}
		}
		return result;
	}

	private static bool HaveSameSignature(ManagedMethod a, ManagedMethod b)
	{
		return a.ReturnType == b.ReturnType && a.ArgumentTypes.AsSpan()[1..].SequenceEqual(b.ArgumentTypes.AsSpan()[1..]);
	}
}
